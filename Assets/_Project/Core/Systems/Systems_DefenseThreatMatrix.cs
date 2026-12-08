using PoFootball.Models;
using UnityEngine;

namespace PoFootball.Systems
{
    /// <summary>
    /// Dynamic O(11) defensive target-assignment & zone-handoff priority scorer (#6).
    /// Scores offensive threats by ball-carrier priority, downfield penetration, and
    /// defender proximity so defenders coordinate clean handoffs without over-swarming.
    /// Equivalent to UE 5.8 MassAI UMassProcessor threat fragment & .NET 10 worker matrix.
    /// </summary>
    public static class Systems_DefenseThreatMatrix
    {
        public static float ScoreThreat(
            Vector2 defenderPosition,
            Vector2 offensePosition,
            bool isBallCarrier,
            bool ballInFlightTowardTarget,
            float lineOfScrimmageY)
        {
            float dist = Vector2.Distance(defenderPosition, offensePosition);
            float proximity = 1f / (1f + (dist * 0.18f));
            float carrierBonus = isBallCarrier ? 0.55f : 0f;
            float flightBonus = ballInFlightTowardTarget ? 0.45f : 0f;
            float depthThreat = Mathf.Clamp01((offensePosition.y - lineOfScrimmageY) / 25f) * 0.25f;

            return Mathf.Clamp01((proximity * 0.52f) + carrierBonus + flightBonus + depthThreat);
        }

        public static int SelectPriorityTarget(
            Systems_PlayerRegistry registry,
            Systems_BallModel ball,
            Vector2 defenderPosition,
            float lineOfScrimmageY,
            out float highestPriority)
        {
            highestPriority = -1f;
            int bestTarget = -1;

            if (registry == null)
            {
                return -1;
            }

            int capacity = Systems_PlayerRegistry.CAPACITY;
            int carrierId = ball != null && ball.IsHeld ? ball.CarrierId : -1;

            for (int slot = 0; slot < capacity; slot++)
            {
                Systems_IPlayerHandle target = registry.Get(slot);
                if (target == null || target.Side != Systems_TeamSide.Offense)
                {
                    continue;
                }

                bool isCarrier = target.Id == carrierId;
                bool flightToward = ball != null && ball.IsInFlight
                    && Vector2.Distance(ball.Position + (ball.Velocity * 0.4f), target.Position) < 4.5f;

                float priority = ScoreThreat(
                    defenderPosition, target.Position, isCarrier, flightToward, lineOfScrimmageY);

                if (priority > highestPriority)
                {
                    highestPriority = priority;
                    bestTarget = slot;
                }
            }

            return bestTarget;
        }
    }
}
