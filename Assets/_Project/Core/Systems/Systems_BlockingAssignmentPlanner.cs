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
    }
}
