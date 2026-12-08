using System;
using System.Collections.Generic;
using MessagePipe;
using PoFootball.Models;
using PoFootball.Systems;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;
using UnityEngine;
using VContainer;

namespace PoFootball.Views
{
    /// <summary>
    /// 2D Verlet cloth & ribbon renderer (#8):
    /// renders 4 fluttering goalpost wind ribbons, 2 sideline stadium banners,
    /// the active ball carrier's trailing hip towel, and physics-thrown yellow
    /// referee penalty flags — all in one batched dynamic mesh.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class Systems_VerletClothView : MonoBehaviour, Systems_IInjectableView
    {
        private const int RIBBON_COUNT = 7; // 4 goalpost ribbons + 2 sideline banners + 1 carrier towel
        private const int NODES_PER_RIBBON = 6;
        private const float SEGMENT_LENGTH = 0.42f;
        private const float LAYER_Z = -0.08f;

        private Systems_PresentationBudget _budget;
        private Systems_WindFieldModel _windField;
        private Systems_BallModel _ball;
        private Systems_PlayerRegistry _registry;
        private Systems_StadiumThemeModel _theme;
        private ISubscriber<Systems_DownResolvedMessage> _resolvedSubscriber;
        private IDisposable _resolvedSubscription;

        private NativeArray<float2> _current;
        private NativeArray<float2> _previous;
        private NativeArray<float2> _pins;
        private NativeArray<float2> _winds;
        private bool _allocated;

        private Mesh _mesh;
        private MeshRenderer _renderer;
        private Material _material;
        private readonly List<Vector3> _verts = new List<Vector3>(256);
        private readonly List<Color> _cols = new List<Color>(256);
        private readonly List<int> _tris = new List<int>(512);

        // Thrown referee penalty flag ballistic + cloth state.
        private bool _flagActive;
        private float _flagTimer;
        private Vector2 _flagPos;
        private Vector2 _flagVel;
        private float _flagHeight;
        private float _flagVelZ;

        [Inject]
        public void Construct(
            Systems_PresentationBudget budget,
            Systems_WindFieldModel windField,
            Systems_BallModel ball,
            Systems_PlayerRegistry registry,
            Systems_StadiumThemeModel theme,
            ISubscriber<Systems_DownResolvedMessage> resolvedSubscriber)
        {
            _budget = budget;
            _windField = windField;
            _ball = ball;
            _registry = registry;
            _theme = theme;
            _resolvedSubscriber = resolvedSubscriber;
        }

        private void Start()
        {
            if (_budget == null || !_budget.EffectsEnabled)
            {
                enabled = false;
                return;
            }

            int totalNodes = RIBBON_COUNT * NODES_PER_RIBBON;
            _current = new NativeArray<float2>(totalNodes, Allocator.Persistent);
            _previous = new NativeArray<float2>(totalNodes, Allocator.Persistent);
            _pins = new NativeArray<float2>(RIBBON_COUNT, Allocator.Persistent);
            _winds = new NativeArray<float2>(RIBBON_COUNT, Allocator.Persistent);
            _allocated = true;

            SeedInitialPins();
            for (int ribbon = 0; ribbon < RIBBON_COUNT; ribbon++)
            {
                float2 pin = _pins[ribbon];
                for (int node = 0; node < NODES_PER_RIBBON; node++)
                {
                    int idx = (ribbon * NODES_PER_RIBBON) + node;
                    float2 pos = pin + new float2(node * SEGMENT_LENGTH, 0f);
                    _current[idx] = pos;
                    _previous[idx] = pos;
                }
            }

            BuildMeshRenderer();
            _resolvedSubscription = _resolvedSubscriber?.Subscribe(OnDownResolved);
        }

        private void LateUpdate()
        {
            using var presentationCost = Systems_PresentationProfiler.Measure();

            if (!_allocated || _mesh == null || _renderer == null)
            {
                return;
            }

            if (!Systems_BroadcastSettings.FxSuite)
            {
                _renderer.enabled = false;
                return;
            }

            float dt = Mathf.Min(Time.deltaTime, 0.033f);
            UpdatePinsAndWinds();

            Systems_VerletClothJob job = new Systems_VerletClothJob
            {
                CurrentPositions = _current,
                PreviousPositions = _previous,
                PinPositions = _pins,
                RibbonWinds = _winds,
                RibbonCount = RIBBON_COUNT,
                NodesPerRibbon = NODES_PER_RIBBON,
                SegmentLength = SEGMENT_LENGTH,
                DeltaTime = dt,
                Damping = 0.90f
            };
            job.Run();

            TickPenaltyFlag(dt);
            RebuildMesh();
        }

        private void OnDestroy()
        {
            _resolvedSubscription?.Dispose();
            _resolvedSubscription = null;

            if (_allocated)
            {
                _current.Dispose();
                _previous.Dispose();
                _pins.Dispose();
                _winds.Dispose();
                _allocated = false;
            }

            if (_mesh != null)
            {
                Destroy(_mesh);
            }

            if (_material != null)
            {
                Destroy(_material);
            }
        }

        private void OnDownResolved(Systems_DownResolvedMessage message)
        {
            if (message.Foul == Systems_FoulType.None)
            {
                return;
            }

            Vector2 spot = _ball != null ? _ball.Position : Vector2.zero;
            float side = spot.x >= 0f ? 1f : -1f;
            _flagPos = new Vector2(side * (Systems_FieldModel.HALF_WIDTH - 1.5f), spot.y - 3f);
            _flagVel = (spot - _flagPos).normalized * 11f;
            _flagHeight = 1.4f;
            _flagVelZ = 5.5f;
            _flagTimer = 4.2f;
            _flagActive = true;
        }

        private void SeedInitialPins()
        {
            float endLineY = Systems_FieldModel.TOTAL_LENGTH * 0.5f;
            float postHalf = 2.82f; // Regulation NFL upright half-width (9 ft 3 in)
            float sideX = Systems_FieldModel.HALF_WIDTH + 3.2f;

            _pins[0] = new float2(-postHalf, endLineY);
            _pins[1] = new float2(postHalf, endLineY);
            _pins[2] = new float2(-postHalf, -endLineY);
            _pins[3] = new float2(postHalf, -endLineY);
            _pins[4] = new float2(-sideX, 0f);
            _pins[5] = new float2(sideX, 0f);
            _pins[6] = float2.zero;
        }

        private void UpdatePinsAndWinds()
        {
            SeedInitialPins();

            if (_ball != null && _ball.IsHeld && _registry != null)
            {
                Systems_IPlayerHandle carrier = _registry.FindById(_ball.CarrierId);
                if (carrier != null)
                {
                    _pins[6] = new float2(carrier.Position.x, carrier.Position.y);
                    Vector2 trailWind = (-carrier.Velocity * 1.6f) + SampleWind(carrier.Position);
                    _winds[6] = new float2(trailWind.x, trailWind.y);
                }
            }

            for (int ribbon = 0; ribbon < 6; ribbon++)
            {
                Vector2 sample = SampleWind(new Vector2(_pins[ribbon].x, _pins[ribbon].y));
                if (sample.sqrMagnitude < 1.5f)
                {
                    sample = new Vector2(2.2f, 0.8f);
                }

                _winds[ribbon] = new float2(sample.x * 3.8f, sample.y * 3.8f);
            }
        }

        private Vector2 SampleWind(Vector2 pos)
        {
            return _windField != null ? _windField.SampleWorld(pos) : new Vector2(2.0f, 0.6f);
        }

        private void TickPenaltyFlag(float dt)
        {
            if (!_flagActive)
            {
                return;
            }

            _flagTimer -= dt;
            if (_flagTimer <= 0f)
            {
                _flagActive = false;
                return;
            }

            if (_flagHeight > 0f || _flagVelZ > 0f)
            {
                _flagPos += _flagVel * dt;
                _flagVelZ -= 14f * dt;
                _flagHeight = Mathf.Max(0f, _flagHeight + (_flagVelZ * dt));
                if (_flagHeight <= 0f)
                {
                    _flagVel *= 0.35f;
                    _flagVelZ = 0f;
                }
            }
            else
            {
                _flagPos += _flagVel * dt;
                _flagVel *= Mathf.Exp(-6f * dt);
            }
        }

        private void RebuildMesh()
        {
            _verts.Clear();
            _cols.Clear();
            _tris.Clear();

            Color ribbonOrange = new Color(1f, 0.45f, 0.10f, 0.92f);
            Color homeBanner = _theme != null ? _theme.HomeAccent : new Color(0.16f, 0.45f, 0.85f, 0.85f);
            Color awayBanner = _theme != null ? _theme.AwayAccent : new Color(0.82f, 0.25f, 0.20f, 0.85f);
            Color towelWhite = new Color(0.95f, 0.96f, 0.98f, 0.78f);

            bool drawTowel = _ball != null && _ball.IsHeld && _ball.CarrierId >= 0;

            for (int ribbon = 0; ribbon < RIBBON_COUNT; ribbon++)
            {
                if (ribbon == 6 && !drawTowel)
                {
                    continue;
                }

                Color color = ribbon < 4
                    ? ribbonOrange
                    : (ribbon == 4 ? homeBanner : (ribbon == 5 ? awayBanner : towelWhite));
                float width = ribbon == 6 ? 0.14f : (ribbon < 4 ? 0.16f : 0.26f);
                AppendRibbon(ribbon, width, color);
            }

            if (_flagActive)
            {
                AppendPenaltyFlagQuad();
            }

            _renderer.enabled = _verts.Count > 0;
            if (_verts.Count > 0)
            {
                _mesh.Clear();
                _mesh.SetVertices(_verts);
                _mesh.SetColors(_cols);
                _mesh.SetTriangles(_tris, 0);
            }
        }

        private void AppendRibbon(int ribbon, float halfWidth, Color color)
        {
            int baseNode = ribbon * NODES_PER_RIBBON;
            int baseVert = _verts.Count;

            for (int node = 0; node < NODES_PER_RIBBON; node++)
            {
                float2 p = _current[baseNode + node];
                float2 dir = node < NODES_PER_RIBBON - 1
                    ? _current[baseNode + node + 1] - p
                    : p - _current[baseNode + node - 1];
                float2 tangent = math.normalizesafe(dir, new float2(1f, 0f));
                float2 perp = new float2(-tangent.y, tangent.x) * (halfWidth * Mathf.Lerp(1f, 0.45f, node / (float)(NODES_PER_RIBBON - 1)));

                _verts.Add(new Vector3(p.x - perp.x, p.y - perp.y, LAYER_Z));
                _verts.Add(new Vector3(p.x + perp.x, p.y + perp.y, LAYER_Z));
                _cols.Add(color);
                _cols.Add(color);

                if (node < NODES_PER_RIBBON - 1)
                {
                    int v = baseVert + (node * 2);
                    _tris.Add(v);
                    _tris.Add(v + 2);
                    _tris.Add(v + 1);
                    _tris.Add(v + 1);
                    _tris.Add(v + 2);
                    _tris.Add(v + 3);
                }
            }
        }

        private void AppendPenaltyFlagQuad()
        {
            int v = _verts.Count;
            float size = 0.55f + (_flagHeight * 0.12f);
            Vector3 center = new Vector3(_flagPos.x, _flagPos.y + (_flagHeight * 0.35f), LAYER_Z - 0.02f);
            Color flagYellow = new Color(1f, 0.88f, 0.12f, 0.96f);

            _verts.Add(center + new Vector3(-size, -size * 0.65f, 0f));
            _verts.Add(center + new Vector3(size, -size * 0.65f, 0f));
            _verts.Add(center + new Vector3(size * 0.7f, size * 0.75f, 0f));
            _verts.Add(center + new Vector3(-size * 0.7f, size * 0.75f, 0f));

            for (int c = 0; c < 4; c++)
            {
                _cols.Add(flagYellow);
            }

            _tris.Add(v);
            _tris.Add(v + 2);
            _tris.Add(v + 1);
            _tris.Add(v);
            _tris.Add(v + 3);
            _tris.Add(v + 2);
        }

        private void BuildMeshRenderer()
        {
            Systems_OverlayMeshFactory.CreateDynamicLayer(
                transform,
                "VerletClothRibbons",
                "PoFootball_VerletClothMesh",
                4,
                out _mesh,
                out _renderer,
                out _material);
        }
    }
}
