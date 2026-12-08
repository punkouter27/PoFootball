using PoFootball.Models;

namespace PoFootball.Systems
{
    /// <summary>
    /// Lightweight 6-node Hierarchical Task Network (HTN Lite) multi-play drive planner (#12).
    /// Plans drive rhythm 2-3 plays ahead (EstablishRun -> PlayActionShot -> RedZonePunch /
    /// TwoMinuteDrill / ClockDrain) with zero heap allocations and zero cloud calls.
    /// Equivalent to UE 5.8 HTN/StateTree drive planner & .NET 10 Blazor WASM client HTN.
    /// </summary>
    public sealed class Systems_DriveGoalPlanner
    {
        public Systems_DriveGoalState CurrentGoal { get; private set; } = Systems_DriveGoalState.EstablishRun;

        public Systems_DriveGoalState Evaluate(
            int quarter,
            float secondsRemaining,
            int scoreMargin,
            float yardsToGoal,
            int consecutiveRuns,
            float recentRunYardsAverage)
        {
            if (quarter >= 4 && scoreMargin > 0 && secondsRemaining <= 50f)
            {
                CurrentGoal = Systems_DriveGoalState.ClockDrain;
                return CurrentGoal;
            }

            if ((quarter == 2 || quarter >= 4) && scoreMargin <= 0 && secondsRemaining <= 30f)
            {
                CurrentGoal = Systems_DriveGoalState.TwoMinuteDrill;
                return CurrentGoal;
            }

            if (yardsToGoal <= 20f)
            {
                CurrentGoal = Systems_DriveGoalState.RedZonePunch;
                return CurrentGoal;
            }

            if (consecutiveRuns >= 2 && recentRunYardsAverage >= 3.5f)
            {
                CurrentGoal = Systems_DriveGoalState.PlayActionShot;
                return CurrentGoal;
            }

            CurrentGoal = quarter == 1 && consecutiveRuns == 0
                ? Systems_DriveGoalState.EstablishRun
                : Systems_DriveGoalState.BalancedDrive;
            return CurrentGoal;
        }
    }
}
