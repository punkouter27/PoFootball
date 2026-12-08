using PoFootball.Models;
using UnityEngine;

namespace PoFootball.Systems
{
    /// <summary>
    /// Analytical potential-field rushing lane planner (#9).
    /// Computes smooth goal-line attraction, defender inverse-square repulsion, and
    /// sideline containment forces in O(11) math with zero grid or A* allocations.
    /// Equivalent to UE 5.8 UMassMovementProcessor steering & .NET 10 SIMD worker steering.
    /// </summary>
    public static class Systems_PotentialFieldPlanner
    {
        private const float REPULSION_RANGE = 8.5f;
        private const float SIDELINE_MARGIN = 3.2f;

        public static Vector2 ComputeSteeringDirection(
            Vector2 carrierPosition,
            Vector2[] defenderPositions,
            int defenderCount,
            float attackSignY = 1f)
        {
            // Forward attraction toward attacking goal line.
            Vector2 force = new Vector2(0f, attackSignY * 1.45f);
            float rangeSq = REPULSION_RANGE * REPULSION_RANGE;

            if (defenderPositions != null)
            {
                for (int defIndex = 0; defIndex < defenderCount; defIndex++)
                {
                    Vector2 away = carrierPosition - defenderPositions[defIndex];
                    float distSq = away.sqrMagnitude;
                    if (distSq >= rangeSq || distSq < 0.01f)
                    {
                        continue;
                    }

                    float dist = Mathf.Sqrt(distSq);
                    float strength = (1f - (dist / REPULSION_RANGE));
                    strength = strength * strength * 2.6f;

                    // Favor lateral evasion over backing straight up into a loss.
                    Vector2 dir = away / dist;
                    force.x += dir.x * strength * 1.35f;
                    force.y += Mathf.Max(-0.45f, dir.y) * strength * 0.65f;
                }
            }

            // Soft inward sideline push so runners don't drift out of bounds unnecessarily.
            float distFromSideline = Systems_FieldModel.HALF_WIDTH - Mathf.Abs(carrierPosition.x);
            if (distFromSideline < SIDELINE_MARGIN)
            {
                float inward = (1f - Mathf.Clamp01(distFromSideline / SIDELINE_MARGIN)) * 1.8f;
                force.x -= Mathf.Sign(carrierPosition.x) * inward;
            }

            return force.sqrMagnitude > 1e-5f ? force.normalized : new Vector2(0f, attackSignY);
        }
    }
}
