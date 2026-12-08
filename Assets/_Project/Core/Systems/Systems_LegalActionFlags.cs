using System;

namespace PoFootball.Systems
{
    /// <summary>
    /// Bitmask of legal pre-snap and live actions compiled once per play phase (#1).
    /// </summary>
    [Flags]
    public enum Systems_LegalActionFlags : uint
    {
        None = 0u,
        KeepQuarterback = 1u << 0,
        HandoffFullback = 1u << 1,
        HandoffHalfback = 1u << 2,
        Pass = 1u << 3,
        PassDeep = 1u << 4,
        Punt = 1u << 5,
        FieldGoal = 1u << 6,
        ForwardThrow = 1u << 7,
        LateralPitch = 1u << 8,
        KneelClock = 1u << 9,
        SpikeClock = 1u << 10
    }
}
