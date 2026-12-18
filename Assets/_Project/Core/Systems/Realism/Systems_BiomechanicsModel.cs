using PoFootball.Models;
using UnityEngine;

namespace PoFootball.Systems
{
    /// <summary>
    /// Speed-dependent turning and lateral-G friction-circle biomechanics (#6).
    /// Replaces speed-invariant swiveling (~2.5g at full sprint) with a physical
    /// turf-grip limit (~1.15g dry, scaled by wet-turf TractionScale and Agility),
    /// forcing athletes to sink their hips and decelerate before sharp breaks.
    /// </summary>
    public static class Systems_BiomechanicsModel
    {
        /// <summary>Peak sustained lateral cutting acceleration on dry turf (~1.15 g).</summary>
        public const float BASE_LATERAL_ACCEL_MPS2 = 1.15f * 9.81f;

        /// <summary>Speed below which a player can pivot freely at full role turn rate.</summary>
        public const float PIVOT_SPEED_FLOOR_MPS = 2.0f;

        /// <summary>
        /// Maximum physically sustainable turn rate (rad/s) at the player's current speed,
        /// bounded by both the role's base turn rate and lateral turf friction (a_lat / v).
        /// </summary>
        public static float MaxTurnRateAtSpeed(
            Systems_PlayerRole role,
            Systems_PlayerTraits traits,
            float currentSpeedMps,
            float tractionScale = 1f)
        {
            float roleMax = Systems_RoleTable.TurnRateOf(role, traits);
            float speed = Mathf.Max(currentSpeedMps, PIVOT_SPEED_FLOOR_MPS);
            float agilityScale = 1f + (traits.Agility * 0.15f);
            float maxLatAccel = BASE_LATERAL_ACCEL_MPS2 * Mathf.Clamp(tractionScale, 0.5f, 1.15f) * agilityScale;
            float frictionBound = maxLatAccel / speed;
            return Mathf.Min(roleMax, frictionBound);
        }

        /// <summary>
        /// Scale factor in (0, 1] to apply to a body's steer torque at its current speed
        /// so high-speed turns stay inside the turf friction circle.
        /// </summary>
        public static float SteerAuthorityScale(
            Systems_PlayerRole role,
            Systems_PlayerTraits traits,
            float currentSpeedMps,
            float tractionScale = 1f)
        {
            float baseRate = Systems_RoleTable.TurnRateOf(role, traits);
            if (baseRate <= 1e-4f)
            {
                return 1f;
            }

            float capped = MaxTurnRateAtSpeed(role, traits, currentSpeedMps, tractionScale);
            return Mathf.Clamp01(capped / baseRate);
        }

        /// <summary>
        /// Target entry speed for a sharp directional break (e.g., curl, out, dig, cutback):
        /// sharper angles require deeper hip-sink deceleration so the athlete keeps footing.
        /// </summary>
        public static float BreakEntrySpeed(float topSpeed, float breakAngleDegrees, float tractionScale = 1f)
        {
            float absAngle = Mathf.Clamp(Mathf.Abs(breakAngleDegrees), 0f, 180f);
            if (absAngle <= 20f)
            {
                return topSpeed;
            }

            float sharpness = Mathf.InverseLerp(20f, 135f, absAngle);
            float minCutFraction = Mathf.Lerp(0.42f, 0.58f, Mathf.Clamp01(tractionScale));
            float factor = Mathf.Lerp(1f, minCutFraction, sharpness);
            return topSpeed * factor;
        }
    }
}
