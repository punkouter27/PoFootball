using System.Collections.Generic;
using PoFootball.Models;
using PoFootball.Systems;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Splines;
using VContainer;

namespace PoFootball.Views
{
    /// <summary>
    /// Unity Splines broadcast telestrator (#3).
    /// Evaluates smooth Bezier splines via UnityEngine.Splines and builds a single
    /// batched procedural ribbon mesh for pre-snap route trees, defensive coverage
    /// zones, live ball/carrier arcs, and QB Challenge aim previews.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class Systems_TelestratorView : MonoBehaviour, Systems_IInjectableView
    {
        private const int SAMPLES_PER_SPLINE = 10;
        private const float RIBBON_HALF_WIDTH = 0.20f;
        private const float LAYER_Z = -0.06f;

        private static readonly int[] EligibleSlots =
        {
            Systems_PlayDesign.LEFT_RECEIVER_SLOT,
            Systems_PlayDesign.RIGHT_RECEIVER_SLOT,
            Systems_PlayDesign.TIGHT_END_SLOT,
            Systems_PlayDesign.FULLBACK_SLOT,
            Systems_PlayDesign.HALFBACK_SLOT
        };

        private static readonly Color PrimaryRouteColor = new Color(0.98f, 0.80f, 0.22f, 0.72f);
        private static readonly Color SecondaryRouteColor = new Color(0.28f, 0.86f, 0.96f, 0.52f);
        private static readonly Color ZoneShellColor = new Color(0.92f, 0.34f, 0.30f, 0.28f);
        private static readonly Color AimArcColor = new Color(0.98f, 0.92f, 0.38f, 0.80f);

        private Systems_PresentationBudget _budget;
        private Systems_PlayModel _play;
        private Systems_BallModel _ball;
        private Systems_PlayerRegistry _registry;
        private Systems_HumanControlModel _human;

        private Mesh _mesh;
        private MeshRenderer _renderer;
        private Material _material;

        private readonly Spline _scratchSpline = new Spline();
        private readonly List<Vector3> _vertices = new List<Vector3>(512);
        private readonly List<Color> _colors = new List<Color>(512);
        private readonly List<int> _triangles = new List<int>(1024);

        [Inject]
        public void Construct(
            Systems_PresentationBudget budget,
            Systems_PlayModel play,
            Systems_BallModel ball,
            Systems_PlayerRegistry registry,
            Systems_HumanControlModel human)
        {
            _budget = budget;
            _play = play;
            _ball = ball;
            _registry = registry;
            _human = human;
        }

        private void Start()
        {
            if (_budget == null || !_budget.EffectsEnabled || _play == null || _registry == null)
            {
                enabled = false;
                return;
            }

            Systems_OverlayMeshFactory.CreateDynamicLayer(
                transform,
                "TelestratorRibbon",
                "PoFootball_TelestratorMesh",
                2,
                out _mesh,
                out _renderer,
                out _material);
        }

        private void LateUpdate()
        {
            using var presentationCost = Systems_PresentationProfiler.Measure();

            if (_mesh == null || _renderer == null)
            {
                return;
            }

            if (!Systems_BroadcastSettings.Telestrator)
            {
                _renderer.enabled = false;
                return;
            }

            _vertices.Clear();
            _colors.Clear();
            _triangles.Clear();

            if (_play.Phase == Systems_PlayPhase.PreSnap)
            {
                BuildPreSnapRoutes();
                BuildDefensiveZoneShells();
            }
            else if (_play.Phase == Systems_PlayPhase.Live)
            {
                BuildLiveThrowAndCarrierArcs();
            }

            if (_vertices.Count == 0)
            {
                _renderer.enabled = false;
                return;
            }

            _renderer.enabled = true;
            _mesh.Clear();
            _mesh.SetVertices(_vertices);
            _mesh.SetColors(_colors);
            _mesh.SetTriangles(_triangles, 0);
        }

        private void OnDestroy()
        {
            if (_mesh != null)
            {
                Destroy(_mesh);
            }

            if (_material != null)
            {
                Destroy(_material);
            }
        }

        private void BuildPreSnapRoutes()
        {
            float losY = _play.LineOfScrimmageY;
            Systems_PlayDesign design = _play.Design;

            for (int idx = 0; idx < EligibleSlots.Length; idx++)
            {
                int slot = EligibleSlots[idx];
                Systems_IPlayerHandle handle = _registry.Get(slot);
                if (handle == null)
                {
                    continue;
                }

                Systems_Route route = !design.IsNone
                    ? design.RouteOf(slot)
                    : DefaultRouteForSlot(slot, _play.Call);

                if (route == Systems_Route.Block)
                {
                    continue;
                }

                Vector2 start = handle.Position;
                bool legComplete = false;
                Vector2 mid = Systems_RouteBook.TargetFor(route, start, losY, start, ref legComplete, out float _);
                legComplete = true;
                Vector2 end = Systems_RouteBook.TargetFor(route, start, losY, mid, ref legComplete, out float _);

                // Clamp visible projection length so routes read cleanly on screen.
                Vector2 leg1 = Vector2.MoveTowards(start, mid, 11f);
                Vector2 leg2 = Vector2.MoveTowards(leg1, end, 11f);

                Color color = idx == 0 ? PrimaryRouteColor : SecondaryRouteColor;
                AppendSplineRibbon(start, leg1, leg2, color, RIBBON_HALF_WIDTH);
            }
        }

        private void BuildDefensiveZoneShells()
        {
            int capacity = Systems_PlayerRegistry.CAPACITY;
            for (int slot = 0; slot < capacity; slot++)
            {
                Systems_IPlayerHandle handle = _registry.Get(slot);
                if (handle == null || handle.Side != Systems_TeamSide.Defense)
                {
                    continue;
                }

                if (handle.Role != Systems_PlayerRole.Safety && handle.Role != Systems_PlayerRole.Cornerback)
                {
                    continue;
                }

                AppendZoneRing(handle.Position + new Vector2(0f, 2.5f), 3.2f, ZoneShellColor);
            }
        }

        private void BuildLiveThrowAndCarrierArcs()
        {
            if (_ball != null && _ball.IsInFlight)
            {
                Vector2 start = _ball.Position;
                Vector2 end = _ball.HasLandingSpot
                    ? _ball.LandingSpot
                    : _ball.Position + (_ball.Velocity * 0.45f);
                Vector2 mid = Vector2.Lerp(start, end, 0.5f) + new Vector2(0f, 1.5f);
                AppendSplineRibbon(start, mid, end, AimArcColor, RIBBON_HALF_WIDTH * 1.15f);
            }

            if (_human != null && _human.IsEnabled && _human.HumanOnOffense && _human.HasPointer
                && _ball != null && _ball.IsHeld && _ball.CarrierId >= 0)
            {
                Systems_IPlayerHandle qb = _registry.FindById(_ball.CarrierId);
                if (qb != null)
                {
                    Vector2 aimTarget = _human.PointerWorld;
                    Vector2 mid = Vector2.Lerp(qb.Position, aimTarget, 0.5f) + new Vector2(0f, 1.2f);
                    AppendSplineRibbon(qb.Position, mid, aimTarget, SecondaryRouteColor, RIBBON_HALF_WIDTH * 0.85f);
                }
            }
        }

        private void AppendSplineRibbon(Vector2 p0, Vector2 p1, Vector2 p2, Color color, float halfWidth)
        {
            _scratchSpline.Clear();
            _scratchSpline.Add(new BezierKnot(new float3(p0.x, p0.y, LAYER_Z)), TangentMode.AutoSmooth);
            _scratchSpline.Add(new BezierKnot(new float3(p1.x, p1.y, LAYER_Z)), TangentMode.AutoSmooth);
            _scratchSpline.Add(new BezierKnot(new float3(p2.x, p2.y, LAYER_Z)), TangentMode.AutoSmooth);

            int baseVertex = _vertices.Count;
            for (int step = 0; step <= SAMPLES_PER_SPLINE; step++)
            {
                float t = step / (float)SAMPLES_PER_SPLINE;
                float3 pos = SplineUtility.EvaluatePosition(_scratchSpline, t);
                float3 tangent = math.normalizesafe(SplineUtility.EvaluateTangent(_scratchSpline, t), new float3(0f, 1f, 0f));
                Vector2 perp = new Vector2(-tangent.y, tangent.x) * halfWidth;

                Color stepColor = color;
                stepColor.a *= Mathf.Lerp(0.35f, 1f, t);

                _vertices.Add(new Vector3(pos.x - perp.x, pos.y - perp.y, LAYER_Z));
                _vertices.Add(new Vector3(pos.x + perp.x, pos.y + perp.y, LAYER_Z));
                _colors.Add(stepColor);
                _colors.Add(stepColor);

                if (step < SAMPLES_PER_SPLINE)
                {
                    int v = baseVertex + (step * 2);
                    _triangles.Add(v);
                    _triangles.Add(v + 2);
                    _triangles.Add(v + 1);
                    _triangles.Add(v + 1);
                    _triangles.Add(v + 2);
                    _triangles.Add(v + 3);
                }
            }
        }

        private void AppendZoneRing(Vector2 center, float radius, Color color)
        {
            const int SEGMENTS = 12;
            const float RING_THICKNESS = 0.16f;
            int baseVertex = _vertices.Count;

            for (int seg = 0; seg <= SEGMENTS; seg++)
            {
                float angle = (seg / (float)SEGMENTS) * Mathf.PI * 2f;
                float cos = Mathf.Cos(angle);
                float sin = Mathf.Sin(angle);

                float inner = radius - RING_THICKNESS;
                float outer = radius + RING_THICKNESS;

                _vertices.Add(new Vector3(center.x + (cos * inner), center.y + (sin * inner), LAYER_Z));
                _vertices.Add(new Vector3(center.x + (cos * outer), center.y + (sin * outer), LAYER_Z));
                _colors.Add(color);
                _colors.Add(color);

                if (seg < SEGMENTS)
                {
                    int v = baseVertex + (seg * 2);
                    _triangles.Add(v);
                    _triangles.Add(v + 2);
                    _triangles.Add(v + 1);
                    _triangles.Add(v + 1);
                    _triangles.Add(v + 2);
                    _triangles.Add(v + 3);
                }
            }
        }

        private static Systems_Route DefaultRouteForSlot(int slot, Systems_PlayCall call)
        {
            if (call == Systems_PlayCall.PassDeep)
            {
                return slot == Systems_PlayDesign.LEFT_RECEIVER_SLOT ? Systems_Route.Post : Systems_Route.Go;
            }

            switch (slot)
            {
                case Systems_PlayDesign.LEFT_RECEIVER_SLOT:
                    return Systems_Route.Slant;
                case Systems_PlayDesign.RIGHT_RECEIVER_SLOT:
                    return Systems_Route.Out;
                case Systems_PlayDesign.TIGHT_END_SLOT:
                    return Systems_Route.Drag;
                default:
                    return Systems_Route.Block;
            }
        }
    }
}
