using System;
using MessagePipe;
using PoFootball.Models;
using PoFootball.Systems;
using UnityEngine;
using VContainer;

namespace PoFootball.Views
{
    /// <summary>
    /// Stadium "MegaLights" & Turf Bounce GI controller (#1).
    /// Drives up to 16 dynamic micro-emitters (touchdown pylon strobes, sideline LED
    /// ribbon sweep, jumbotron glow banks, weather lightning) into global shader
    /// arrays evaluated by PoFootball/Turf and PoFootball/Player while preserving
    /// SRP Batcher compatibility and bloom headroom.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class Systems_StadiumMegaLightsView : MonoBehaviour, Systems_IInjectableView
    {
        private const int MAX_EMITTERS = 16;
        private const float TD_STROBE_SECONDS = 3.2f;

        private static readonly int MegaLightsId = Shader.PropertyToID("_PoFootballMegaLights");
        private static readonly int MegaLightColorsId = Shader.PropertyToID("_PoFootballMegaLightColors");
        private static readonly int MegaLightCountId = Shader.PropertyToID("_PoFootballMegaLightCount");
        private static readonly int BounceParamsId = Shader.PropertyToID("_PoFootballBounceParams");

        private readonly Vector4[] _positions = new Vector4[MAX_EMITTERS];
        private readonly Vector4[] _colors = new Vector4[MAX_EMITTERS];

        private Systems_PresentationBudget _budget;
        private Systems_WeatherModel _weather;
        private Systems_StadiumThemeModel _theme;
        private Systems_GameModel _game;
        private ISubscriber<Systems_ScoreMessage> _scoreSubscriber;
        private IDisposable _scoreSubscription;

        private float _strobeRemaining;
        private Color _strobeColor = Color.white;
        private float _lightningTimer = 14f;
        private float _lightningFlash;

        [Inject]
        public void Construct(
            Systems_PresentationBudget budget,
            Systems_WeatherModel weather,
            Systems_StadiumThemeModel theme,
            Systems_GameModel game,
            ISubscriber<Systems_ScoreMessage> scoreSubscriber)
        {
            _budget = budget;
            _weather = weather;
            _theme = theme;
            _game = game;
            _scoreSubscriber = scoreSubscriber;
        }

        private void Start()
        {
            if (_budget == null || !_budget.EffectsEnabled)
            {
                enabled = false;
                return;
            }

            _scoreSubscription = _scoreSubscriber?.Subscribe(OnScore);
            UploadEmitters(0f);
        }

        private void Update()
        {
            using var presentationCost = Systems_PresentationProfiler.Measure();

            if (!Systems_BroadcastSettings.FxSuite)
            {
                Shader.SetGlobalFloat(MegaLightCountId, 0f);
                return;
            }

            float dt = Time.unscaledDeltaTime;
            if (_strobeRemaining > 0f)
            {
                _strobeRemaining = Mathf.Max(0f, _strobeRemaining - dt);
            }

            TickLightning(dt);
            UploadEmitters(Time.unscaledTime);
        }

        private void OnDestroy()
        {
            _scoreSubscription?.Dispose();
            _scoreSubscription = null;
            Shader.SetGlobalFloat(MegaLightCountId, 0f);
            Shader.SetGlobalVector(BounceParamsId, Vector4.zero);
        }

        private void OnScore(Systems_ScoreMessage message)
        {
            _strobeRemaining = TD_STROBE_SECONDS;
            bool homeScored = _game != null && _game.Possession == Systems_TeamId.Home;
            _strobeColor = _theme != null
                ? (homeScored ? _theme.HomeAccent : _theme.AwayAccent)
                : Systems_UiTheme.Accent;
        }

        private void TickLightning(float dt)
        {
            bool stormy = _weather != null
                && _weather.IsReady
                && _weather.Condition == Systems_WeatherCondition.Rain
                && _weather.Intensity > 0.45f;

            if (!stormy)
            {
                _lightningFlash = 0f;
                return;
            }

            if (_lightningFlash > 0f)
            {
                _lightningFlash = Mathf.Max(0f, _lightningFlash - (dt * 4.5f));
            }

            _lightningTimer -= dt;
            if (_lightningTimer <= 0f)
            {
                _lightningTimer = 9f + (Mathf.Sin(Time.unscaledTime * 3.1f) * 4f);
                _lightningFlash = 1f;
            }
        }

        private void UploadEmitters(float clock)
        {
            float halfW = Systems_FieldModel.HALF_WIDTH;
            float goalY = Systems_FieldModel.ATTACKING_GOAL_LINE_Y;
            float endY = Systems_FieldModel.TOTAL_LENGTH * 0.5f;

            Color home = _theme != null ? _theme.HomeAccent : new Color(0.16f, 0.45f, 0.85f, 1f);
            Color away = _theme != null ? _theme.AwayAccent : new Color(0.82f, 0.25f, 0.20f, 1f);
            bool isNight = _weather != null && _weather.IsReady && !_weather.IsDay;
            float nightScale = isNight ? 1.25f : 0.85f;

            // Slots 0..3: End-zone touchdown pylon strobes.
            float strobePulse = _strobeRemaining > 0f
                ? (0.5f + (0.5f * Mathf.Sin(clock * 22f))) * Mathf.Clamp01(_strobeRemaining)
                : 0f;
            float pylonIntensity = (0.04f + (0.28f * strobePulse)) * nightScale;
            Color pylonColor = _strobeRemaining > 0f ? _strobeColor : new Color(1f, 0.55f, 0.15f, 1f);

            SetEmitter(0, -halfW, goalY, 14f, pylonIntensity, pylonColor);
            SetEmitter(1, halfW, goalY, 14f, pylonIntensity, pylonColor);
            SetEmitter(2, -halfW, -goalY, 14f, pylonIntensity, pylonColor);
            SetEmitter(3, halfW, -goalY, 14f, pylonIntensity, pylonColor);

            // Slots 4..11: Sideline animated LED ribbon-board emitters.
            for (int ribbonIndex = 0; ribbonIndex < 8; ribbonIndex++)
            {
                float sideSign = (ribbonIndex % 2 == 0) ? -1f : 1f;
                int band = ribbonIndex / 2;
                float yPos = Mathf.Lerp(-goalY * 0.75f, goalY * 0.75f, band / 3f);
                float wave = 0.65f + (0.35f * Mathf.Sin((clock * 1.8f) + (ribbonIndex * 0.9f)));
                Color tint = Color.Lerp(home, away, 0.5f + (0.5f * Mathf.Sin((clock * 0.4f) + band)));
                SetEmitter(4 + ribbonIndex, sideSign * (halfW + 3.5f), yPos, 18f, 0.08f * wave * nightScale, tint);
            }

            // Slots 12..13: North & South Jumbotron glow banks.
            SetEmitter(12, 0f, endY + 4f, 26f, 0.12f * nightScale, away);
            SetEmitter(13, 0f, -endY - 4f, 26f, 0.12f * nightScale, home);

            // Slots 14..15: Storm lightning & high-leverage midfield sweep.
            float leverage = _game != null ? Systems_Leverage.Of(_game) : 0f;
            SetEmitter(14, halfW * 0.4f, 0f, 50f, _lightningFlash * 0.25f, new Color(0.85f, 0.93f, 1f, 1f));
            SetEmitter(15, 0f, 0f, 34f, leverage * 0.09f * nightScale, new Color(1f, 0.92f, 0.72f, 1f));

            Shader.SetGlobalVectorArray(MegaLightsId, _positions);
            Shader.SetGlobalVectorArray(MegaLightColorsId, _colors);
            Shader.SetGlobalFloat(MegaLightCountId, MAX_EMITTERS);
            Shader.SetGlobalVector(BounceParamsId, new Vector4(0.15f * nightScale, isNight ? 0.2f : 0.8f, 0f, 1f));
        }

        private void SetEmitter(int slot, float x, float y, float radiusMetres, float intensity, Color color)
        {
            float invRadiusSq = 1f / Mathf.Max(1f, radiusMetres * radiusMetres);
            _positions[slot] = new Vector4(x, y, invRadiusSq, intensity);
            _colors[slot] = new Vector4(color.r, color.g, color.b, 1f);
        }
    }
}
