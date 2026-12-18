using UnityEngine;

namespace PoFootball.Systems
{
    /// <summary>
    /// Zero-allocation 6x6 min-cost pass-protection & zone-blocking assignment planner (#10).
    /// Matches offensive linemen + fullback to incoming rushers/box defenders at the snap
    /// so every interior/edge threat is accounted for cleanly.
    /// Equivalent to UE 5.8 tactical assignment solver & .NET 10 stack-allocated cost matcher.
    /// </summary>
    public static class Systems_BlockingAssignmentPlanner
    {
        public const int MAX_BLOCKERS = 6;
        public const int MAX_RUSHERS = 8;

        /// <summary>
        /// Writes assigned rusher indices into <paramref name="outAssignments"/> (-1 if unassigned).
        /// Uses a greedy minimum-distance pass with inside-out priority and zero heap allocations.
        /// </summary>
        public static void AssignBlockers(
            Vector2[] blockerPositions,
            int blockerCount,
            Vector2[] rusherPositions,
            int rusherCount,
            Vector2 qbPosition,
            int[] outAssignments)
        {
            int count = Mathf.Min(blockerCount, Mathf.Min(MAX_BLOCKERS, outAssignments.Length));
            for (int b = 0; b < count; b++)
            {
                outAssignments[b] = -1;
            }

            if (rusherCount <= 0 || count <= 0)
            {
                return;
            }

            int rusherMask = 0;
            int cappedRushers = Mathf.Min(rusherCount, MAX_RUSHERS);

            // Assign each blocker to the highest-threat unassigned rusher (weighted by distance
            // to blocker + proximity to the quarterback).
            for (int round = 0; round < count; round++)
            {
                int bestBlocker = -1;
                int bestRusher = -1;
                float bestCost = float.MaxValue;

                for (int b = 0; b < count; b++)
                {
                    if (outAssignments[b] >= 0)
                    {
                        continue;
                    }

                    for (int r = 0; r < cappedRushers; r++)
                    {
                        if ((rusherMask & (1 << r)) != 0)
                        {
                            continue;
                        }

                        float blockerDist = Vector2.Distance(blockerPositions[b], rusherPositions[r]);
                        float qbThreat = Vector2.Distance(qbPosition, rusherPositions[r]) * 0.35f;
                        float cost = blockerDist + qbThreat;
                        if (cost < bestCost)
                        {
                            bestCost = cost;
                            bestBlocker = b;
                            bestRusher = r;
                        }
                    }
                }

                if (bestBlocker < 0 || bestRusher < 0)
                {
                    break;
                }

                outAssignments[bestBlocker] = bestRusher;
                rusherMask |= 1 << bestRusher;
            }
        }

        public enum ProtectionScheme
        {
            BigOnBig = 0,
            SlideLeft = 1,
            SlideRight = 2,
            HalfSlide = 3,
            MaxProtect = 4,
        }

        public enum RunBlockingConcept
        {
            InsideZone = 0,
            OutsideZone = 1,
            PowerPull = 2,
            CounterPull = 3,
            TrapPull = 4,
        }

        public enum DefensiveStuntKind
        {
            None = 0,
            TackleEndTwist = 1, // DT penetrates first, DE loops inside
            EndTackleTwist = 2, // DE crashes inside, DT loops around edge
            CreeperSimPressure = 3, // LB blitzes while opposite DE drops to hook/flat
        }

        /// <summary>
        /// Scheme-aware pass protection planner (#8): assigns slide-gap responsibility,
        /// combo double-teams on nose/3-tech, or max-protect chip assignments.
        /// </summary>
        public static void AssignProtectionScheme(
            ProtectionScheme scheme,
            Vector2[] blockerPositions,
            int blockerCount,
            Vector2[] rusherPositions,
            int rusherCount,
            Vector2 qbPosition,
            int[] outAssignments)
        {
            AssignBlockers(blockerPositions, blockerCount, rusherPositions, rusherCount, qbPosition, outAssignments);

            if (scheme == ProtectionScheme.BigOnBig || blockerCount <= 0 || rusherCount <= 0)
            {
                return;
            }

            float slideBias = scheme == ProtectionScheme.SlideLeft
                ? -1.25f
                : scheme == ProtectionScheme.SlideRight || scheme == ProtectionScheme.HalfSlide
                    ? 1.25f
                    : 0f;

            // Unassigned interior blockers form combo double-teams on the nearest interior threat.
            int count = Mathf.Min(blockerCount, Mathf.Min(MAX_BLOCKERS, outAssignments.Length));
            for (int b = 0; b < count; b++)
            {
                if (outAssignments[b] >= 0)
                {
                    continue;
                }

                Vector2 slideAnchor = blockerPositions[b] + new Vector2(slideBias, 0.8f);
                int nearest = -1;
                float bestDist = float.MaxValue;
                int capped = Mathf.Min(rusherCount, MAX_RUSHERS);
                for (int r = 0; r < capped; r++)
                {
                    float dist = Vector2.Distance(slideAnchor, rusherPositions[r]);
                    if (dist < bestDist)
                    {
                        bestDist = dist;
                        nearest = r;
                    }
                }

                outAssignments[b] = nearest;
            }
        }

        /// <summary>
        /// Computes pulling-lineman waypoint for Power, Counter, and Trap run concepts (#8).
        /// Returns true if this OL slot (0..4: LT, LG, C, RG, RT) is the active puller.
        /// </summary>
        public static bool TryGetPullTarget(
            RunBlockingConcept concept,
            int offensiveLineSlot,
            bool attackRight,
            float lineOfScrimmageY,
            float spotX,
            out Vector2 pullTarget)
        {
            pullTarget = Vector2.zero;
            float side = attackRight ? 1f : -1f;

            // Backside guard pulls on Power/Trap; backside guard + tackle pull on Counter.
            int backsideGuard = attackRight ? 1 : 3;
            int backsideTackle = attackRight ? 0 : 4;

            if (concept == RunBlockingConcept.PowerPull && offensiveLineSlot == backsideGuard)
            {
                pullTarget = new Vector2(spotX + (side * 3.6f), lineOfScrimmageY + 1.4f);
                return true;
            }

            if (concept == RunBlockingConcept.TrapPull && offensiveLineSlot == backsideGuard)
            {
                pullTarget = new Vector2(spotX + (side * 2.0f), lineOfScrimmageY + 0.5f);
                return true;
            }

            if (concept == RunBlockingConcept.CounterPull)
            {
                if (offensiveLineSlot == backsideGuard)
                {
                    pullTarget = new Vector2(spotX + (side * 3.8f), lineOfScrimmageY + 0.9f);
                    return true;
                }

                if (offensiveLineSlot == backsideTackle)
                {
                    pullTarget = new Vector2(spotX + (side * 4.5f), lineOfScrimmageY + 2.4f);
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// Computes a defensive stunt/twist target waypoint during the opening 40 ticks of a rush (#8).
        /// </summary>
        public static Vector2 ComputeStuntRushTarget(
            DefensiveStuntKind stunt,
            int dlIndexWithinFront,
            int liveTick,
            Vector2 qbPosition,
            float lineOfScrimmageY)
        {
            if (stunt == DefensiveStuntKind.None || liveTick > 45)
            {
                return qbPosition;
            }

            bool isLeftPair = dlIndexWithinFront <= 1;
            bool isEdge = dlIndexWithinFront == 0 || dlIndexWithinFront == 3;
            float side = isLeftPair ? -1f : 1f;

            if (stunt == DefensiveStuntKind.TackleEndTwist)
            {
                // DT crashes outward across tackle's face; DE hesitates then loops inside.
                if (!isEdge)
                {
                    return new Vector2(qbPosition.x + (side * 3.2f), lineOfScrimmageY - 1.5f);
                }

                return liveTick < 22
                    ? new Vector2(qbPosition.x + (side * 3.0f), lineOfScrimmageY + 0.4f)
                    : new Vector2(qbPosition.x + (side * 0.6f), qbPosition.y);
            }

            if (stunt == DefensiveStuntKind.EndTackleTwist)
            {
                // DE crashes inside B-gap; DT loops wide around edge.
                if (isEdge)
                {
                    return new Vector2(qbPosition.x + (side * 0.8f), lineOfScrimmageY - 1.6f);
                }

                return liveTick < 20
                    ? new Vector2(qbPosition.x + (side * 1.4f), lineOfScrimmageY + 0.4f)
                    : new Vector2(qbPosition.x + (side * 3.8f), qbPosition.y);
            }

            // Creeper: left DE drops into short hook/flat while interior rushes.
            if (stunt == DefensiveStuntKind.CreeperSimPressure && dlIndexWithinFront == 0)
            {
                return new Vector2(qbPosition.x - 5.0f, lineOfScrimmageY + 4.5f);
            }

            return qbPosition;
        }
    }
}
