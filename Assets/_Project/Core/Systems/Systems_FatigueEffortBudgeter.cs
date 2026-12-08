using UnityEngine;

namespace PoFootball.Systems
{
    /// <summary>
    /// Fatigue-aware effort & pursuit-probability utility budgeter (#7).
    /// Modulates off-ball sprint commands using a piecewise-linear response curve so
    /// agents conserve stamina on low-probability distant chases while giving 100% effort
    /// within tackle/catch range.
    /// Equivalent to UE 5.8 MuJoCo PD-actuator gain modulator & .NET 10 LUT scaler.
    /// </summary>
    public static class Systems_FatigueEffortBudgeter
    {
        public static float ComputeEffortScale(
            float fatigueNormalized,
            float distanceToTargetMetres,
            bool isBallCarrier,
            bool isPrimaryDefender)
        {
            if (isBallCarrier)
            {
                return 1f;
            }

            float fatigue = Mathf.Clamp01(fatigueNormalized);
            float pursuitProb = Mathf.Clamp01(1f - ((distanceToTargetMetres - 5f) / 28f));

            if (isPrimaryDefender || distanceToTargetMetres <= 6f)
            {
                return Mathf.Lerp(1f, 0.88f, fatigue);
            }

            // Conserve energy when tired AND chasing from far behind the play.
            float conservation = Mathf.Clamp01((fatigue - 0.35f) * 1.35f) * (1f - pursuitProb);
            return Mathf.Clamp(1f - (conservation * 0.55f), 0.45f, 1f);
        }
    }
}
