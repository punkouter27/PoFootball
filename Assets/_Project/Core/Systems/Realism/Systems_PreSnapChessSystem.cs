using PoFootball.Models;
using UnityEngine;

namespace PoFootball.Systems
{
    public enum Systems_OffenseTempo
    {
        ChewClock = 0,
        Normal = 1,
        HurryUp = 2,
    }

    public enum Systems_HardCountOutcome
    {
        NoJump = 0,
        DefenseDrawnOffside = 1,
        OffenseFalseStart = 2,
        DelayOfGameExpired = 3,
    }

    /// <summary>
    /// Live 40/25-second play clock, hard counts, pre-snap box-count audibles, and
    /// offensive-substitution defensive matchup windows (#19).
    /// </summary>
    public sealed class Systems_PreSnapChessSystem
    {
        public const float PLAY_CLOCK_STANDARD_SECONDS = 40f;
        public const float PLAY_CLOCK_ADMIN_SECONDS = 25f;
        public const float DEFENSIVE_SUB_WINDOW_SECONDS = 4.0f;

        public float PlayClockRemaining { get; private set; } = PLAY_CLOCK_STANDARD_SECONDS;
        public float DefenseSubLockRemaining { get; private set; }
        public bool IsDelayOfGame => PlayClockRemaining <= 0f;
        public bool CanSnapNow => DefenseSubLockRemaining <= 0f && PlayClockRemaining > 0f;

        /// <summary>Resets the play clock for the next snap (40s normal, 25s after admin stoppage/penalty).</summary>
        public void ResetPlayClock(bool afterAdminStoppage, bool offenseSubstitutedLate)
        {
            PlayClockRemaining = afterAdminStoppage
                ? PLAY_CLOCK_ADMIN_SECONDS
                : PLAY_CLOCK_STANDARD_SECONDS;
            DefenseSubLockRemaining = offenseSubstitutedLate ? DEFENSIVE_SUB_WINDOW_SECONDS : 0f;
        }

        /// <summary>Advances the pre-snap play clock and defensive substitution hold window.</summary>
        public void Tick(float deltaSeconds)
        {
            float dt = Mathf.Max(0f, deltaSeconds);
            PlayClockRemaining = Mathf.Max(0f, PlayClockRemaining - dt);
            if (DefenseSubLockRemaining > 0f)
            {
                DefenseSubLockRemaining = Mathf.Max(0f, DefenseSubLockRemaining - dt);
            }
        }

        /// <summary>Recommended snap-threshold remaining on the play clock for the chosen tempo.</summary>
        public static float TargetSnapRemainingSeconds(Systems_OffenseTempo tempo)
        {
            switch (tempo)
            {
                case Systems_OffenseTempo.ChewClock:
                    return 3.0f;
                case Systems_OffenseTempo.HurryUp:
                    return 28.0f;
                default:
                    return 12.0f;
            }
        }

        /// <summary>
        /// Executes a pre-snap hard count (e.g., on 4th-and-short) trading play-clock burn
        /// and offensive false-start risk for a chance to draw the defense offside.
        /// </summary>
        public Systems_HardCountOutcome RunHardCount(
            float offenseDiscipline,
            float defenseDiscipline,
            bool loudAwayStadium,
            float roll01)
        {
            PlayClockRemaining = Mathf.Max(0f, PlayClockRemaining - 3.5f);
            if (PlayClockRemaining <= 0f)
            {
                return Systems_HardCountOutcome.DelayOfGameExpired;
            }

            float drawChance = Mathf.Clamp(0.16f - (defenseDiscipline * 0.08f), 0.04f, 0.28f);
            float falseStartChance = Mathf.Clamp(
                (0.08f - (offenseDiscipline * 0.04f)) * (loudAwayStadium ? 1.5f : 1.0f),
                0.02f, 0.20f);

            if (roll01 < drawChance)
            {
                return Systems_HardCountOutcome.DefenseDrawnOffside;
            }

            if (roll01 < drawChance + falseStartChance)
            {
                return Systems_HardCountOutcome.OffenseFalseStart;
            }

            return Systems_HardCountOutcome.NoJump;
        }

        /// <summary>
        /// Pre-snap audible check at the line of scrimmage:
        /// checks out of runs into quick passes against an 8-man box or ZeroBlitz, and checks
        /// out of passes into a run against a light 6-man box / Cover2 / Nickel shell.
        /// </summary>
        public static Systems_PlayCall EvaluateLineAudible(
            Systems_PlayCall originalCall,
            Systems_DefensiveFormation shownDefense,
            int defendersInBox,
            float yardsToGo,
            out bool audibled)
        {
            audibled = false;

            bool isRun = originalCall == Systems_PlayCall.HandoffHalfback
                || originalCall == Systems_PlayCall.HandoffFullback;

            // Stacked box or ZeroBlitz vs a called run -> audible to quick Pass (hot slant/flat).
            if (isRun && (defendersInBox >= 8
                || shownDefense == Systems_DefensiveFormation.ZeroBlitz
                || shownDefense == Systems_DefensiveFormation.Bear46))
            {
                audibled = true;
                return Systems_PlayCall.Pass;
            }

            // Light box / two-high shell on short-to-medium yardage vs deep pass -> check to run!
            if (originalCall == Systems_PlayCall.PassDeep
                && defendersInBox <= 6
                && yardsToGo <= 5.5f
                && (shownDefense == Systems_DefensiveFormation.Cover2
                    || shownDefense == Systems_DefensiveFormation.Nickel))
            {
                audibled = true;
                return Systems_PlayCall.HandoffHalfback;
            }

            return originalCall;
        }
    }
}
