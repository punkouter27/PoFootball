using UnityEngine;

namespace PoFootball.Models
{
    /// <summary>
    /// The QB challenge's arcade score: points for what the human's offense does,
    /// in place of the scoreboard's official one (Systems_GameLength.Arcade:
    /// his possessions on his clock, the computer's fast-forwarded between
    /// them). The official score would only count his touchdowns; this counts
    /// the yards, the chains and the big plays as well, and pays more for doing
    /// them in a row.
    ///
    ///   - a yard gained is a point; lost yards cost nothing but the streak;
    ///   - a first down is <see cref="FIRST_DOWN_POINTS"/>, a gain of
    ///     <see cref="BIG_PLAY_YARDS"/> or more another <see cref="BIG_PLAY_POINTS"/>;
    ///   - a touchdown is <see cref="TOUCHDOWN_POINTS"/>, a field goal
    ///     <see cref="FIELD_GOAL_POINTS"/>;
    ///   - a successful play (a first down, a score, or <see cref="STREAK_YARDS"/>
    ///     or more) builds the streak, and every play's points are multiplied by
    ///     1 + <see cref="STREAK_STEP"/> per play of streak already built, up to
    ///     <see cref="MAX_MULTIPLIER"/>; any other play breaks it;
    ///   - an interception or a lost fumble costs <see cref="TURNOVER_POINTS"/>
    ///     (never below zero) and breaks the streak.
    ///
    /// Registered in every played game and fed only by Systems_QbChallengeSystem,
    /// so outside the challenge it simply stays at zero. Pure: no Unity calls but
    /// Mathf, so the rules are tested directly.
    /// </summary>
    public sealed class Systems_ChallengeScoreModel
    {
        public const int FIRST_DOWN_POINTS = 10;
        public const int TOUCHDOWN_POINTS = 100;
        public const int FIELD_GOAL_POINTS = 30;
        public const int TURNOVER_POINTS = 25;
        public const int BIG_PLAY_POINTS = 25;
        public const float BIG_PLAY_YARDS = 20f;
        public const float STREAK_YARDS = 4f;
        public const float STREAK_STEP = 0.5f;
        public const float MAX_MULTIPLIER = 3f;

        public int Points { get; private set; }

        /// <summary>Successful plays in a row, the one just scored included.</summary>
        public int Streak { get; private set; }

        /// <summary>What the next successful play's points are multiplied by.</summary>
        public float Multiplier => MultiplierFor(Streak);

        public int Touchdowns { get; private set; }

        public int FirstDowns { get; private set; }

        public int Turnovers { get; private set; }

        public int Plays { get; private set; }

        /// <summary>Points the last play earned, negative for a turnover.</summary>
        public int LastAward { get; private set; }

        /// <summary>One line for the banner: "+34 · FIRST DOWN x1.5", "-25 · TURNOVER".</summary>
        public string LastLabel { get; private set; } = string.Empty;

        /// <summary>Moves on every recorded play, so a view can tell a new one from a repeat of the same award.</summary>
        public int Version { get; private set; }

        public static float MultiplierFor(int streak)
        {
            return Mathf.Min(1f + STREAK_STEP * Mathf.Max(streak, 0), MAX_MULTIPLIER);
        }

        /// <summary>
        /// Scores one of the human's snaps. <paramref name="result"/> is what the
        /// play itself came to (Systems_DownResolvedMessage.PlayResult, before the
        /// clock renamed it); <paramref name="yards"/> the yards the offense is
        /// credited with. A down a flag replaced scores nothing and leaves the
        /// streak alone.
        /// </summary>
        public void Record(Systems_DownResult result, float yards)
        {
            if (result == Systems_DownResult.Penalty)
            {
                return;
            }

            Plays++;
            Version++;

            if (result == Systems_DownResult.Interception || result == Systems_DownResult.FumbleLost)
            {
                Turnovers++;
                Streak = 0;
                LastAward = -Mathf.Min(TURNOVER_POINTS, Points);
                Points += LastAward;
                LastLabel = $"{LastAward} · TURNOVER";
                return;
            }

            int gained = Mathf.Max(0, Mathf.RoundToInt(yards));
            int basePoints = gained;
            string what = gained > 0 ? $"{gained} YD" : string.Empty;

            bool firstDown = result == Systems_DownResult.FirstDown;
            bool touchdown = result == Systems_DownResult.Touchdown;
            bool fieldGoal = result == Systems_DownResult.FieldGoalGood;

            if (firstDown)
            {
                FirstDowns++;
                basePoints += FIRST_DOWN_POINTS;
                what = "FIRST DOWN";
            }

            if (yards >= BIG_PLAY_YARDS)
            {
                basePoints += BIG_PLAY_POINTS;
                what = "BIG PLAY";
            }

            if (touchdown)
            {
                Touchdowns++;
                basePoints += TOUCHDOWN_POINTS;
                what = "TOUCHDOWN";
            }

            if (fieldGoal)
            {
                basePoints += FIELD_GOAL_POINTS;
                what = "FIELD GOAL";
            }

            bool success = firstDown || touchdown || fieldGoal || yards >= STREAK_YARDS;

            if (!success)
            {
                Streak = 0;
                LastAward = basePoints;
                Points += LastAward;
                LastLabel = basePoints > 0 ? $"+{basePoints} · {what}" : "STREAK OVER";
                return;
            }

            float multiplier = MultiplierFor(Streak);
            Streak++;

            LastAward = Mathf.RoundToInt(basePoints * multiplier);
            Points += LastAward;
            LastLabel = multiplier > 1f
                ? $"+{LastAward} · {what} x{multiplier:0.#}"
                : $"+{LastAward} · {what}";
        }
    }
}
