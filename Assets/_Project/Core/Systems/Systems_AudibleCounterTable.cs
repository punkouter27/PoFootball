using PoFootball.Models;

namespace PoFootball.Systems
{
    /// <summary>
    /// Pre-snap coverage-shell audible & hot-route counter table (#3).
    /// O(1) lookup mapping detected defensive front to an optimal hot route & call
    /// adjustment without widening ML-Agents observations.
    /// Equivalent to UE 5.8 UDataAsset lookup matrix & .NET 10 FrozenDictionary.
    /// </summary>
    public static class Systems_AudibleCounterTable
    {
        public static bool TryGetHotAudible(
            Systems_DefensiveFormation defenseFront,
            float yardsToGo,
            out Systems_Route hotRoute,
            out Systems_PlayCall recommendedCall)
        {
            switch (defenseFront)
            {
                case Systems_DefensiveFormation.ZeroBlitz:
                    hotRoute = Systems_Route.Slant;
                    recommendedCall = Systems_PlayCall.Pass;
                    return true;

                case Systems_DefensiveFormation.Bear46:
                    hotRoute = Systems_Route.Out;
                    recommendedCall = yardsToGo <= 3f ? Systems_PlayCall.Pass : Systems_PlayCall.PassDeep;
                    return true;

                case Systems_DefensiveFormation.Cover2:
                    hotRoute = Systems_Route.Post;
                    recommendedCall = yardsToGo >= 7f ? Systems_PlayCall.PassDeep : Systems_PlayCall.HandoffHalfback;
                    return true;

                case Systems_DefensiveFormation.Cover3:
                    hotRoute = Systems_Route.Curl;
                    recommendedCall = Systems_PlayCall.Pass;
                    return true;

                case Systems_DefensiveFormation.Nickel:
                    hotRoute = Systems_Route.Drag;
                    recommendedCall = yardsToGo <= 5f ? Systems_PlayCall.HandoffFullback : Systems_PlayCall.Pass;
                    return true;

                default:
                    hotRoute = Systems_Route.Block;
                    recommendedCall = Systems_PlayCall.None;
                    return false;
            }
        }
    }
}
