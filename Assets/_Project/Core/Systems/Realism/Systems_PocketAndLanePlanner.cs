using PoFootball.Models;
using UnityEngine;

namespace PoFootball.Systems
{
    /// <summary>
    /// Horseshoe pass-pocket geometry, QB pocket climb/escapes, and RB one-cut
    /// run-lane vision (#9).
    /// </summary>
    public static class Systems_PocketAndLanePlanner
    {
        public const float POCKET_WIDTH_METRES = 3.6f;
        public const float POCKET_DEPTH_METRES = 6.2f;

        /// <summary>
        /// Computes an offensive tackle's horseshoe-pocket anchor spot that rides an edge
        /// rusher PAST the quarterback's depth rather than letting him cut straight inside.
        /// </summary>
        public static Vector2 ComputeHorseshoeTackleSpot(
            bool isLeftTackle,
            Vector2 rusherPosition,
            Vector2 qbPosition,
            float lineOfScrimmageY)
        {
            float side = isLeftTackle ? -1f : 1f;
            float idealX = qbPosition.x + (side * Mathf.Clamp(Mathf.Abs(rusherPosition.x - qbPosition.x), 2.2f, 4.8f));
            // Stay between QB and rusher while steering the arc behind the QB's drop.
            float idealY = Mathf.Clamp(
                Mathf.Min(rusherPosition.y - 0.6f, lineOfScrimmageY - 1.5f),
                qbPosition.y - 1.2f,
                lineOfScrimmageY - 0.8f);

            return new Vector2(
                Mathf.Clamp(idealX, -Systems_FieldModel.HALF_WIDTH + 1.2f, Systems_FieldModel.HALF_WIDTH - 1.2f),
                idealY);
        }

        /// <summary>
        /// Evaluates edge collapse around the QB and returns a pocket-climb ("step up")
        /// or escape-lane waypoint so the QB steps away from edge rushers instead of drifting backward.
        /// </summary>
        public static Vector2 ComputeQuarterbackPocketSlide(
            Vector2 qbPosition,
            float lineOfScrimmageY,
            Vector2[] rusherPositions,
            int rusherCount)
        {
            float leftEdgeThreat = 0f;
            float rightEdgeThreat = 0f;
            float interiorThreat = 0f;

            for (int i = 0; i < rusherCount; i++)
            {
                Vector2 delta = rusherPositions[i] - qbPosition;
                float dist = Mathf.Max(0.5f, delta.magnitude);
                if (dist > 7.5f)
                {
                    continue;
                }

                float weight = 1f / dist;
                if (Mathf.Abs(delta.x) <= 1.8f && delta.y > 0f)
                {
                    interiorThreat += weight;
                }
                else if (delta.x < 0f)
                {
                    leftEdgeThreat += weight;
                }
                else
                {
                    rightEdgeThreat += weight;
                }
            }

            // If both edges are collapsing past the QB and the interior is clean, CLIMB UP into the pocket.
            if (leftEdgeThreat > 0.25f && rightEdgeThreat > 0.25f && interiorThreat < 0.35f)
            {
                float climbY = Mathf.Min(qbPosition.y + 2.5f, lineOfScrimmageY - 1.5f);
                return new Vector2(qbPosition.x, climbY);
            }

            // Otherwise slide away from the heavier edge threat while stepping slightly forward.
            float lateralEscape = (leftEdgeThreat - rightEdgeThreat) * 3.0f;
            float stepForward = interiorThreat < 0.3f ? 1.2f : -0.6f;

            return new Vector2(
                Mathf.Clamp(qbPosition.x + lateralEscape, -Systems_FieldModel.HALF_WIDTH + 2f, Systems_FieldModel.HALF_WIDTH - 2f),
                Mathf.Min(qbPosition.y + stepForward, lineOfScrimmageY - 1.2f));
        }

        /// <summary>
        /// RB one-cut / press-the-hole vision: scores candidate run gaps (A/B/C/D left & right)
        /// by nearest-defender clearance and blocker leverage, returning the cleanest daylight lane.
        /// </summary>
        public static Vector2 SelectBestRunLane(
            Vector2 carrierPosition,
            float lineOfScrimmageY,
            float spotX,
            Vector2[] defenderPositions,
            int defenderCount)
        {
            // 6 canonical run gaps: C-left, B-left, A-left, A-right, B-right, C-right
            float[] gapOffsets = { -4.2f, -2.4f, -0.8f, 0.8f, 2.4f, 4.2f };
            float probeY = Mathf.Max(carrierPosition.y + 2.2f, lineOfScrimmageY + 1.5f);

            Vector2 bestLane = new Vector2(spotX, probeY);
            float bestScore = float.NegativeInfinity;

            for (int g = 0; g < gapOffsets.Length; g++)
            {
                float gx = Mathf.Clamp(
                    spotX + gapOffsets[g],
                    -Systems_FieldModel.HALF_WIDTH + 1.5f,
                    Systems_FieldModel.HALF_WIDTH - 1.5f);
                Vector2 candidate = new Vector2(gx, probeY);

                float minDefDist = 15f;
                for (int d = 0; d < defenderCount; d++)
                {
                    float dist = Vector2.Distance(candidate, defenderPositions[d]);
                    if (dist < minDefDist)
                    {
                        minDefDist = dist;
                    }
                }

                // Prefer daylight clearance while slightly penalizing excessive lateral travel.
                float lateralCost = Mathf.Abs(gx - carrierPosition.x) * 0.22f;
                float score = minDefDist - lateralCost;
                if (score > bestScore)
                {
                    bestScore = score;
                    bestLane = candidate;
                }
            }

            return bestLane;
        }
    }
}
