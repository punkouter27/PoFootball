using PoFootball.Models;
using UnityEngine;

namespace PoFootball.Systems
{
    public enum Systems_PressOutcome
    {
        NoPress = 0,
        CleanRelease = 1,
        ReroutedInside = 2,
        ReroutedOutside = 3,
        JammedSlowed = 4,
    }

    public readonly struct Systems_PressResult
    {
        public readonly Systems_PressOutcome Outcome;
        public readonly float LateralPushMetres;
        public readonly int TimingDelayTicks;
        public readonly float SpeedMultiplier;

        public Systems_PressResult(
            Systems_PressOutcome outcome,
            float lateralPushMetres,
            int timingDelayTicks,
            float speedMultiplier)
        {
            Outcome = outcome;
            LateralPushMetres = lateralPushMetres;
            TimingDelayTicks = timingDelayTicks;
            SpeedMultiplier = speedMultiplier;
        }
    }

    /// <summary>
    /// Press-man jam and WR release technique resolver inside the legal 5-yard chuck zone (#10).
    /// Disrupts route stems and timing without triggering illegal contact inside 5 yards of LOS.
    /// </summary>
    public static class Systems_PressReleaseResolver
    {
        public const float LEGAL_CHUCK_ZONE_YARDS = 5.0f;
        public const float PRESS_ENGAGE_DISTANCE_METRES = 1.6f;

        /// <summary>
        /// Evaluates a press-coverage chuck at the line of scrimmage.
        /// Compares DB Strength+Tackling against WR Agility+Speed to determine release quality.
        /// </summary>
        public static Systems_PressResult ResolvePress(
            Vector2 receiverPosition,
            Vector2 defenderPosition,
            float lineOfScrimmageY,
            Systems_PlayerTraits receiverTraits,
            Systems_PlayerTraits defenderTraits,
            bool defenderInsideLeverage)
        {
            float legalChuckY = lineOfScrimmageY + (LEGAL_CHUCK_ZONE_YARDS * Systems_FieldModel.YARD);
            if (receiverPosition.y > legalChuckY
                || Vector2.Distance(receiverPosition, defenderPosition) > PRESS_ENGAGE_DISTANCE_METRES)
            {
                return new Systems_PressResult(Systems_PressOutcome.NoPress, 0f, 0, 1f);
            }

            float receiverRelease = (receiverTraits.Agility * 0.6f) + (receiverTraits.Speed * 0.4f);
            float defenderJam = (defenderTraits.Strength * 0.6f) + (defenderTraits.Tackling * 0.4f);
            float edge = defenderJam - receiverRelease;

            if (edge < -0.25f)
            {
                return new Systems_PressResult(Systems_PressOutcome.CleanRelease, 0f, 0, 1f);
            }

            if (edge > 0.35f)
            {
                float pushSign = defenderInsideLeverage
                    ? (receiverPosition.x >= 0f ? 1f : -1f) // funnel toward sideline
                    : (receiverPosition.x >= 0f ? -1f : 1f); // funnel inside to safety help
                return new Systems_PressResult(Systems_PressOutcome.JammedSlowed, pushSign * 1.1f, 16, 0.55f);
            }

            if (defenderInsideLeverage)
            {
                float outsideSign = receiverPosition.x >= 0f ? 1f : -1f;
                return new Systems_PressResult(Systems_PressOutcome.ReroutedOutside, outsideSign * 0.8f, 8, 0.78f);
            }

            float insideSign = receiverPosition.x >= 0f ? -1f : 1f;
            return new Systems_PressResult(Systems_PressOutcome.ReroutedInside, insideSign * 0.8f, 8, 0.78f);
        }
    }
}
