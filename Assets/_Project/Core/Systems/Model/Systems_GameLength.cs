namespace PoFootball.Models
{
    /// <summary>
    /// How long a played game is: its periods, how long each runs, and whether a
    /// tie goes to overtime. Carried by <see cref="Systems_GameModel"/>, which is
    /// what every clock rule reads instead of the Systems_GameRules constants.
    ///
    /// Three lengths exist. <see cref="Standard"/> is the game this project has
    /// always played — four 120 s quarters and the NFL's overtime; <see cref="Full"/>
    /// the same with long quarters. <see cref="QbChallenge"/> is the one-player
    /// mode, played as an arcade game (<see cref="Arcade"/>): one two-minute
    /// period of the player's own possession on a clock that runs in real time,
    /// the computer's drives fast-forwarded between them, and the final whistle
    /// at 0:00 however it stands, because the score being chased is his arcade
    /// score (Systems_ChallengeScoreModel), not the margin.
    ///
    /// The clock RULES that scale with a quarter (the two-minute warning, the
    /// out-of-bounds windows; Systems_GameRules.CLOCK_SCALE) are unchanged: they
    /// are about how fast the clock runs, which is the same in both.
    /// </summary>
    public readonly struct Systems_GameLength
    {
        public readonly int Periods;

        public readonly float PeriodSeconds;

        public readonly bool HasOvertime;

        /// <summary>
        /// The arcade game: the team with the opening snap starts on its own
        /// DRILL_START_YARD_LINE with no kickoff, and after that possession
        /// changes as in football. The clock is the player's: it runs on every
        /// tick of his possession — the dead ball and the wait for the hike
        /// included — and stands while the computer has the ball, which is played
        /// fast and without a pause (Systems_GameFlowSystem.TickDrillClock,
        /// Systems_QbChallengeSystem). No huddle charge, timeouts, warning, kneels
        /// or spikes.
        /// </summary>
        public readonly bool Arcade;

        public Systems_GameLength(int periods, float periodSeconds, bool hasOvertime)
            : this(periods, periodSeconds, hasOvertime, false)
        {
        }

        public Systems_GameLength(int periods, float periodSeconds, bool hasOvertime, bool arcade)
        {
            Periods = periods;
            PeriodSeconds = periodSeconds;
            HasOvertime = hasOvertime;
            Arcade = arcade;
        }

        public static Systems_GameLength Standard => new Systems_GameLength(
            Systems_GameRules.QUARTER_COUNT, Systems_GameRules.QUARTER_SECONDS, true);

        /// <summary>Four long quarters: about an NFL game's number of snaps. See Systems_GameRules.FULL_QUARTER_SECONDS.</summary>
        public static Systems_GameLength Full => new Systems_GameLength(
            Systems_GameRules.QUARTER_COUNT, Systems_GameRules.FULL_QUARTER_SECONDS, true);

        /// <summary>One two-minute, offense-only period on a real-time clock, no overtime.</summary>
        public static Systems_GameLength QbChallenge => new Systems_GameLength(
            1, QB_CHALLENGE_SECONDS, false, true);

        public const float QB_CHALLENGE_SECONDS = 120f;

        /// <summary>The period after which play stops for halftime, or 0 when there is none.</summary>
        public int HalftimeAfter => Periods >= 2 ? Periods / 2 : 0;
    }
}
