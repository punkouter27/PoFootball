using PoFootball.Models;
using UnityEngine;

namespace PoFootball.Systems
{
    public enum Systems_CatchResolution
    {
        Completed = 0,
        SidelineOutOfBoundsIncomplete = 1,
        JarredLooseIncomplete = 2,
        TippedLive = 3,
    }

    /// <summary>
    /// Authentic catch-process rules: sideline toe-tap foot-drag checks, bang-bang hit
    /// dislodgement during the securing window (incomplete instead of fumble), and
    /// live tipped-ball deflection dynamics (#12, #13).
    /// </summary>
    public static class Systems_CatchContestResolver
    {
        /// <summary>Physics ticks (0.24 s at 50 Hz) after touching the ball before possession survives a hit.</summary>
        public const int CATCH_PROCESS_WINDOW_TICKS = 12;

        /// <summary>Closing speed required for a bang-bang hit to jar a pass incomplete.</summary>
        public const float BANG_BANG_JAR_CLOSING_SPEED = 5.2f;

        /// <summary>Distance from sideline where toe-tap foot control is tested.</summary>
        public const float SIDELINE_TOE_TAP_MARGIN_METRES = 1.6f;

        /// <summary>
        /// Evaluates whether a receiver catching near the sideline gets two feet down in bounds.
        /// Sprinting outward near the chalk demands high Agility and Hands to drag both toes.
        /// </summary>
        public static bool AreTwoFeetInBounds(
            Vector2 catchPosition,
            Vector2 receiverVelocity,
            Systems_PlayerTraits receiverTraits)
        {
            float distFromSideline = Systems_FieldModel.HALF_WIDTH - Mathf.Abs(catchPosition.x);
            if (distFromSideline < 0f)
            {
                return false;
            }

            if (distFromSideline >= SIDELINE_TOE_TAP_MARGIN_METRES)
            {
                return true;
            }

            // Outward lateral velocity toward the nearer sideline.
            float outwardSign = catchPosition.x >= 0f ? 1f : -1f;
            float outwardSpeed = Mathf.Max(0f, receiverVelocity.x * outwardSign);

            // Stopping distance required during a 0.22 s two-foot toe-tap window.
            float bodyControlScale = 1f - ((receiverTraits.Agility + receiverTraits.Hands) * 0.18f);
            float driftMetres = outwardSpeed * 0.22f * Mathf.Clamp(bodyControlScale, 0.55f, 1.35f);
            return distFromSideline >= driftMetres;
        }

        /// <summary>
        /// Determines whether a hard collision right after a catch jars the pass incomplete
        /// (true NFL catch-process rule) rather than counting as a completed catch + fumble.
        /// </summary>
        public static bool IsJarredIncompleteDuringCatchProcess(
            int ticksSinceCatch,
            float hitClosingSpeed,
            Systems_PlayerTraits receiverTraits,
            Systems_PlayerTraits hitterTraits,
            float roll01)
        {
            if (ticksSinceCatch < 0 || ticksSinceCatch > CATCH_PROCESS_WINDOW_TICKS)
            {
                return false;
            }

            if (hitClosingSpeed < BANG_BANG_JAR_CLOSING_SPEED)
            {
                return false;
            }

            float hitFactor = Mathf.Clamp01((hitClosingSpeed - BANG_BANG_JAR_CLOSING_SPEED) / 6.0f);
            float traitEdge = (hitterTraits.Strength + hitterTraits.Tackling)
                - (receiverTraits.Hands + receiverTraits.Strength);
            float dislodgeChance = Mathf.Clamp(0.28f + (hitFactor * 0.35f) + (traitEdge * 0.12f), 0.08f, 0.78f);
            return roll01 < dislodgeChance;
        }

        /// <summary>
        /// Computes live tipped-ball velocity when a pass is deflected at the line or in coverage (#12).
        /// </summary>
        public static void ComputeTipDeflection(
            Vector2 incomingVelocity,
            Vector2 deflectorPosition,
            Vector2 ballPosition,
            out Vector2 tippedHorizontalVelocity,
            out float upwardPopSpeed)
        {
            Vector2 away = (ballPosition - deflectorPosition);
            Vector2 deflectDir = away.sqrMagnitude > 1e-4f
                ? away.normalized
                : -incomingVelocity.normalized;

            Vector2 blended = (incomingVelocity.normalized * 0.35f) + (deflectDir * 0.65f);
            if (blended.sqrMagnitude < 1e-4f)
            {
                blended = Vector2.up;
            }

            float speed = Mathf.Clamp(incomingVelocity.magnitude * 0.28f, 2.5f, 6.5f);
            tippedHorizontalVelocity = blended.normalized * speed;
            upwardPopSpeed = Mathf.Clamp(3.6f + (incomingVelocity.magnitude * 0.12f), 4.0f, 7.2f);
        }
    }
}
