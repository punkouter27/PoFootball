namespace PoFootball.Models
{
    /// <summary>
    /// Live recommendation from the local Sentis / analytical Neural Coach Advisor
    /// on fourth downs, two-point tries, and late-game clock situations.
    /// </summary>
    public sealed class Systems_CoachAdviceModel
    {
        public bool IsActive { get; private set; }
        public string RecommendedAction { get; private set; } = string.Empty;
        public float WinProbabilityDeltaPercent { get; private set; }
        public float GoWinProbability { get; private set; }
        public float KickWinProbability { get; private set; }
        public float PuntWinProbability { get; private set; }
        public string SourceLabel { get; private set; } = "NEURAL COACH";
        public int Revision { get; private set; }

        public void SetAdvice(
            string recommendedAction,
            float winProbabilityDeltaPercent,
            float goWinProbability,
            float kickWinProbability,
            float puntWinProbability,
            string sourceLabel)
        {
            IsActive = !string.IsNullOrEmpty(recommendedAction);
            RecommendedAction = recommendedAction ?? string.Empty;
            WinProbabilityDeltaPercent = winProbabilityDeltaPercent;
            GoWinProbability = goWinProbability;
            KickWinProbability = kickWinProbability;
            PuntWinProbability = puntWinProbability;
            SourceLabel = string.IsNullOrEmpty(sourceLabel) ? "NEURAL COACH" : sourceLabel;
            Revision++;
        }

        public void Clear()
        {
            if (!IsActive)
            {
                return;
            }

            IsActive = false;
            RecommendedAction = string.Empty;
            WinProbabilityDeltaPercent = 0f;
            Revision++;
        }
    }
}
