namespace PoFootball.Systems
{
    /// <summary>
    /// Deterministic clock-management directive emitted by Systems_ClockManagerFsm (#2).
    /// </summary>
    public enum Systems_ClockDirective
    {
        NormalTempo = 0,
        TwoMinuteHurryUp = 1,
        ChewClock = 2,
        KneelDown = 3,
        SpikeBall = 4,
        CallTimeout = 5,
        OnsideKick = 6
    }
}
