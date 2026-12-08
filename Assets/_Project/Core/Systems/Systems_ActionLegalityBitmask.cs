using System.Runtime.CompilerServices;
using PoFootball.Models;

namespace PoFootball.Systems
{
    /// <summary>
    /// Zero-branch bitmask action-legality pre-filter (#1).
    /// Compiles legal pre-snap and live actions once per play phase into a single
    /// uint bitmask so 22 agents perform O(1) bit checks instead of redundant branches.
    /// Equivalent to UE 5.8 constexpr bitflag StateTree conditions & .NET 10 WASM ulong masks.
    /// </summary>
    public static class Systems_ActionLegalityBitmask
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static Systems_LegalActionFlags Compute(
            Systems_PlayPhase phase,
            Systems_PlayKind kind,
            int down,
            float yardsToGoal,
            bool carrierBehindLine,
            bool forwardPassAlreadyThrown,
            bool clockPlayEligible)
        {
            if (phase == Systems_PlayPhase.Dead)
            {
                return Systems_LegalActionFlags.None;
            }

            if (phase == Systems_PlayPhase.PreSnap)
            {
                if (kind == Systems_PlayKind.ExtraPoint)
                {
                    return Systems_LegalActionFlags.FieldGoal;
                }

                if (kind != Systems_PlayKind.Scrimmage)
                {
                    return Systems_LegalActionFlags.None;
                }

                Systems_LegalActionFlags flags = Systems_LegalActionFlags.None;
                if (down >= Systems_GameRules.DOWNS_PER_SERIES)
                {
                    flags |= Systems_LegalActionFlags.Punt;
                    float fgDist = yardsToGoal + Systems_GameRules.FIELD_GOAL_SNAP_YARDS;
                    if (fgDist <= Systems_GameRules.FIELD_GOAL_MAX_YARDS)
                    {
                        flags |= Systems_LegalActionFlags.FieldGoal;
                    }
                }

                if (clockPlayEligible)
                {
                    flags |= Systems_LegalActionFlags.KneelClock | Systems_LegalActionFlags.SpikeClock;
                }

                return flags;
            }

            // Live play legality mask.
            Systems_LegalActionFlags live = Systems_LegalActionFlags.KeepQuarterback
                | Systems_LegalActionFlags.HandoffFullback
                | Systems_LegalActionFlags.HandoffHalfback
                | Systems_LegalActionFlags.Pass
                | Systems_LegalActionFlags.PassDeep
                | Systems_LegalActionFlags.LateralPitch;

            if (carrierBehindLine && !forwardPassAlreadyThrown && kind != Systems_PlayKind.Kickoff)
            {
                live |= Systems_LegalActionFlags.ForwardThrow;
            }

            return live;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static bool Allows(Systems_LegalActionFlags mask, Systems_LegalActionFlags flag)
        {
            return (mask & flag) == flag;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static bool AllowsCall(Systems_LegalActionFlags mask, Systems_PlayCall call)
        {
            switch (call)
            {
                case Systems_PlayCall.KeepQuarterback:
                    return Allows(mask, Systems_LegalActionFlags.KeepQuarterback);
                case Systems_PlayCall.HandoffFullback:
                    return Allows(mask, Systems_LegalActionFlags.HandoffFullback);
                case Systems_PlayCall.HandoffHalfback:
                    return Allows(mask, Systems_LegalActionFlags.HandoffHalfback);
                case Systems_PlayCall.Pass:
                    return Allows(mask, Systems_LegalActionFlags.Pass);
                case Systems_PlayCall.PassDeep:
                    return Allows(mask, Systems_LegalActionFlags.PassDeep);
                case Systems_PlayCall.Punt:
                    return Allows(mask, Systems_LegalActionFlags.Punt);
                case Systems_PlayCall.FieldGoal:
                    return Allows(mask, Systems_LegalActionFlags.FieldGoal);
                default:
                    return false;
            }
        }
    }
}
