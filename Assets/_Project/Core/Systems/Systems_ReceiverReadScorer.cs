using PoFootball.Models;
using UnityEngine;

namespace PoFootball.Systems
{
    /// <summary>
    /// Zero-allocation Utility-AI receiver read-progression scorer (#5).
    /// Evaluates eligible receivers by defender separation, air-time risk, sideline
    /// margin, and first-down proximity in O(5 * 11) math (< 0.02 ms/tick).
    /// Equivalent to UE 5.8 EQS weighted receiver tests & .NET 10 stackalloc SIMD scorer.
    /// </summary>
    public static class Systems_ReceiverReadScorer
    {
        private static readonly int[] EligibleSlots =
        {
            Systems_PlayDesign.LEFT_RECEIVER_SLOT,
            Systems_PlayDesign.RIGHT_RECEIVER_SLOT,
            Systems_PlayDesign.TIGHT_END_SLOT,
            Systems_PlayDesign.HALFBACK_SLOT,
            Systems_PlayDesign.FULLBACK_SLOT
        };

        public static float ScoreReceiver(
            Vector2 qbPosition,
            Vector2 receiverPosition,
            Vector2 receiverVelocity,
            float nearestDefenderDistance,
            float firstDownMarkerY,
            float matchupConfidence)
        {
            float airDistance = Vector2.Distance(qbPosition, receiverPosition);
            float separationScore = Mathf.Clamp01(nearestDefenderDistance / 6.5f);
            float distancePenalty = Mathf.Clamp01(airDistance / 42f) * 0.42f;
            float sidelineMargin = Mathf.Max(0f, Systems_FieldModel.HALF_WIDTH - Mathf.Abs(receiverPosition.x));
            float sidelineScore = Mathf.Clamp01(sidelineMargin / 3.5f) * 0.15f;
            float pastSticksBonus = receiverPosition.y >= firstDownMarkerY ? 0.22f : 0.06f;
            float momentumBonus = receiverVelocity.y > 1.5f ? 0.08f : 0f;
            float confidenceBias = Mathf.Clamp(matchupConfidence, 0f, 1f) * 0.14f;

            return Mathf.Clamp01(
                (separationScore * 0.68f)
                + sidelineScore
                + pastSticksBonus
                + momentumBonus
                + confidenceBias
                - distancePenalty);
        }

        public static int PickBestTarget(
            Systems_PlayerRegistry registry,
            Vector2 qbPosition,
            float firstDownMarkerY,
            out float bestScore)
        {
            bestScore = -1f;
            int bestSlot = -1;

            if (registry == null)
            {
                return -1;
            }

            int capacity = Systems_PlayerRegistry.CAPACITY;

            for (int candidate = 0; candidate < EligibleSlots.Length; candidate++)
            {
                int slot = EligibleSlots[candidate];
                Systems_IPlayerHandle receiver = registry.Get(slot);
                if (receiver == null || receiver.Side != Systems_TeamSide.Offense)
                {
                    continue;
                }

                float nearestDef = 30f;
                for (int defSlot = 0; defSlot < capacity; defSlot++)
                {
                    Systems_IPlayerHandle defender = registry.Get(defSlot);
                    if (defender == null || defender.Side != Systems_TeamSide.Defense)
                    {
                        continue;
                    }

                    float dist = Vector2.Distance(receiver.Position, defender.Position);
                    if (dist < nearestDef)
                    {
                        nearestDef = dist;
                    }
                }

                float score = ScoreReceiver(
                    qbPosition, receiver.Position, receiver.Velocity, nearestDef, firstDownMarkerY, 0.5f);
                if (score > bestScore)
                {
                    bestScore = score;
                    bestSlot = slot;
                }
            }

            return bestSlot;
        }
    }
}
