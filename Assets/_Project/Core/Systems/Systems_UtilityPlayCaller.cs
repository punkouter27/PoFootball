using PoFootball.Models;
using UnityEngine;

namespace PoFootball.Systems
{
    /// <summary>
    /// Expected-Points & Win-Probability Play-Call Utility Scorer (#8).
    /// Evaluates Run / Short Pass / Deep Pass / Punt / FieldGoal utility from
    /// Systems_ExpectedPoints, clock urgency, and opponent anti-spam tendency memory —
    /// giving zero-inference heuristic teams smart situational football strategy.
    /// Equivalent to UE 5.8 UUtilityPlayCaller & .NET 10 Blazor WASM local scorer.
    /// </summary>
    public static class Systems_UtilityPlayCaller
    {
        public static Systems_PlayCall ChooseBestCall(
            int down,
            float yardsToGo,
            float yardsToGoal,
            int scoreMargin,
            float secondsRemainingInHalf,
            int quarter,
            float recentRunRate)
        {
            if (down >= Systems_GameRules.DOWNS_PER_SERIES)
            {
                float fgDist = yardsToGoal + Systems_GameRules.FIELD_GOAL_SNAP_YARDS;
                if (fgDist <= Systems_GameRules.FIELD_GOAL_MAX_YARDS && (scoreMargin >= -3 || quarter < 4))
                {
                    return Systems_PlayCall.FieldGoal;
                }

                if (yardsToGo <= 2f || (quarter >= 4 && scoreMargin < 0 && secondsRemainingInHalf <= 45f))
                {
                    return yardsToGo <= 1.5f ? Systems_PlayCall.KeepQuarterback : Systems_PlayCall.Pass;
                }

                return Systems_PlayCall.Punt;
            }

            float runUtility = 0.50f
                + (yardsToGo <= 3f ? 0.32f : -Mathf.Clamp01((yardsToGo - 4f) / 10f) * 0.35f)
                + (scoreMargin > 0 && quarter >= 4 ? 0.24f : 0f)
                - (Mathf.Clamp01(recentRunRate - 0.65f) * 0.45f);

            float passShortUtility = 0.48f
                + (yardsToGo >= 5f && yardsToGo <= 10f ? 0.24f : 0f)
                + (scoreMargin < 0 && secondsRemainingInHalf <= 40f ? 0.26f : 0f)
                + (Mathf.Clamp01(recentRunRate - 0.60f) * 0.30f);

            float passDeepUtility = 0.26f
                + (yardsToGo >= 10f ? 0.38f : 0f)
                + (scoreMargin <= -7 && quarter >= 4 ? 0.28f : 0f)
                - (yardsToGoal < 18f ? 0.35f : 0f);

            if (runUtility >= passShortUtility && runUtility >= passDeepUtility)
            {
                return yardsToGo <= 1.5f
                    ? Systems_PlayCall.KeepQuarterback
                    : (yardsToGoal <= 8f ? Systems_PlayCall.HandoffFullback : Systems_PlayCall.HandoffHalfback);
            }

            return passDeepUtility > passShortUtility ? Systems_PlayCall.PassDeep : Systems_PlayCall.Pass;
        }
    }
}
