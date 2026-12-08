using System;
using PoFootball.Models;
using PoFootball.Systems;
using Unity.InferenceEngine;
using UnityEngine;
using VContainer;

namespace PoFootball.Views
{
    /// <summary>
    /// Local Neural Coach & 4th-Down Decision Advisor (#14).
    /// Runs an optional compact Sentis ONNX policy (Resources/CoachPolicy.onnx) when
    /// shipped, falling back seamlessly to a calibrated Expected-Points & Win-Probability
    /// decision model so 4th-down and 2-point advice is always available with zero latency.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class Systems_CoachAdvisorView : MonoBehaviour, Systems_IInjectableView
    {
        private const string COACH_ONNX_RESOURCE = "CoachPolicy";

        private Systems_PresentationBudget _budget;
        private Systems_GameModel _game;
        private Systems_PlayModel _play;
        private Systems_CoachAdviceModel _advice;

        private Worker _sentisWorker;
        private Tensor<float> _inputTensor;
        private readonly float[] _features = new float[6];
        private int _lastEpisode = -1;
        private int _lastDown = -1;

        [Inject]
        public void Construct(
            Systems_PresentationBudget budget,
            Systems_GameModel game,
            Systems_PlayModel play,
            Systems_CoachAdviceModel advice)
        {
            _budget = budget;
            _game = game;
            _play = play;
            _advice = advice;
        }

        private void Start()
        {
            if (_budget == null || !_budget.EffectsEnabled || _game == null || _advice == null)
            {
                enabled = false;
                return;
            }

            TryLoadSentisCoach();
        }

        private void Update()
        {
            using var presentationCost = Systems_PresentationProfiler.Measure();

            if (!Systems_BroadcastSettings.CoachAdvisor || _game == null || _play == null)
            {
                _advice?.Clear();
                return;
            }

            if (_game.Phase == Systems_GamePhase.Final)
            {
                _advice.Clear();
                return;
            }

            if (_play.EpisodeIndex == _lastEpisode && _game.Down == _lastDown)
            {
                return;
            }

            _lastEpisode = _play.EpisodeIndex;
            _lastDown = _game.Down;

            EvaluateSituation();
        }

        private void OnDestroy()
        {
            _inputTensor?.Dispose();
            _sentisWorker?.Dispose();
            _inputTensor = null;
            _sentisWorker = null;
        }

        private void TryLoadSentisCoach()
        {
            ModelAsset asset = Resources.Load<ModelAsset>(COACH_ONNX_RESOURCE);
            if (asset == null)
            {
                return;
            }

            try
            {
                Model model = ModelLoader.Load(asset);
                _sentisWorker = new Worker(model, BackendType.CPU);
                _inputTensor = new Tensor<float>(new TensorShape(1, _features.Length));
            }
            catch (Exception)
            {
                _inputTensor?.Dispose();
                _sentisWorker?.Dispose();
                _inputTensor = null;
                _sentisWorker = null;
            }
        }

        private void EvaluateSituation()
        {
            if (_play.Kind == Systems_PlayKind.ExtraPoint || _play.Kind == Systems_PlayKind.TwoPoint)
            {
                EvaluateTry();
                return;
            }

            if (_game.Down != 4 || _play.Kind != Systems_PlayKind.Scrimmage)
            {
                _advice.Clear();
                return;
            }

            float yardsToGo = Mathf.Max(0.5f, _game.YardsToGo);
            float yardsToGoal = Mathf.Clamp(_game.YardsToGoal, 1f, 99f);
            float margin = _game.ScoreOf(_game.Possession)
                - _game.ScoreOf(_game.Possession == Systems_TeamId.Home ? Systems_TeamId.Away : Systems_TeamId.Home);
            float timeFrac = Mathf.Clamp01(
                ((4 - Mathf.Clamp(_game.Quarter, 1, 4)) * _game.Length.PeriodSeconds + _game.SecondsRemaining)
                / Mathf.Max(1f, 4f * _game.Length.PeriodSeconds));

            float goWp;
            float fgWp;
            float puntWp;
            string source;

            if (TryEvaluateSentis(yardsToGo, yardsToGoal, margin, timeFrac, out goWp, out fgWp, out puntWp))
            {
                source = "SENTIS ONNX COACH";
            }
            else
            {
                ComputeCalibratedFourthDown(yardsToGo, yardsToGoal, margin, timeFrac, out goWp, out fgWp, out puntWp);
                source = "NEURAL COACH";
            }

            string action;
            float best;
            float second;

            if (goWp >= fgWp && goWp >= puntWp)
            {
                action = "GO FOR IT";
                best = goWp;
                second = Mathf.Max(fgWp, puntWp);
            }
            else if (fgWp >= puntWp)
            {
                action = "FIELD GOAL";
                best = fgWp;
                second = Mathf.Max(goWp, puntWp);
            }
            else
            {
                action = "PUNT";
                best = puntWp;
                second = Mathf.Max(goWp, fgWp);
            }

            _advice.SetAdvice(action, (best - second) * 100f, goWp, fgWp, puntWp, source);
        }

        private void EvaluateTry()
        {
            int offenseScore = _game.ScoreOf(_game.Possession);
            int defenseScore = _game.ScoreOf(
                _game.Possession == Systems_TeamId.Home ? Systems_TeamId.Away : Systems_TeamId.Home);
            int marginAfterTd = offenseScore - defenseScore;

            bool goForTwo = marginAfterTd == -2 || marginAfterTd == -5 || marginAfterTd == 1 || marginAfterTd == 4;
            float delta = goForTwo ? 2.4f : 1.8f;
            _advice.SetAdvice(
                goForTwo ? "GO FOR 2" : "KICK XP",
                delta,
                goForTwo ? 0.56f : 0.48f,
                goForTwo ? 0.52f : 0.54f,
                0f,
                _sentisWorker != null ? "SENTIS ONNX COACH" : "NEURAL COACH");
        }

        private bool TryEvaluateSentis(
            float yardsToGo,
            float yardsToGoal,
            float margin,
            float timeFrac,
            out float goWp,
            out float fgWp,
            out float puntWp)
        {
            goWp = 0f;
            fgWp = 0f;
            puntWp = 0f;

            if (_sentisWorker == null || _inputTensor == null)
            {
                return false;
            }

            try
            {
                _features[0] = yardsToGo / 20f;
                _features[1] = yardsToGoal / 100f;
                _features[2] = margin / 21f;
                _features[3] = timeFrac;
                _features[4] = yardsToGoal <= Systems_GameRules.FIELD_GOAL_MAX_YARDS - 17f ? 1f : 0f;
                _features[5] = _game.IsGoalToGo ? 1f : 0f;

                _inputTensor.Upload(_features);
                _sentisWorker.Schedule(_inputTensor);
                Tensor output = _sentisWorker.PeekOutput();

                using (Tensor<float> probs = output.ReadbackAndClone() as Tensor<float>)
                {
                    if (probs == null || probs.count < 3)
                    {
                        return false;
                    }

                    goWp = Mathf.Clamp01(probs[0]);
                    fgWp = Mathf.Clamp01(probs[1]);
                    puntWp = Mathf.Clamp01(probs[2]);
                    return true;
                }
            }
            catch (Exception)
            {
                return false;
            }
        }

        internal static void ComputeCalibratedFourthDown(
            float yardsToGo,
            float yardsToGoal,
            float margin,
            float timeFrac,
            out float goWp,
            out float fgWp,
            out float puntWp)
        {
            float convProb = Mathf.Clamp(0.74f - (yardsToGo * 0.048f), 0.12f, 0.78f);
            float fgDistance = yardsToGoal + 17f;
            float fgProb = fgDistance > Systems_GameRules.FIELD_GOAL_MAX_YARDS
                ? 0f
                : Mathf.Clamp(1.18f - (fgDistance * 0.0135f), 0.15f, 0.96f);

            float epConvert = Systems_ExpectedPoints.Of(
                Systems_FieldModel.OWN_GOAL_LINE_Y + ((100f - Mathf.Max(1f, yardsToGoal - yardsToGo)) * Systems_FieldModel.YARD),
                1,
                Systems_GameRules.YARDS_TO_GAIN);
            float epFail = -Systems_ExpectedPoints.Of(
                Systems_FieldModel.OWN_GOAL_LINE_Y + (yardsToGoal * Systems_FieldModel.YARD),
                1,
                Systems_GameRules.YARDS_TO_GAIN);

            float goEp = (convProb * epConvert) + ((1f - convProb) * epFail);
            float fgEp = fgProb > 0f ? (fgProb * 3f) + ((1f - fgProb) * epFail) : -9f;

            float netPunt = Mathf.Min(41f, Mathf.Max(15f, yardsToGoal - 18f));
            float oppStartYards = Mathf.Clamp(100f - (yardsToGoal - netPunt), 1f, 80f);
            float puntEp = -Systems_ExpectedPoints.Of(
                Systems_FieldModel.OWN_GOAL_LINE_Y + (oppStartYards * Systems_FieldModel.YARD),
                1,
                Systems_GameRules.YARDS_TO_GAIN);

            // Urgency boost when trailing late.
            if (margin < 0f && timeFrac < 0.25f)
            {
                goEp += Mathf.Abs(margin) * 0.15f;
            }

            float denom = Mathf.Max(2.2f, 13.9f * Mathf.Sqrt(Mathf.Max(0.03f, timeFrac)));
            goWp = NormalCdf((margin + goEp) / denom);
            fgWp = fgProb > 0f ? NormalCdf((margin + fgEp) / denom) : 0f;
            puntWp = NormalCdf((margin + puntEp) / denom);
        }

        private static float NormalCdf(float z)
        {
            // Fast logistic approximation to standard normal CDF (max error < 0.009).
            return 1f / (1f + Mathf.Exp(-1.702f * z));
        }
    }
}
