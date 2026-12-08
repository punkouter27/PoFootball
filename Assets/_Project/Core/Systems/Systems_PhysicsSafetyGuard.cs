using PoFootball.Models;
using UnityEngine;

namespace PoFootball.Systems
{
    /// <summary>
    /// Hard-invariant physics safety & anti-exploit post-action sanitizer (#4).
    /// Clamps NaN/Inf inputs, extreme action jitter, and velocity blow-ups
    /// deterministically before physics integration — suppressing Control/SpeedClampRate
    /// exploits without requiring extra RL shaping penalties.
    /// Equivalent to UE 5.8 MuJoCo mjcb_control callback & .NET 10 Span SIMD clamp.
    /// </summary>
    public static class Systems_PhysicsSafetyGuard
    {
        private const float MAX_DELTA_PER_TICK = 0.85f;

        public static Vector2 SanitizeDriveSteer(
            Vector2 rawDriveSteer,
            Vector2 previousDriveSteer,
            out bool wasSanitized)
        {
            wasSanitized = false;

            float x = rawDriveSteer.x;
            float y = rawDriveSteer.y;

            if (float.IsNaN(x) || float.IsInfinity(x))
            {
                x = 0f;
                wasSanitized = true;
            }

            if (float.IsNaN(y) || float.IsInfinity(y))
            {
                y = 0f;
                wasSanitized = true;
            }

            x = Mathf.Clamp(x, -1f, 1f);
            y = Mathf.Clamp(y, -1f, 1f);

            float dx = x - previousDriveSteer.x;
            float dy = y - previousDriveSteer.y;
            float deltaMag = Mathf.Sqrt((dx * dx) + (dy * dy));
            if (deltaMag > MAX_DELTA_PER_TICK)
            {
                float scale = MAX_DELTA_PER_TICK / deltaMag;
                x = previousDriveSteer.x + (dx * scale);
                y = previousDriveSteer.y + (dy * scale);
                wasSanitized = true;
            }

            return new Vector2(x, y);
        }

        public static Vector2 ClampBodyVelocity(Vector2 velocity, out bool clamped)
        {
            float maxSpeed = Systems_SimConstants.MAX_BODY_SPEED;
            float sqrMag = velocity.sqrMagnitude;
            if (sqrMag > maxSpeed * maxSpeed)
            {
                clamped = true;
                return velocity * (maxSpeed / Mathf.Sqrt(sqrMag));
            }

            clamped = false;
            return velocity;
        }
    }
}
