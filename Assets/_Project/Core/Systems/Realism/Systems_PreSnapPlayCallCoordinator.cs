using PoFootball.Models;

namespace PoFootball.Systems
{
    public enum Systems_DropTimingKind
    {
        QuickThreeStep = 0, // ~0.9s (45 ticks): slants, hitches, quick outs, RPOs
        IntermediateFiveStep = 1, // ~1.5s (75 ticks): curls, digs, mesh, smash
        DeepSevenStep = 2, // ~2.1s (105 ticks): posts, corners, play-action deep
        ScreenDelay = 3, // ~1.3s (65 ticks): let rushers upfield then dump behind
        ImmediateRun = 4, // ~0.3s (15 ticks): immediate mesh handoff / dive
    }

    public readonly struct Systems_PreSnapPlayCallPlan
    {
        public readonly Systems_PlayCall Call;
        public readonly Systems_DropTimingKind Timing;
        public readonly int TargetReleaseTick;
        public readonly float TargetDropDepthYards;
        public readonly bool IsQuickGame;

        public Systems_PreSnapPlayCallPlan(
            Systems_PlayCall call,
            Systems_DropTimingKind timing,
            int targetReleaseTick,
            float targetDropDepthYards)
        {
            Call = call;
            Timing = timing;
            TargetReleaseTick = targetReleaseTick;
            TargetDropDepthYards = targetDropDepthYards;
            IsQuickGame = timing == Systems_DropTimingKind.QuickThreeStep;
        }
    }

    /// <summary>
    /// Pre-snap offensive play-call & dropback timing coordinator (#5).
    /// Decouples authentic quick-game (3-step, 0.9s), intermediate (5-step, 1.5s),
    /// deep (7-step, 2.1s), screen, and immediate run timing from the fixed RL dropback
    /// latch while staying fully compatible with Contract Revision 19.
    /// </summary>
    public static class Systems_PreSnapPlayCallCoordinator
    {
        public const int QUICK_THREE_STEP_TICKS = 45;
        public const int INTERMEDIATE_FIVE_STEP_TICKS = 75;
        public const int DEEP_SEVEN_STEP_TICKS = 105;
        public const int SCREEN_RELEASE_TICKS = 65;
        public const int IMMEDIATE_RUN_TICKS = 15;

        public static Systems_PreSnapPlayCallPlan PlanFor(
            Systems_PlayDesign design,
            Systems_DefensiveFormation shownDefense,
            int down,
            float yardsToGo)
        {
            if (design.IsNone)
            {
                bool blitzShown = shownDefense == Systems_DefensiveFormation.ZeroBlitz
                    || shownDefense == Systems_DefensiveFormation.Bear46;

                if (blitzShown && yardsToGo >= 4f)
                {
                    return new Systems_PreSnapPlayCallPlan(
                        Systems_PlayCall.Pass, Systems_DropTimingKind.QuickThreeStep,
                        QUICK_THREE_STEP_TICKS, 4.0f);
                }

                if (down == 3 && yardsToGo >= 10f)
                {
                    return new Systems_PreSnapPlayCallPlan(
                        Systems_PlayCall.PassDeep, Systems_DropTimingKind.DeepSevenStep,
                        DEEP_SEVEN_STEP_TICKS, 8.0f);
                }

                return new Systems_PreSnapPlayCallPlan(
                    Systems_PlayCall.Pass, Systems_DropTimingKind.IntermediateFiveStep,
                    INTERMEDIATE_FIVE_STEP_TICKS, 6.5f);
            }

            if (!design.Call.IsPass())
            {
                return new Systems_PreSnapPlayCallPlan(
                    design.Call, Systems_DropTimingKind.ImmediateRun,
                    IMMEDIATE_RUN_TICKS, 2.5f);
            }

            if (HasRoute(design, Systems_Route.Screen))
            {
                return new Systems_PreSnapPlayCallPlan(
                    design.Call, Systems_DropTimingKind.ScreenDelay,
                    SCREEN_RELEASE_TICKS, 7.5f);
            }

            if (HasRoute(design, Systems_Route.Slant) || HasRoute(design, Systems_Route.Hitch))
            {
                return new Systems_PreSnapPlayCallPlan(
                    design.Call, Systems_DropTimingKind.QuickThreeStep,
                    QUICK_THREE_STEP_TICKS, 4.0f);
            }

            if (design.Call == Systems_PlayCall.PassDeep
                || HasRoute(design, Systems_Route.Fake)
                || HasRoute(design, Systems_Route.Post))
            {
                return new Systems_PreSnapPlayCallPlan(
                    design.Call, Systems_DropTimingKind.DeepSevenStep,
                    DEEP_SEVEN_STEP_TICKS, 8.0f);
            }

            return new Systems_PreSnapPlayCallPlan(
                design.Call, Systems_DropTimingKind.IntermediateFiveStep,
                INTERMEDIATE_FIVE_STEP_TICKS, 6.5f);
        }

        private static bool HasRoute(Systems_PlayDesign design, Systems_Route route)
        {
            return design.TightEnd == route
                || design.LeftReceiver == route
                || design.RightReceiver == route
                || design.Fullback == route
                || design.Halfback == route;
        }
    }
}
