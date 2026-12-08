using System;
using MessagePipe;
using PoFootball.Models;
using PoFootball.Systems;
using UnityEngine;
using UnityEngine.VFX;
using VContainer;

namespace PoFootball.Views
{
    /// <summary>
    /// Broadcast spectacle VFX pack (#2): touchdown confetti/fireworks cannons,
    /// cold-weather player breath plumes, wind-steered stadium debris, and deep-pass
    /// ball flight trails. Uses VFX Graph where compute is supported and an automatic
    /// zero-asset Shuriken particle fallback on WebGL.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class Systems_SpectacleVfxView : MonoBehaviour, Systems_IInjectableView
    {
        private const string OPTIONAL_CONFETTI_VFX = "VFX_TouchdownConfetti";
        private const float DEEP_PASS_MIN_METRES = 20f;
        private const float COLD_BREATH_THRESHOLD_C = 8f;

        private Systems_PresentationBudget _budget;
        private Systems_WeatherModel _weather;
        private Systems_WindFieldModel _windField;
        private Systems_PlayerRegistry _registry;
        private Systems_BallModel _ball;
        private Systems_StadiumThemeModel _theme;
        private Systems_GameModel _game;

        private ISubscriber<Systems_ScoreMessage> _scoreSubscriber;
        private ISubscriber<Systems_PassThrownMessage> _passThrownSubscriber;
        private IDisposable _subscriptions;

        private VisualEffect _confettiGraph;
        private ParticleSystem _confettiParticles;
        private ParticleSystem _breathParticles;
        private ParticleSystem _deepBallParticles;
        private ParticleSystem _windDebrisParticles;

        private ParticleSystem.EmitParams _emitParams;
        private float _breathTimer;
        private float _debrisTimer;
        private float _deepTrailRemaining;
        private uint _rng = 0x9E3779B9u;

        [Inject]
        public void Construct(
            Systems_PresentationBudget budget,
            Systems_WeatherModel weather,
            Systems_WindFieldModel windField,
            Systems_PlayerRegistry registry,
            Systems_BallModel ball,
            Systems_StadiumThemeModel theme,
            Systems_GameModel game,
            ISubscriber<Systems_ScoreMessage> scoreSubscriber,
            ISubscriber<Systems_PassThrownMessage> passThrownSubscriber)
        {
            _budget = budget;
            _weather = weather;
            _windField = windField;
            _registry = registry;
            _ball = ball;
            _theme = theme;
            _game = game;
            _scoreSubscriber = scoreSubscriber;
            _passThrownSubscriber = passThrownSubscriber;
        }

        private void Start()
        {
            if (_budget == null || !_budget.EffectsEnabled)
            {
                enabled = false;
                return;
            }

            if (!Systems_ParticleMaterial.TryLoad(
                    nameof(Systems_SpectacleVfxView), "Spectacle VFX disabled.", out Material particleMat))
            {
                enabled = false;
                return;
            }

            TryAttachOptionalVfxGraph();
            _confettiParticles = CreateSystem("TouchdownConfetti", particleMat, 140, 2.4f, 6);
            _breathParticles = CreateSystem("ColdBreath", particleMat, 64, 0.7f, 4);
            _deepBallParticles = CreateSystem("DeepBombVortex", particleMat, 72, 0.45f, 5);
            _windDebrisParticles = CreateSystem("WindDebris", particleMat, 64, 2.2f, 5);

            DisposableBagBuilder bag = DisposableBag.CreateBuilder();
            _scoreSubscriber?.Subscribe(OnScore).AddTo(bag);
            _passThrownSubscriber?.Subscribe(OnPassThrown).AddTo(bag);
            _subscriptions = bag.Build();
        }

        private void Update()
        {
            using var presentationCost = Systems_PresentationProfiler.Measure();

            if (!Systems_BroadcastSettings.FxSuite)
            {
                return;
            }

            float dt = Time.deltaTime;
            TickDeepBallTrail(dt);
            TickColdBreath(dt);
            TickWindDebris(dt);
        }

        private void OnDestroy()
        {
            _subscriptions?.Dispose();
            _subscriptions = null;
        }

        private void OnScore(Systems_ScoreMessage message)
        {
            if (!Systems_BroadcastSettings.FxSuite)
            {
                return;
            }

            if (_confettiGraph != null)
            {
                _confettiGraph.SendEvent("OnTouchdown");
            }

            if (_confettiParticles == null)
            {
                return;
            }

            bool homeScored = _game != null && _game.Possession == Systems_TeamId.Home;
            Color primary = _theme != null
                ? (homeScored ? _theme.HomeAccent : _theme.AwayAccent)
                : Systems_UiTheme.Accent;
            Color secondary = Color.Lerp(primary, Color.white, 0.55f);

            Vector2 scoreSpot = _ball != null ? _ball.Position : new Vector2(0f, Systems_FieldModel.ATTACKING_GOAL_LINE_Y);
            float goalY = scoreSpot.y >= 0f
                ? Systems_FieldModel.ATTACKING_GOAL_LINE_Y
                : -Systems_FieldModel.ATTACKING_GOAL_LINE_Y;
            float halfW = Systems_FieldModel.HALF_WIDTH;

            for (int burstIndex = 0; burstIndex < 48; burstIndex++)
            {
                float side = (burstIndex % 2 == 0) ? -1f : 1f;
                Vector3 origin = new Vector3(side * (halfW - 0.5f), goalY + NextSigned() * 4f, -0.3f);
                Vector3 vel = new Vector3(-side * (5f + NextUnit() * 10f), NextSigned() * 7f, 0f);
                if (_windField != null)
                {
                    Vector2 gust = _windField.SampleWorld(new Vector2(origin.x, origin.y));
                    vel.x += gust.x * 0.4f;
                    vel.y += gust.y * 0.4f;
                }

                _emitParams.position = origin;
                _emitParams.velocity = vel;
                _emitParams.startSize = 0.45f + (NextUnit() * 0.45f);
                _emitParams.startLifetime = 1.4f + (NextUnit() * 1.1f);
                _emitParams.startColor = (burstIndex % 3 == 0) ? Systems_UiTheme.Accent : ((burstIndex % 2 == 0) ? primary : secondary);
                _confettiParticles.Emit(_emitParams, 1);
            }
        }

        private void OnPassThrown(Systems_PassThrownMessage message)
        {
            if (message.Speed >= DEEP_PASS_MIN_METRES)
            {
                _deepTrailRemaining = 1.6f;
            }
        }

        private void TickDeepBallTrail(float dt)
        {
            if (_deepTrailRemaining <= 0f || _ball == null || _deepBallParticles == null)
            {
                return;
            }

            _deepTrailRemaining = Mathf.Max(0f, _deepTrailRemaining - dt);
            if (!_ball.IsInFlight)
            {
                _deepTrailRemaining = 0f;
                return;
            }

            Vector2 pos = _ball.Position;
            _emitParams.position = new Vector3(pos.x, pos.y + (_ball.Height * 0.35f), -0.25f);
            _emitParams.velocity = new Vector3(NextSigned() * 0.8f, NextSigned() * 0.8f, 0f);
            _emitParams.startSize = 0.45f;
            _emitParams.startLifetime = 0.32f;
            _emitParams.startColor = new Color(1f, 0.85f, 0.35f, 0.65f);
            _deepBallParticles.Emit(_emitParams, 1);
        }

        private void TickColdBreath(float dt)
        {
            if (_breathParticles == null || _registry == null || _weather == null || !_weather.IsReady)
            {
                return;
            }

            bool cold = _weather.TemperatureCelsius <= COLD_BREATH_THRESHOLD_C
                || _weather.Condition == Systems_WeatherCondition.Snow;
            if (!cold)
            {
                return;
            }

            _breathTimer -= dt;
            if (_breathTimer > 0f)
            {
                return;
            }

            _breathTimer = 0.16f;
            int capacity = Systems_PlayerRegistry.CAPACITY;
            int slot = (int)(NextUnit() * capacity) % capacity;
            Systems_IPlayerHandle handle = _registry.Get(slot);
            if (handle == null || handle.Fatigue < 0.18f)
            {
                return;
            }

            Vector2 wind = _windField != null ? _windField.SampleWorld(handle.Position) : Vector2.zero;
            _emitParams.position = new Vector3(handle.Position.x, handle.Position.y + 0.35f, -0.15f);
            _emitParams.velocity = new Vector3(wind.x * 0.2f + NextSigned() * 0.3f, wind.y * 0.2f + 0.5f, 0f);
            _emitParams.startSize = 0.4f + (handle.Fatigue * 0.45f);
            _emitParams.startLifetime = 0.55f;
            _emitParams.startColor = new Color(0.88f, 0.94f, 1f, 0.28f * handle.Fatigue);
            _breathParticles.Emit(_emitParams, 1);
        }

        private void TickWindDebris(float dt)
        {
            if (_windDebrisParticles == null || _windField == null)
            {
                return;
            }

            float windSpeed = _windField.AmbientWind.magnitude;
            if (windSpeed < 2.5f)
            {
                return;
            }

            _debrisTimer -= dt;
            if (_debrisTimer > 0f)
            {
                return;
            }

            _debrisTimer = Mathf.Clamp(0.28f - (windSpeed * 0.012f), 0.06f, 0.25f);
            Vector2 spawnPos = new Vector2(
                NextSigned() * Systems_FieldModel.HALF_WIDTH,
                NextSigned() * Systems_FieldModel.ATTACKING_GOAL_LINE_Y);
            Vector2 flow = _windField.SampleWorld(spawnPos);

            bool snowy = _weather != null && _weather.Condition == Systems_WeatherCondition.Snow;
            _emitParams.position = new Vector3(spawnPos.x, spawnPos.y, -0.2f);
            _emitParams.velocity = new Vector3(flow.x, flow.y, 0f);
            _emitParams.startSize = snowy ? 0.32f : 0.24f;
            _emitParams.startLifetime = 1.6f;
            _emitParams.startColor = snowy
                ? new Color(0.92f, 0.96f, 1f, 0.42f)
                : new Color(0.75f, 0.85f, 0.72f, 0.28f);
            _windDebrisParticles.Emit(_emitParams, 1);
        }

        private void TryAttachOptionalVfxGraph()
        {
            if (!SystemInfo.supportsComputeShaders || Application.platform == RuntimePlatform.WebGLPlayer)
            {
                return;
            }

            VisualEffectAsset asset = Resources.Load<VisualEffectAsset>(OPTIONAL_CONFETTI_VFX);
            if (asset == null)
            {
                return;
            }

            GameObject holder = new GameObject("ConfettiVfxGraph");
            holder.transform.SetParent(transform, false);
            _confettiGraph = holder.AddComponent<VisualEffect>();
            _confettiGraph.visualEffectAsset = asset;
        }

        private ParticleSystem CreateSystem(string objectName, Material material, int maxParticles, float lifetime, int sortingOrder)
        {
            GameObject host = new GameObject(objectName);
            host.transform.SetParent(transform, false);

            ParticleSystem system = host.AddComponent<ParticleSystem>();
            ParticleSystem.MainModule main = system.main;
            main.loop = true;
            main.playOnAwake = false;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.maxParticles = maxParticles;
            main.startLifetime = lifetime;
            main.startSpeed = 0f;
            main.gravityModifier = 0f;

            ParticleSystem.EmissionModule emission = system.emission;
            emission.enabled = false;

            ParticleSystemRenderer renderer = host.GetComponent<ParticleSystemRenderer>();
            renderer.sharedMaterial = material;
            renderer.sortingOrder = sortingOrder;

            system.Play();
            return system;
        }

        private float NextUnit()
        {
            Systems_FastRng rng = new Systems_FastRng(_rng);
            float value = rng.Next01();
            _rng = rng.NextUInt();
            return value;
        }

        private float NextSigned() => (NextUnit() * 2f) - 1f;
    }
}
