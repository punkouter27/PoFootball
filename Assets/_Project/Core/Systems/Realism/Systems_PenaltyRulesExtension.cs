using PoFootball.Models;
using UnityEngine;

namespace PoFootball.Systems
{
    public enum Systems_NeutralZoneCall
    {
        None = 0,
        DeadBallEncroachment = 1, // Defender made contact pre-snap -> whistle dead
        DeadBallUnabatedToQb = 2, // Defender has clean unabated path to QB -> whistle dead
        LiveFreePlayOffside = 3,  // Defender in neutral zone at snap -> PLAY CONTINUES ("free play"!)
    }

    public readonly struct Systems_FreePlayResolution
    {
        public readonly bool AcceptPenalty;
        public readonly float ResultingSpotY;
        public readonly bool AutomaticFirstDown;

        public Systems_FreePlayResolution(bool acceptPenalty, float resultingSpotY, bool automaticFirstDown)
        {
            AcceptPenalty = acceptPenalty;
            ResultingSpotY = resultingSpotY;
            AutomaticFirstDown = automaticFirstDown;
        }
    }

    public readonly struct Systems_ReplayReviewResult
    {
        public readonly bool Triggered;
        public readonly bool Overturned;
        public readonly bool ChargeTimeout;

        public Systems_ReplayReviewResult(bool triggered, bool overturned, bool chargeTimeout)
        {
            Triggered = triggered;
            Overturned = overturned;
            ChargeTimeout = chargeTimeout;
        }
    }

    /// <summary>
    /// Authentic NFL rule nuances: live offside "free plays", 10-second clock runoff inside
    /// 2 minutes, intentional-grounding safeties in the end zone, and booth/coach replay review (#18).
    /// </summary>
    public static class Systems_PenaltyRulesExtension
    {
        public const float TEN_SECOND_RUNOFF_NFL_SECONDS = 10f;

        /// <summary>
        /// Distinguishes dead-ball encroachment / unabated-to-QB from a live offside FREE PLAY.
        /// </summary>
        public static Systems_NeutralZoneCall EvaluateNeutralZoneFoul(
            bool defenderInNeutralZone,
            bool contactedOffensePreSnap,
            bool unabatedPathToQuarterback,
            bool ballSnapped)
        {
            if (!defenderInNeutralZone)
            {
                return Systems_NeutralZoneCall.None;
            }

            if (contactedOffensePreSnap)
            {
                return Systems_NeutralZoneCall.DeadBallEncroachment;
            }

            if (unabatedPathToQuarterback)
            {
                return Systems_NeutralZoneCall.DeadBallUnabatedToQb;
            }

            return ballSnapped
                ? Systems_NeutralZoneCall.LiveFreePlayOffside
                : Systems_NeutralZoneCall.None;
        }

        /// <summary>
        /// Resolves the offense's accept-vs.-decline decision after a live offside free play:
        /// declines the 5-yard flag if the offense scored or gained more than 5 yards without turning it over,
        /// and accepts the 5-yard penalty (wiping out an interception or incompletion!).
        /// </summary>
        public static Systems_FreePlayResolution ResolveFreePlayChoice(
            float lineOfScrimmageY,
            float yardsToGo,
            Systems_PlayOutcome playOutcome,
            float playNetYards,
            bool turnoverOccurred)
        {
            float penaltyYards = 5f;
            float penaltySpotY = Mathf.Min(
                lineOfScrimmageY + (penaltyYards * Systems_FieldModel.YARD),
                Systems_FieldModel.ATTACKING_GOAL_LINE_Y - Systems_FieldModel.YARD);

            if (turnoverOccurred || playOutcome == Systems_PlayOutcome.Incompletion || playOutcome == Systems_PlayOutcome.Sack)
            {
                return new Systems_FreePlayResolution(true, penaltySpotY, penaltyYards >= yardsToGo);
            }

            if (playOutcome == Systems_PlayOutcome.Touchdown || playNetYards > penaltyYards)
            {
                float playSpotY = Mathf.Min(
                    lineOfScrimmageY + (playNetYards * Systems_FieldModel.YARD),
                    Systems_FieldModel.ATTACKING_GOAL_LINE_Y);
                return new Systems_FreePlayResolution(false, playSpotY, playNetYards >= yardsToGo);
            }

            return new Systems_FreePlayResolution(true, penaltySpotY, penaltyYards >= yardsToGo);
        }

        /// <summary>
        /// Computes scaled 10-second clock runoff inside the final 2 minutes of a half when
        /// the offense commits a clock-stopping foul and has no timeouts remaining.
        /// </summary>
        public static float ComputeTenSecondRunoffSeconds(
            int quarter,
            float secondsRemaining,
            bool offensiveClockStoppingFoul,
            int offenseTimeoutsRemaining,
            bool defenseDeclinesRunoff)
        {
            bool endOfHalf = quarter == 2 || quarter == 4;
            if (!endOfHalf || !offensiveClockStoppingFoul || defenseDeclinesRunoff)
            {
                return 0f;
            }

            if (secondsRemaining > Systems_GameRules.TWO_MINUTE_WARNING_SECONDS)
            {
                return 0f;
            }

            if (offenseTimeoutsRemaining > 0)
            {
                return 0f;
            }

            float scaledRunoff = TEN_SECOND_RUNOFF_NFL_SECONDS * Systems_GameRules.CLOCK_SCALE;
            return Mathf.Min(secondsRemaining, scaledRunoff);
        }

        /// <summary>Intentional grounding committed while the passer is in his own end zone is a Safety.</summary>
        public static bool IsIntentionalGroundingSafety(Vector2 throwOrigin)
        {
            return throwOrigin.y <= Systems_FieldModel.OWN_GOAL_LINE_Y;
        }

        /// <summary>
        /// Evaluates a booth review (automatic inside 2 minutes or on turnovers/scores) or
        /// a coach's challenge on a tight ruling (margin within 0.35 m of the line/chalk).
        /// </summary>
        public static Systems_ReplayReviewResult EvaluateReplayReview(
            bool isScoringOrTurnover,
            bool insideTwoMinutes,
            bool coachHasChallengesAndTimeout,
            float rulingErrorMarginMetres,
            float overturnRoll01)
        {
            bool boothAutomatic = isScoringOrTurnover || insideTwoMinutes;
            bool tightCall = Mathf.Abs(rulingErrorMarginMetres) <= 0.35f;

            if (!tightCall)
            {
                return new Systems_ReplayReviewResult(false, false, false);
            }

            if (!boothAutomatic && !coachHasChallengesAndTimeout)
            {
                return new Systems_ReplayReviewResult(false, false, false);
            }

            // Clear-and-obvious overturn probability rises as the error margin is tighter/mis-spotted.
            float overturnChance = Mathf.Lerp(0.45f, 0.15f, Mathf.Abs(rulingErrorMarginMetres) / 0.35f);
            bool overturned = overturnRoll01 < overturnChance;
            bool chargeTimeout = !boothAutomatic && !overturned;
            return new Systems_ReplayReviewResult(true, overturned, chargeTimeout);
        }
    }
}
