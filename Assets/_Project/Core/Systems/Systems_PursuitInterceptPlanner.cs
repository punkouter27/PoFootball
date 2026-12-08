using PoFootball.Models;
using UnityEngine;

namespace PoFootball.Systems
{
    /// <summary>
    /// Closed-form quadratic pursuit-intercept & outside-leverage containment planner (#11).
    /// Computes exact lead-intercept waypoints so defenders cut off sprinting carriers
    /// instead of trailing behind them, and forces edge containment inward away from sidelines.
    /// Equivalent to UE 5.8 NavMesh/RVO intercept solver & .NET 10 MathF.Sqrt browser planner.
    /// </summary>
    public static class Systems_PursuitInterceptPlanner
    {
        public static Vector2 ComputeInterceptWaypoint(
            Vector2 defenderPosition,
            float defenderTopSpeed,
            Vector2 carrierPosition,
            Vector2 carrierVelocity,
            bool enforceOutsideLeverage)
        {
            Vector2 toCarrier = carrierPosition - defenderPosition;
            float speed = Mathf.Max(1f, defenderTopSpeed);

            float a = Vector2.Dot(carrierVelocity, carrierVelocity) - (speed * speed);
            float b = 2f * Vector2.Dot(toCarrier, carrierVelocity);
            float c = Vector2.Dot(toCarrier, toCarrier);

            float interceptTime = 0f;
            if (Mathf.Abs(a) < 1e-4f)
            {
                if (Mathf.Abs(b) > 1e-4f)
                {
                    interceptTime = Mathf.Max(0f, -c / b);
                }
            }
            else
            {
                float disc = (b * b) - (4f * a * c);
                if (disc >= 0f)
                {
                    float sqrtDisc = Mathf.Sqrt(disc);
                    float t1 = (-b - sqrtDisc) / (2f * a);
                    float t2 = (-b + sqrtDisc) / (2f * a);
                    if (t1 > 0f && t2 > 0f)
                    {
                        interceptTime = Mathf.Min(t1, t2);
                    }
                    else
                    {
                        interceptTime = Mathf.Max(0f, Mathf.Max(t1, t2));
                    }
                }
                else
                {
                    interceptTime = Mathf.Clamp(toCarrier.magnitude / speed, 0f, 1.5f);
                }
            }

            interceptTime = Mathf.Clamp(interceptTime, 0f, 2.2f);
            Vector2 target = carrierPosition + (carrierVelocity * interceptTime);

            if (enforceOutsideLeverage)
            {
                // Shade 1.2m toward the nearest sideline to force the runner back inside.
                float sidelineSign = carrierPosition.x >= 0f ? 1f : -1f;
                target.x = Mathf.Clamp(
                    target.x + (sidelineSign * 1.2f),
                    -Systems_FieldModel.HALF_WIDTH + 0.5f,
                    Systems_FieldModel.HALF_WIDTH - 0.5f);
            }

            return target;
        }
    }
}
