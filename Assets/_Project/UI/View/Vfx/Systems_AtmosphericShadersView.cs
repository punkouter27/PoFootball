using System;
using System.Collections.Generic;
using MessagePipe;
using PoFootball.Models;
using PoFootball.Systems;
using UnityEngine;
using VContainer;

namespace PoFootball.Views
{
    /// <summary>
    /// Runtime controller for the bounded Real-Time Shaders & VFX polish suite (#11-#16):
    /// - #11 Broadcast Glass & Rain-Lens Refraction overlay (PoFootball/GlassLens)
    /// - #12 & #16 Wet-turf puddle advection, morning dew & frost globals
    /// - #13 4-corner Volumetric Stadium Floodlight Shafts (PoFootball/VolumetricLightShaft)
    /// - #14 Bounded 48-particle Wind-Advected Tunnel & Touchdown Pyro Smoke (PoFootball/PyroSmoke)
    /// - #15 Aerodynamic Refractive Ball-Wake Ribbon (PoFootball/BallWake)
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class Systems_AtmosphericShadersView : MonoBehaviour, Systems_IInjectableView
    {
        private const int MAX_SMOKE_PUFFS = 48;
        private const int WAKE_SEGMENTS = 12;

        private static readonly int SurfaceFxId = Shader.PropertyToID("_PoFootballSurfaceFx");
        private static readonly int WindDirId = Shader.PropertyToID("_PoFootballWindDir");
        private static readonly int RainIntensityId = Shader.PropertyToID("_RainIntensity");
        private static readonly int ShaftDensityId = Shader.PropertyToID("_Density");

        private Systems_PresentationBudget _budget;
        private Systems_WeatherModel _weather;
        private Systems_WindFieldModel _windField;
        private Systems_BallModel _ball;
        private Systems_GameModel _game;
        private Systems_StadiumThemeModel _theme;
        private ISubscriber<Systems_ScoreMessage> _scoreSubscriber;
        private IDisposable _scoreSubscription;

        private Material _glassMat;
        private Material _shaftMat;
        private Material _smokeMat;
        private Material _wakeMat;

        private MeshRenderer _glassRenderer;
        private MeshRenderer _shaftRenderer;
        private Mesh _shaftMesh;

        private Mesh _smokeMesh;
        private MeshRenderer _smokeRenderer;
        private readonly Vector2[] _smokePos = new Vector2[MAX_SMOKE_PUFFS];
        private readonly Vector2[] _smokeVel = new Vector2[MAX_SMOKE_PUFFS];
        private readonly float[] _smokeAge = new float[MAX_SMOKE_PUFFS];
        private readonly float[] _smokeLife = new float[MAX_SMOKE_PUFFS];
        private readonly float[] _smokeSize = new float[MAX_SMOKE_PUFFS];
        private readonly Color[] _smokeColor = new Color[MAX_SMOKE_PUFFS];
        private int _smokeCursor;

        private Mesh _wakeMesh;
        private MeshRenderer _wakeRenderer;
        private readonly Vector2[] _wakeTrail = new Vector2[WAKE_SEGMENTS];
        private int _wakeCount;

        private readonly List<Vector3> _verts = new List<Vector3>(256);
        private readonly List<Vector2> _uvs = new List<Vector2>(256);
        private readonly List<Color> _cols = new List<Color>(256);
        private readonly List<int> _tris = new List<int>(384);

        private float _scorePulse;
        private uint _rng = 0x51A7BEEFu;

        [Inject]
        public void Construct(
            Systems_PresentationBudget budget,
            Systems_WeatherModel weather,
            Systems_WindFieldModel windField,
            Systems_BallModel ball,
            Systems_GameModel game,
            Systems_StadiumThemeModel theme,
            ISubscriber<Systems_ScoreMessage> scoreSubscriber)
        {
            _budget = budget;
            _weather = weather;
            _windField = windField;
            _ball = ball;
            _game = game;
            _theme = theme;
            _scoreSubscriber = scoreSubscriber;
        }

        private void Start()
        {
            if (_budget == null || !_budget.EffectsEnabled)
            {
                enabled = false;
                return;
            }

            BuildGlassOverlay();
            BuildVolumetricShafts();
            BuildPyroSmoke();
            BuildBallWake();
            EmitTunnelSmokeBurst();

            _scoreSubscription = _scoreSubscriber?.Subscribe(OnScore);
        }

        private void LateUpdate()
        {
            using var presentationCost = Systems_PresentationProfiler.Measure();

            if (!Systems_BroadcastSettings.FxSuite)
            {
                SetAllEnabled(false);
                Shader.SetGlobalVector(SurfaceFxId, Vector4.zero);
                return;
            }

            float dt = Mathf.Min(Time.deltaTime, 0.033f);
            if (_scorePulse > 0f)
            {
                _scorePulse = Mathf.Max(0f, _scorePulse - (dt * 0.8f));
            }

            UpdateSurfaceAndGlassGlobals();
            StepPyroSmoke(dt);
            StepBallWake();
        }

        private void OnDestroy()
        {
            _scoreSubscription?.Dispose();
            _scoreSubscription = null;

            Shader.SetGlobalVector(SurfaceFxId, Vector4.zero);
            DestroyIfValid(_glassMat);
            DestroyIfValid(_shaftMat);
            DestroyIfValid(_smokeMat);
            DestroyIfValid(_wakeMat);
            DestroyIfValid(_shaftMesh);
            DestroyIfValid(_smokeMesh);
            DestroyIfValid(_wakeMesh);
        }

        private void OnScore(Systems_ScoreMessage message)
        {
            _scorePulse = 1f;
            bool homeScored = _game != null && _game.Possession == Systems_TeamId.Home;
            Color teamColor = _theme != null
                ? (homeScored ? _theme.HomeAccent : _theme.AwayAccent)
                : Systems_UiTheme.Accent;
            Color tint = Color.Lerp(teamColor, Color.white, 0.45f);

            float goalY = (_ball != null && _ball.Position.y >= 0f)
                ? Systems_FieldModel.ATTACKING_GOAL_LINE_Y
                : -Systems_FieldModel.ATTACKING_GOAL_LINE_Y;

            for (int puff = 0; puff < 18; puff++)
            {
                float x = (puff % 2 == 0 ? -1f : 1f) * (Systems_FieldModel.HALF_WIDTH - 1.5f);
                SpawnSmokePuff(
                    new Vector2(x, goalY + NextSigned() * 3f),
                    new Vector2((x > 0f ? -1f : 1f) * (2.5f + NextUnit() * 3f), NextSigned() * 2f),
                    2.6f + (NextUnit() * 1.6f),
                    3.2f + (NextUnit() * 2.0f),
                    tint);
            }
        }

        private void EmitTunnelSmokeBurst()
        {
            Color mist = new Color(0.85f, 0.90f, 0.96f, 0.65f);
            for (int puff = 0; puff < 12; puff++)
            {
                SpawnSmokePuff(
                    new Vector2(-Systems_FieldModel.HALF_WIDTH - 1f, NextSigned() * 6f),
                    new Vector2(3f + NextUnit() * 3f, NextSigned() * 1.2f),
                    3.4f,
                    4.2f,
                    mist);
            }
        }

        private void UpdateSurfaceAndGlassGlobals()
        {
            bool weatherReady = _weather != null && _weather.IsReady;
            float wetness = weatherReady && _weather.Condition == Systems_WeatherCondition.Rain
                ? Mathf.Clamp01(0.35f + (_weather.Intensity * 0.65f))
                : 0f;
            float frost = weatherReady && (_weather.Condition == Systems_WeatherCondition.Snow || _weather.TemperatureCelsius <= 2f)
                ? Mathf.Clamp01(0.45f + (_weather.Intensity * 0.55f))
                : 0f;
            float dew = (weatherReady && wetness <= 0f && frost <= 0f && _game != null && _game.Quarter == 1)
                ? 0.55f
                : 0f;

            Vector2 wind = _windField != null ? _windField.AmbientWind : new Vector2(1.5f, 0.4f);
            float windMag = wind.magnitude;
            Vector2 windDir = windMag > 0.01f ? wind / windMag : Vector2.right;

            Shader.SetGlobalVector(SurfaceFxId, new Vector4(wetness, frost, dew, windMag));
            Shader.SetGlobalVector(WindDirId, new Vector4(windDir.x, windDir.y, 0f, 0f));

            if (_glassMat != null && _glassRenderer != null)
            {
                _glassMat.SetFloat(RainIntensityId, wetness);
                _glassRenderer.enabled = wetness > 0.05f;
            }

            if (_shaftMat != null && _shaftRenderer != null)
            {
                bool nightOrMist = !weatherReady || !_weather.IsDay
                    || _weather.Condition == Systems_WeatherCondition.Fog
                    || _weather.Condition == Systems_WeatherCondition.Rain
                    || _weather.Condition == Systems_WeatherCondition.Snow;
                float density = (nightOrMist ? 0.42f : 0.14f) + (_scorePulse * 0.35f);
                _shaftMat.SetFloat(ShaftDensityId, Mathf.Clamp01(density));
                _shaftRenderer.enabled = true;
            }
        }

        private void StepPyroSmoke(float dt)
        {
            if (_smokeMesh == null || _smokeRenderer == null)
            {
                return;
            }

            _verts.Clear();
            _uvs.Clear();
            _cols.Clear();
            _tris.Clear();

            for (int index = 0; index < MAX_SMOKE_PUFFS; index++)
            {
                if (_smokeLife[index] <= 0f)
                {
                    continue;
                }

                _smokeAge[index] += dt;
                if (_smokeAge[index] >= _smokeLife[index])
                {
                    _smokeLife[index] = 0f;
                    continue;
                }

                Vector2 wind = _windField != null ? _windField.SampleWorld(_smokePos[index]) : Vector2.right;
                _smokeVel[index] = Vector2.Lerp(_smokeVel[index], wind * 0.55f, dt * 1.4f);
                _smokePos[index] += _smokeVel[index] * dt;

                float t = _smokeAge[index] / _smokeLife[index];
                float half = _smokeSize[index] * Mathf.Lerp(0.55f, 1.85f, t);
                Color c = _smokeColor[index];
                c.a = Mathf.Sin(t * Mathf.PI) * 0.48f;

                int v = _verts.Count;
                Vector3 center = new Vector3(_smokePos[index].x, _smokePos[index].y, -0.14f);
                _verts.Add(center + new Vector3(-half, -half, 0f));
                _verts.Add(center + new Vector3(half, -half, 0f));
                _verts.Add(center + new Vector3(half, half, 0f));
                _verts.Add(center + new Vector3(-half, half, 0f));
                _uvs.Add(new Vector2(0f, 0f));
                _uvs.Add(new Vector2(1f, 0f));
                _uvs.Add(new Vector2(1f, 1f));
                _uvs.Add(new Vector2(0f, 1f));
                _cols.Add(c);
                _cols.Add(c);
                _cols.Add(c);
                _cols.Add(c);
                _tris.Add(v);
                _tris.Add(v + 2);
                _tris.Add(v + 1);
                _tris.Add(v);
                _tris.Add(v + 3);
                _tris.Add(v + 2);
            }

            _smokeRenderer.enabled = _verts.Count > 0;
            if (_verts.Count > 0)
            {
                _smokeMesh.Clear();
                _smokeMesh.SetVertices(_verts);
                _smokeMesh.SetUVs(0, _uvs);
                _smokeMesh.SetColors(_cols);
                _smokeMesh.SetTriangles(_tris, 0);
            }
        }

        private void StepBallWake()
        {
            if (_wakeMesh == null || _wakeRenderer == null || _ball == null)
            {
                return;
            }

            if (!_ball.IsAirborne || _ball.Velocity.sqrMagnitude < 40f)
            {
                _wakeCount = 0;
                _wakeRenderer.enabled = false;
                return;
            }

            Vector2 head = _ball.Position + new Vector2(0f, _ball.Height * 0.35f);
            if (_wakeCount < WAKE_SEGMENTS)
            {
                _wakeTrail[_wakeCount++] = head;
            }
            else
            {
                for (int i = 0; i < WAKE_SEGMENTS - 1; i++)
                {
                    _wakeTrail[i] = _wakeTrail[i + 1];
                }

                _wakeTrail[WAKE_SEGMENTS - 1] = head;
            }

            if (_wakeCount < 2)
            {
                _wakeRenderer.enabled = false;
                return;
            }

            _verts.Clear();
            _uvs.Clear();
            _cols.Clear();
            _tris.Clear();

            float speedAlpha = Mathf.Clamp01(_ball.Velocity.magnitude / 28f);
            Color wakeCol = new Color(1f, 0.97f, 0.90f, speedAlpha);

            for (int i = 0; i < _wakeCount; i++)
            {
                float t = i / (float)(_wakeCount - 1);
                Vector2 p = _wakeTrail[i];
                Vector2 dir = i < _wakeCount - 1 ? _wakeTrail[i + 1] - p : p - _wakeTrail[i - 1];
                Vector2 perp = dir.sqrMagnitude > 1e-5f
                    ? new Vector2(-dir.y, dir.x).normalized
                    : Vector2.right;
                float halfW = Mathf.Lerp(0.06f, 0.52f, t);

                _verts.Add(new Vector3(p.x - (perp.x * halfW), p.y - (perp.y * halfW), -0.16f));
                _verts.Add(new Vector3(p.x + (perp.x * halfW), p.y + (perp.y * halfW), -0.16f));
                _uvs.Add(new Vector2(t, 0f));
                _uvs.Add(new Vector2(t, 1f));
                _cols.Add(wakeCol);
                _cols.Add(wakeCol);

                if (i < _wakeCount - 1)
                {
                    int v = i * 2;
                    _tris.Add(v);
                    _tris.Add(v + 2);
                    _tris.Add(v + 1);
                    _tris.Add(v + 1);
                    _tris.Add(v + 2);
                    _tris.Add(v + 3);
                }
            }

            _wakeRenderer.enabled = true;
            _wakeMesh.Clear();
            _wakeMesh.SetVertices(_verts);
            _wakeMesh.SetUVs(0, _uvs);
            _wakeMesh.SetColors(_cols);
            _wakeMesh.SetTriangles(_tris, 0);
        }

        private void SpawnSmokePuff(Vector2 pos, Vector2 vel, float size, float life, Color color)
        {
            int idx = _smokeCursor;
            _smokeCursor = (_smokeCursor + 1) % MAX_SMOKE_PUFFS;
            _smokePos[idx] = pos;
            _smokeVel[idx] = vel;
            _smokeSize[idx] = size;
            _smokeLife[idx] = life;
            _smokeAge[idx] = 0f;
            _smokeColor[idx] = color;
        }

        private void BuildGlassOverlay()
        {
            Shader shader = Shader.Find("PoFootball/GlassLens");
            if (shader == null)
            {
                return;
            }

            _glassMat = new Material(shader);
            GameObject host = new GameObject("BroadcastGlassLens");
            host.transform.SetParent(transform, false);
            Mesh mesh = new Mesh { name = "PoFootball_GlassQuad" };
            float w = Systems_FieldModel.HALF_WIDTH * 1.4f;
            float h = Systems_FieldModel.TOTAL_LENGTH * 0.65f;
            mesh.SetVertices(new[]
            {
                new Vector3(-w, -h, -0.25f),
                new Vector3(w, -h, -0.25f),
                new Vector3(w, h, -0.25f),
                new Vector3(-w, h, -0.25f)
            });
            mesh.SetUVs(0, new[]
            {
                new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(0f, 1f)
            });
            mesh.SetTriangles(new[] { 0, 2, 1, 0, 3, 2 }, 0);
            host.AddComponent<MeshFilter>().sharedMesh = mesh;
            _glassRenderer = host.AddComponent<MeshRenderer>();
            _glassRenderer.sharedMaterial = _glassMat;
            _glassRenderer.sortingOrder = 10;
            _glassRenderer.enabled = false;
        }

        private void BuildVolumetricShafts()
        {
            Shader shader = Shader.Find("PoFootball/VolumetricLightShaft");
            if (shader == null)
            {
                return;
            }

            _shaftMat = new Material(shader);
            GameObject host = new GameObject("VolumetricFloodlightShafts");
            host.transform.SetParent(transform, false);

            _shaftMesh = new Mesh { name = "PoFootball_LightShaftsMesh" };
            _verts.Clear();
            _uvs.Clear();
            _cols.Clear();
            _tris.Clear();

            float xOut = Systems_FieldModel.HALF_WIDTH + 12f;
            float yOut = Systems_FieldModel.ATTACKING_GOAL_LINE_Y * 0.68f;
            Vector2[] corners =
            {
                new Vector2(-xOut, yOut),
                new Vector2(xOut, yOut),
                new Vector2(-xOut, -yOut),
                new Vector2(xOut, -yOut)
            };

            Color warmWhite = new Color(1f, 0.96f, 0.88f, 1f);
            for (int c = 0; c < corners.Length; c++)
            {
                Vector2 origin = corners[c];
                Vector2 target = new Vector2(-Mathf.Sign(origin.x) * 4f, origin.y * 0.4f);
                Vector2 dir = (target - origin).normalized;
                Vector2 perp = new Vector2(-dir.y, dir.x);
                float len = 34f;
                Vector2 tip = origin + (dir * len);

                int v = _verts.Count;
                _verts.Add(new Vector3(origin.x - (perp.x * 3f), origin.y - (perp.y * 3f), -0.18f));
                _verts.Add(new Vector3(origin.x + (perp.x * 3f), origin.y + (perp.y * 3f), -0.18f));
                _verts.Add(new Vector3(tip.x + (perp.x * 16f), tip.y + (perp.y * 16f), -0.18f));
                _verts.Add(new Vector3(tip.x - (perp.x * 16f), tip.y - (perp.y * 16f), -0.18f));
                _uvs.Add(new Vector2(0f, 0f));
                _uvs.Add(new Vector2(1f, 0f));
                _uvs.Add(new Vector2(1f, 1f));
                _uvs.Add(new Vector2(0f, 1f));
                _cols.Add(warmWhite);
                _cols.Add(warmWhite);
                _cols.Add(warmWhite);
                _cols.Add(warmWhite);
                _tris.Add(v);
                _tris.Add(v + 2);
                _tris.Add(v + 1);
                _tris.Add(v);
                _tris.Add(v + 3);
                _tris.Add(v + 2);
            }

            _shaftMesh.SetVertices(_verts);
            _shaftMesh.SetUVs(0, _uvs);
            _shaftMesh.SetColors(_cols);
            _shaftMesh.SetTriangles(_tris, 0);

            host.AddComponent<MeshFilter>().sharedMesh = _shaftMesh;
            _shaftRenderer = host.AddComponent<MeshRenderer>();
            _shaftRenderer.sharedMaterial = _shaftMat;
            _shaftRenderer.sortingOrder = 7;
        }

        private void BuildPyroSmoke()
        {
            Shader shader = Shader.Find("PoFootball/PyroSmoke");
            _smokeMat = new Material(shader != null ? shader : Shader.Find("Sprites/Default"));
            GameObject host = new GameObject("PyroSmokePlumes");
            host.transform.SetParent(transform, false);

            _smokeMesh = new Mesh { name = "PoFootball_PyroSmokeMesh" };
            _smokeMesh.MarkDynamic();
            host.AddComponent<MeshFilter>().sharedMesh = _smokeMesh;
            _smokeRenderer = host.AddComponent<MeshRenderer>();
            _smokeRenderer.sharedMaterial = _smokeMat;
            _smokeRenderer.sortingOrder = 6;
        }

        private void BuildBallWake()
        {
            Shader shader = Shader.Find("PoFootball/BallWake");
            _wakeMat = new Material(shader != null ? shader : Shader.Find("Sprites/Default"));
            GameObject host = new GameObject("AerodynamicBallWake");
            host.transform.SetParent(transform, false);

            _wakeMesh = new Mesh { name = "PoFootball_BallWakeMesh" };
            _wakeMesh.MarkDynamic();
            host.AddComponent<MeshFilter>().sharedMesh = _wakeMesh;
            _wakeRenderer = host.AddComponent<MeshRenderer>();
            _wakeRenderer.sharedMaterial = _wakeMat;
            _wakeRenderer.sortingOrder = 6;
            _wakeRenderer.enabled = false;
        }

        private void SetAllEnabled(bool on)
        {
            if (_glassRenderer != null)
            {
                _glassRenderer.enabled = on;
            }

            if (_shaftRenderer != null)
            {
                _shaftRenderer.enabled = on;
            }

            if (_smokeRenderer != null)
            {
                _smokeRenderer.enabled = on;
            }

            if (_wakeRenderer != null)
            {
                _wakeRenderer.enabled = on;
            }
        }

        private static void DestroyIfValid(UnityEngine.Object obj)
        {
            if (obj != null)
            {
                Destroy(obj);
            }
        }

        private float NextUnit()
        {
            _rng ^= _rng << 13;
            _rng ^= _rng >> 17;
            _rng ^= _rng << 5;
            return (_rng & 0x00FFFFFFu) / 16777215f;
        }

        private float NextSigned() => (NextUnit() * 2f) - 1f;
    }
}
