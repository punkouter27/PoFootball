namespace PoFootball.Systems
{
    /// <summary>
    /// Deterministic, zero-allocation Clock & End-of-Half Manager FSM (#2).
    /// Decides kneel-down, spike, hurry-up, timeout, and onside-kick directives purely
    /// from game clock, score margin, down, and opponent timeouts — 0 ML inference cost.
    /// Equivalent to UE 5.8 deterministic StateTree clock asset & .NET 10 WASM struct FSM.
    /// </summary>
    public static class Systems_ClockManagerFsm
    {
        private const float KNEEL_TIME_PER_DOWN_SECONDS = 5.5f;
        private const float TWO_MINUTE_THRESHOLD_SECONDS = 24f;
        private const float SPIKE_MAX_SECONDS = 12f;
        private const float ONSIDE_MAX_SECONDS = 20f;

        public static Systems_ClockDirective Evaluate(
            int quarter,
            float secondsRemaining,
            int offenseScore,
            int defenseScore,
            int down,
            int offenseTimeouts,
            int defenseTimeouts,
            bool clockRunning,
            bool isKickoffAfterScore)
        {
            int margin = offenseScore - defenseScore;
            bool finalPeriod = quarter >= 4;
            bool endOfHalf = quarter == 2 || finalPeriod;

            if (isKickoffAfterScore)
            {
                if (finalPeriod && margin < 0 && secondsRemaining <= ONSIDE_MAX_SECONDS)
                {
                    return Systems_ClockDirective.OnsideKick;
                }

                return Systems_ClockDirective.NormalTempo;
            }

            if (finalPeriod && margin > 0 && defenseTimeouts == 0)
            {
                int kneelsLeft = 4 - down;
                if (kneelsLeft > 0 && secondsRemaining <= kneelsLeft * KNEEL_TIME_PER_DOWN_SECONDS)
                {
                    return Systems_ClockDirective.KneelDown;
                }
            }

            if (endOfHalf && margin <= 0 && secondsRemaining <= SPIKE_MAX_SECONDS && clockRunning)
            {
                if (offenseTimeouts > 0)
                {
                    return Systems_ClockDirective.CallTimeout;
                }

                if (down <= 3)
                {
                    return Systems_ClockDirective.SpikeBall;
                }
            }

            if (endOfHalf && margin <= 0 && secondsRemaining <= TWO_MINUTE_THRESHOLD_SECONDS)
            {
                return Systems_ClockDirective.TwoMinuteHurryUp;
            }

            if (finalPeriod && margin > 0 && secondsRemaining <= 45f)
            {
                return Systems_ClockDirective.ChewClock;
            }

            return Systems_ClockDirective.NormalTempo;
        }
    }
}
