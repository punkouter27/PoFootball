using PoFootball.Models;
using UnityEngine;

namespace PoFootball.Systems
{
    public enum Systems_SnapQuality
    {
        Clean = 0,
        HighDelayed = 1,
        LowDelayed = 2,
        WildMuffed = 3,
    }

    public readonly struct Systems_LongSnapResult
    {
        public readonly Systems_SnapQuality Quality;
        public readonly int SnapFlightTicks;
        public readonly int HoldOrCatchDelayTicks;
        public readonly bool CausesLooseBall;

        public Systems_LongSnapResult(
            Systems_SnapQuality quality,
            int snapFlightTicks,
            int holdOrCatchDelayTicks,
            bool causesLooseBall)
        {
            Quality = quality;
            SnapFlightTicks = snapFlightTicks;
            HoldOrCatchDelayTicks = holdOrCatchDelayTicks;
            CausesLooseBall = causesLooseBall;
        }
    }

    /// <summary>
    /// Realistic special-teams operation physics: long-snap flight & quality, holder timing,
    /// directional coffin-corner punt aiming, fake-kick read, and oblong-ball turf bounces (#17).
    /// </summary>
    public static class Systems_SpecialTeamsOperationSystem
    {
        public const float LONG_SNAP_SPEED_MPS = 18.0f;

        /// <summary>
        /// Simulates the long snap from center to punter (14 yd) or holder (7 yd),
        /// factoring snapper discipline and rain/wetness into operation delay or wild snaps.
        /// </summary>
        public static Systems_LongSnapResult EvaluateLongSnap(
            bool isPunt,
            Systems_PlayerTraits snapperTraits,
            float wetness01,
            float roll01)
        {
            float distanceMetres = (isPunt ? Systems_SimConstants.PUNT_DEPTH_YARDS : Systems_SimConstants.PLACEKICK_DEPTH_YARDS)
                * Systems_FieldModel.YARD;
            int baseFlightTicks = Mathf.Max(8, Mathf.RoundToInt((distanceMetres / LONG_SNAP_SPEED_MPS) / Systems_GameRules.SECONDS_PER_TICK));
            int baseHoldTicks = isPunt ? 28 : 22;

            float errorScale = Mathf.Clamp(1f + (wetness01 * 0.9f) - (snapperTraits.Discipline * 0.45f), 0.35f, 2.2f);
            float muffChance = 0.006f * errorScale;
            float offTargetChance = 0.045f * errorScale;

            if (roll01 < muffChance)
            {
                return new Systems_LongSnapResult(Systems_SnapQuality.WildMuffed, baseFlightTicks, baseHoldTicks + 35, true);
            }

            if (roll01 < muffChance + (offTargetChance * 0.5f))
            {
                return new Systems_LongSnapResult(Systems_SnapQuality.HighDelayed, baseFlightTicks, baseHoldTicks + 14, false);
            }

            if (roll01 < muffChance + offTargetChance)
            {
                return new Systems_LongSnapResult(Systems_SnapQuality.LowDelayed, baseFlightTicks, baseHoldTicks + 10, false);
            }

            return new Systems_LongSnapResult(Systems_SnapQuality.Clean, baseFlightTicks, baseHoldTicks, false);
        }

        /// <summary>
        /// Computes directional coffin-corner punt aim (target X and capped distance) when punting
        /// from opponent territory to pin the receiver inside the 10 without a touchback.
        /// </summary>
        public static Vector2 ComputeCoffinCornerAim(
            Vector2 punterPosition,
            float targetSidelineSign,
            out float targetDistanceYards)
        {
            float yardsToGoal = Systems_FieldModel.YardsToAttackingGoal(punterPosition.y);
            // Aim for the 7-yard line near the sideline when within 55 yards of goal.
            targetDistanceYards = yardsToGoal <= 58f
                ? Mathf.Clamp(yardsToGoal - 7f, 18f, 50f)
                : Systems_SimConstants.PUNT_DISTANCE_YARDS;

            float targetY = punterPosition.y + (targetDistanceYards * Systems_FieldModel.YARD);
            float sign = targetSidelineSign >= 0f ? 1f : -1f;
            float targetX = sign * (Systems_FieldModel.HALF_WIDTH - 2.2f);
            return new Vector2(targetX, Mathf.Min(targetY, Systems_FieldModel.ATTACKING_GOAL_LINE_Y - (2f * Systems_FieldModel.YARD)));
        }

        /// <summary>
        /// Evaluates whether a fake punt/FG is favorable: e.g., defense sold out to block
        /// (8+ rushers in box) leaving a gunner/edge open on 4th-and-short.
        /// </summary>
        public static bool ShouldCallFakeKick(
            int down,
            float yardsToGo,
            float yardsToGoal,
            int boxRushers,
            bool gunnerUncovered,
            float coachAggression)
        {
            if (down != 4 || yardsToGo > 4.5f || yardsToGoal > 68f)
            {
                return false;
            }

            return (gunnerUncovered && boxRushers >= 8)
                || (coachAggression >= 0.5f && yardsToGo <= 2.5f && boxRushers >= 9);
        }

        /// <summary>
        /// Simulates an oblong football's chaotic bounce vector off turf using a deterministic
        /// nose-angle roll in [-1, 1] (backspin checks up; nose-forward kicks ahead or sideways).
        /// </summary>
        public static Vector2 ComputeOblongBounceVelocity(
            Vector2 preBounceVelocity,
            float noseAngleRollNeg1To1,
            float lateralRollNeg1To1,
            float wetness01)
        {
            float speed = preBounceVelocity.magnitude;
            if (speed < 0.25f)
            {
                return Vector2.zero;
            }

            Vector2 forward = preBounceVelocity / speed;
            Vector2 right = new Vector2(forward.y, -forward.x);

            // Wet turf deadens bounce; dry turf amplifies erratic kicks.
            float retention = Mathf.Lerp(0.55f, 0.28f, Mathf.Clamp01(wetness01));
            float forwardBounce = Mathf.Lerp(-0.35f, 1.15f, (noseAngleRollNeg1To1 + 1f) * 0.5f);
            float lateralKick = lateralRollNeg1To1 * 0.65f;

            Vector2 bounced = (forward * (speed * retention * forwardBounce))
                + (right * (speed * retention * lateralKick));
            return bounced;
        }
    }
}
