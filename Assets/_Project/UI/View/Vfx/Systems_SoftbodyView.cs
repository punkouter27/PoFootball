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
    /// 2D spring-mass softbody & elastic deformation view (#9).
    /// Simulates 8 elastic end-zone pylons that bend and snap back when brushed by
    /// diving players, plus elastic ball launch compression visuals — purely in
    /// presentation space without altering Rigidbody2D colliders.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class Systems_SoftbodyView : MonoBehaviour, Systems_IInjectableView
    {
        private const int PYLON_COUNT = 8;
        private const float PYLON_TOUCH_RADIUS = 1.55f;
        private const float LAYER_Z = -0.07f;

        private Systems_PresentationBudget _budget;
        private Systems_PlayerRegistry _registry;
        private Systems_BallModel _ball;
        private ISubscriber<Systems_PassThrownMessage> _thrownSubscriber;
        private IDisposable _thrownSubscription;

        private readonly Vector2[] _pylonRoots = new Vector2[PYLON_COUNT];
        private readonly Vector2[] _pylonBend = new Vector2[PYLON_COUNT];
        private readonly Vector2[] _pylonBendVel = new Vector2[PYLON_COUNT];

        private Mesh _mesh;
        private MeshRenderer _renderer;
        private Material _material;
        private readonly List<Vector3> _verts = new List<Vector3>(128);
        private readonly List<Color> _cols = new List<Color>(128);
        private readonly List<int> _tris = new List<int>(256);

        private float _ballSquashPulse;

        [Inject]
        public void Construct(
            Systems_PresentationBudget budget,
            Systems_PlayerRegistry registry,
            Systems_BallModel ball,
            ISubscriber<Systems_PassThrownMessage> thrownSubscriber)
        {
            _budget = budget;
            _registry = registry;
            _ball = ball;
            _thrownSubscriber = thrownSubscriber;
        }

        private void Start()
        {
            if (_budget == null || !_budget.EffectsEnabled)
            {
                enabled = false;
                return;
            }

            float halfW = Systems_FieldModel.HALF_WIDTH;
            float goalY = Systems_FieldModel.ATTACKING_GOAL_LINE_Y;
            float backY = Systems_FieldModel.TOTAL_LENGTH * 0.5f;

            _pylonRoots[0] = new Vector2(-halfW, goalY);
            _pylonRoots[1] = new Vector2(halfW, goalY);
            _pylonRoots[2] = new Vector2(-halfW, backY);
            _pylonRoots[3] = new Vector2(halfW, backY);
            _pylonRoots[4] = new Vector2(-halfW, -goalY);
            _pylonRoots[5] = new Vector2(halfW, -goalY);
            _pylonRoots[6] = new Vector2(-halfW, -backY);
            _pylonRoots[7] = new Vector2(halfW, -backY);

            BuildRenderer();
            _thrownSubscription = _thrownSubscriber?.Subscribe(OnPassThrown);
        }

        private void LateUpdate()
        {
            using var presentationCost = Systems_PresentationProfiler.Measure();

            if (_mesh == null || _renderer == null)
            {
                return;
            }

            if (!Systems_BroadcastSettings.FxSuite)
            {
                _renderer.enabled = false;
                return;
            }

            float dt = Mathf.Min(Time.deltaTime, 0.033f);
            StepPylons(dt);
            if (_ballSquashPulse > 0f)
            {
                _ballSquashPulse = Mathf.Max(0f, _ballSquashPulse - (dt * 4.5f));
            }

            RebuildMesh();
        }

        private void OnDestroy()
        {
            _thrownSubscription?.Dispose();
            _thrownSubscription = null;

            if (_mesh != null)
            {
                Destroy(_mesh);
            }

            if (_material != null)
            {
                Destroy(_material);
            }
        }

        private void OnPassThrown(Systems_PassThrownMessage message)
        {
            _ballSquashPulse = 1f;
        }

        private void StepPylons(float dt)
        {
            int capacity = _registry != null ? Systems_PlayerRegistry.CAPACITY : 0;

            for (int pylonIndex = 0; pylonIndex < PYLON_COUNT; pylonIndex++)
            {
                Vector2 root = _pylonRoots[pylonIndex];

                for (int slot = 0; slot < capacity; slot++)
                {
                    Systems_IPlayerHandle handle = _registry.Get(slot);
                    if (handle == null)
                    {
                        continue;
                    }

                    Vector2 delta = root - handle.Position;
                    float distSq = delta.sqrMagnitude;
                    if (distSq < PYLON_TOUCH_RADIUS * PYLON_TOUCH_RADIUS && distSq > 1e-4f)
                    {
                        Vector2 pushDir = delta.normalized;
                        float speed = Mathf.Max(2f, handle.Velocity.magnitude);
                        _pylonBendVel[pylonIndex] += pushDir * (speed * 2.2f * dt);
                    }
                }

                // Damped elastic restoring spring.
                Vector2 springForce = (-_pylonBend[pylonIndex] * 65f) - (_pylonBendVel[pylonIndex] * 7.5f);
                _pylonBendVel[pylonIndex] += springForce * dt;
                _pylonBend[pylonIndex] += _pylonBendVel[pylonIndex] * dt;
                _pylonBend[pylonIndex] = Vector2.ClampMagnitude(_pylonBend[pylonIndex], 1.15f);
            }
        }

        private void RebuildMesh()
        {
            _verts.Clear();
            _cols.Clear();
            _tris.Clear();

            Color pylonBase = new Color(1f, 0.42f, 0.08f, 0.96f);
            Color pylonTip = new Color(1f, 0.62f, 0.18f, 0.98f);

            for (int pylonIndex = 0; pylonIndex < PYLON_COUNT; pylonIndex++)
            {
                Vector2 root = _pylonRoots[pylonIndex];
                Vector2 tip = root + _pylonBend[pylonIndex] + new Vector2(0f, 0.35f);
                AppendTaperedQuad(root, tip, 0.22f, 0.15f, pylonBase, pylonTip);
            }

            if (_ballSquashPulse > 0.02f && _ball != null && _ball.IsAirborne)
            {
                Vector2 pos = _ball.Position;
                Vector2 dir = _ball.Velocity.sqrMagnitude > 0.01f ? _ball.Velocity.normalized : Vector2.up;
                Color pulseColor = new Color(1f, 0.88f, 0.55f, _ballSquashPulse * 0.48f);
                AppendTaperedQuad(
                    pos - (dir * (0.45f * _ballSquashPulse)),
                    pos + (dir * (0.65f * _ballSquashPulse)),
                    0.34f,
                    0.18f,
                    pulseColor,
                    pulseColor);
            }

            Systems_OverlayMeshFactory.FlushMesh(_mesh, _renderer, _verts, _cols, _tris);
        }

        private void AppendTaperedQuad(
            Vector2 start,
            Vector2 end,
            float startHalfW,
            float endHalfW,
            Color startColor,
            Color endColor)
        {
            Systems_OverlayMeshFactory.AppendTaperedQuad(
                _verts, _cols, _tris, start, end, startHalfW, endHalfW, LAYER_Z, startColor, endColor);
        }

        private void BuildRenderer()
        {
            Systems_OverlayMeshFactory.CreateDynamicLayer(
                transform,
                "SoftbodyPylons",
                "PoFootball_SoftbodyMesh",
                3,
                out _mesh,
                out _renderer,
                out _material);
        }
    }
}
