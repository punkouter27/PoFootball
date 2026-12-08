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
    /// Procedural 2D biomechanics & kinesthetic micro-animation layer (#10).
    /// Renders tackle wrap-up tension tethers when defenders sustain contact on the
    /// carrier, QB throw wind-up/follow-through arcs, and cut-lean direction vectors
    /// driven by second-order spring-damper dynamics — zero Rigidbody2D changes.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class Systems_KinestheticsView : MonoBehaviour, Systems_IInjectableView
    {
        private const float WRAP_TETHER_RADIUS = 2.0f;
        private const float LAYER_Z = -0.09f;

        private Systems_PresentationBudget _budget;
        private Systems_PlayerRegistry _registry;
        private Systems_BallModel _ball;
        private Systems_PlayModel _play;

        private ISubscriber<Systems_GrindMessage> _grindSubscriber;
        private ISubscriber<Systems_PassThrownMessage> _thrownSubscriber;
        private IDisposable _subscriptions;

        private Mesh _mesh;
        private MeshRenderer _renderer;
        private Material _material;
        private readonly List<Vector3> _verts = new List<Vector3>(256);
        private readonly List<Color> _cols = new List<Color>(256);
        private readonly List<int> _tris = new List<int>(512);

        private float _grindEnergy;
        private float _throwArcTimer;
        private Vector2 _throwOrigin;
        private Vector2 _throwDir;

        // Second-order spring state for carrier cut-lean visual indicator.
        private Vector2 _prevCarrierVel;
        private Vector2 _springLean;
        private Vector2 _springLeanVel;

        [Inject]
        public void Construct(
            Systems_PresentationBudget budget,
            Systems_PlayerRegistry registry,
            Systems_BallModel ball,
            Systems_PlayModel play,
            ISubscriber<Systems_GrindMessage> grindSubscriber,
            ISubscriber<Systems_PassThrownMessage> thrownSubscriber)
        {
            _budget = budget;
            _registry = registry;
            _ball = ball;
            _play = play;
            _grindSubscriber = grindSubscriber;
            _thrownSubscriber = thrownSubscriber;
        }

        private void Start()
        {
            if (_budget == null || !_budget.EffectsEnabled || _registry == null)
            {
                enabled = false;
                return;
            }

            BuildRenderer();

            DisposableBagBuilder bag = DisposableBag.CreateBuilder();
            _grindSubscriber?.Subscribe(OnGrind).AddTo(bag);
            _thrownSubscriber?.Subscribe(OnPassThrown).AddTo(bag);
            _subscriptions = bag.Build();
        }

        private void LateUpdate()
        {
            using var presentationCost = Systems_PresentationProfiler.Measure();

            if (_mesh == null || _renderer == null)
            {
                return;
            }

            if (!Systems_BroadcastSettings.FxSuite || _play == null || _play.Phase != Systems_PlayPhase.Live)
            {
                _renderer.enabled = false;
                return;
            }

            float dt = Mathf.Min(Time.deltaTime, 0.033f);
            _grindEnergy = Mathf.Max(0f, _grindEnergy - (dt * 3.5f));
            if (_throwArcTimer > 0f)
            {
                _throwArcTimer = Mathf.Max(0f, _throwArcTimer - dt);
            }

            RebuildKinesthetics(dt);
        }

        private void OnDestroy()
        {
            _subscriptions?.Dispose();
            _subscriptions = null;

            if (_mesh != null)
            {
                Destroy(_mesh);
            }

            if (_material != null)
            {
                Destroy(_material);
            }
        }

        private void OnGrind(Systems_GrindMessage message)
        {
            _grindEnergy = Mathf.Clamp01(Mathf.Max(_grindEnergy, message.Strength));
        }

        private void OnPassThrown(Systems_PassThrownMessage message)
        {
            Systems_IPlayerHandle qb = _registry?.FindById(message.ThrowerId);
            if (qb == null)
            {
                return;
            }

            _throwOrigin = qb.Position;
            _throwDir = _ball != null && _ball.Velocity.sqrMagnitude > 0.1f
                ? _ball.Velocity.normalized
                : Vector2.up;
            _throwArcTimer = 0.28f;
        }

        private void RebuildKinesthetics(float dt)
        {
            _verts.Clear();
            _cols.Clear();
            _tris.Clear();

            if (_ball != null && _ball.IsHeld && _ball.CarrierId >= 0)
            {
                Systems_IPlayerHandle carrier = _registry.FindById(_ball.CarrierId);
                if (carrier != null)
                {
                    StepCarrierCutSpring(carrier, dt);
                    AppendWrapTethers(carrier);
                }
            }

            if (_throwArcTimer > 0f)
            {
                AppendThrowFollowThrough();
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

        private void StepCarrierCutSpring(Systems_IPlayerHandle carrier, float dt)
        {
            Vector2 vel = carrier.Velocity;
            Vector2 accel = (vel - _prevCarrierVel) / Mathf.Max(dt, 0.005f);
            _prevCarrierVel = vel;

            // Extract perpendicular cut component.
            Vector2 forward = vel.sqrMagnitude > 0.25f ? vel.normalized : Vector2.up;
            Vector2 perpAccel = accel - (forward * Vector2.Dot(accel, forward));
            Vector2 targetLean = Vector2.ClampMagnitude(perpAccel * 0.08f, 1.3f);

            // Second-order damped harmonic oscillator (f = 4.5 Hz, zeta = 0.65).
            const float OMEGA = 28.27f;
            const float ZETA = 0.65f;
            Vector2 force = (OMEGA * OMEGA * (targetLean - _springLean)) - (2f * ZETA * OMEGA * _springLeanVel);
            _springLeanVel += force * dt;
            _springLean += _springLeanVel * dt;

            if (_springLean.sqrMagnitude > 0.06f)
            {
                Color cutColor = new Color(1f, 0.92f, 0.55f, Mathf.Clamp01(_springLean.magnitude * 0.55f));
                AppendSegment(carrier.Position, carrier.Position + _springLean, 0.11f, cutColor);
            }
        }

        private void AppendWrapTethers(Systems_IPlayerHandle carrier)
        {
            if (_grindEnergy <= 0.05f)
            {
                return;
            }

            int capacity = Systems_PlayerRegistry.CAPACITY;
            float maxDistSq = WRAP_TETHER_RADIUS * WRAP_TETHER_RADIUS;
            Color tetherColor = new Color(1f, 0.38f, 0.22f, 0.35f + (_grindEnergy * 0.45f));

            for (int slot = 0; slot < capacity; slot++)
            {
                Systems_IPlayerHandle other = _registry.Get(slot);
                if (other == null || other.Side == carrier.Side)
                {
                    continue;
                }

                if ((other.Position - carrier.Position).sqrMagnitude <= maxDistSq)
                {
                    AppendSegment(other.Position, carrier.Position, 0.10f, tetherColor);
                }
            }
        }

        private void AppendThrowFollowThrough()
        {
            float alpha = Mathf.Clamp01(_throwArcTimer / 0.28f) * 0.72f;
            Color arcColor = new Color(0.98f, 0.90f, 0.45f, alpha);
            Vector2 perp = new Vector2(-_throwDir.y, _throwDir.x);
            Vector2 a = _throwOrigin + (_throwDir * 0.8f) - (perp * 0.7f);
            Vector2 b = _throwOrigin + (_throwDir * 1.4f);
            Vector2 c = _throwOrigin + (_throwDir * 0.8f) + (perp * 0.7f);
            AppendSegment(a, b, 0.12f, arcColor);
            AppendSegment(b, c, 0.12f, arcColor);
        }

        private void AppendSegment(Vector2 start, Vector2 end, float halfWidth, Color color)
        {
            Systems_OverlayMeshFactory.AppendSegment(
                _verts, _cols, _tris, start, end, halfWidth, LAYER_Z, color);
        }

        private void BuildRenderer()
        {
            Systems_OverlayMeshFactory.CreateDynamicLayer(
                transform,
                "KinestheticsOverlay",
                "PoFootball_KinestheticsMesh",
                5,
                out _mesh,
                out _renderer,
                out _material);
        }
    }
}
