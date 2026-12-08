using System;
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
    /// Runs the Burst Next-Gen Stats analytics kernel (#6) at 10 Hz during live plays,
    /// tracks CPOE & RYOE in Systems_NextGenStatsModel, and renders crisp on-turf
    /// passing-window rings and optimal rushing lane chevrons when enabled.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class Systems_NextGenStatsView : MonoBehaviour, Systems_IInjectableView
    {
        private const float REFRESH_SECONDS = 0.1f;
        private const float LAYER_Z = -0.05f;

        private static readonly int[] EligibleSlots =
        {
            Systems_PlayDesign.TIGHT_END_SLOT,
            Systems_PlayDesign.LEFT_RECEIVER_SLOT,
            Systems_PlayDesign.RIGHT_RECEIVER_SLOT,
            Systems_PlayDesign.FULLBACK_SLOT,
            Systems_PlayDesign.HALFBACK_SLOT
        };

        private Systems_PresentationBudget _budget;
        private Systems_PlayerRegistry _registry;
        private Systems_PlayModel _play;
        private Systems_BallModel _ball;
        private Systems_NextGenStatsModel _stats;

        private ISubscriber<Systems_PassThrownMessage> _thrownSubscriber;
        private ISubscriber<Systems_PassCaughtMessage> _caughtSubscriber;
        private ISubscriber<Systems_DownResolvedMessage> _resolvedSubscriber;
        private IDisposable _subscriptions;

        private NativeArray<float4> _playerPosVel;
        private NativeArray<int> _sides;
        private NativeArray<int> _eligibleSlots;
        private NativeArray<float> _outXComp;
        private NativeArray<float> _outXYac;
        private NativeArray<float> _outSep;
        private NativeArray<float3> _outBestLane;
        private bool _allocated;

        private Mesh _overlayMesh;
        private MeshRenderer _overlayRenderer;
        private Material _overlayMaterial;
        private readonly System.Collections.Generic.List<Vector3> _verts = new System.Collections.Generic.List<Vector3>(256);
        private readonly System.Collections.Generic.List<Color> _cols = new System.Collections.Generic.List<Color>(256);
        private readonly System.Collections.Generic.List<int> _tris = new System.Collections.Generic.List<int>(512);

        private float _refreshTimer;
        private float _lastThrowExpectedComp = 0.55f;
        private bool _passThrownThisPlay;

        [Inject]
        public void Construct(
            Systems_PresentationBudget budget,
            Systems_PlayerRegistry registry,
            Systems_PlayModel play,
            Systems_BallModel ball,
            Systems_NextGenStatsModel stats,
            ISubscriber<Systems_PassThrownMessage> thrownSubscriber,
            ISubscriber<Systems_PassCaughtMessage> caughtSubscriber,
            ISubscriber<Systems_DownResolvedMessage> resolvedSubscriber)
        {
            _budget = budget;
            _registry = registry;
            _play = play;
            _ball = ball;
            _stats = stats;
            _thrownSubscriber = thrownSubscriber;
            _caughtSubscriber = caughtSubscriber;
            _resolvedSubscriber = resolvedSubscriber;
        }

        private void Start()
        {
            if (_budget == null || !_budget.EffectsEnabled || _registry == null || _stats == null)
            {
                enabled = false;
                return;
            }

            int capacity = Systems_PlayerRegistry.CAPACITY;
            _playerPosVel = new NativeArray<float4>(capacity, Allocator.Persistent);
            _sides = new NativeArray<int>(capacity, Allocator.Persistent);
            _eligibleSlots = new NativeArray<int>(EligibleSlots.Length, Allocator.Persistent);
            for (int index = 0; index < EligibleSlots.Length; index++)
            {
                _eligibleSlots[index] = EligibleSlots[index];
            }

            _outXComp = new NativeArray<float>(EligibleSlots.Length, Allocator.Persistent);
            _outXYac = new NativeArray<float>(EligibleSlots.Length, Allocator.Persistent);
            _outSep = new NativeArray<float>(EligibleSlots.Length, Allocator.Persistent);
            _outBestLane = new NativeArray<float3>(1, Allocator.Persistent);
            _allocated = true;

            BuildOverlayRenderer();

            DisposableBagBuilder bag = DisposableBag.CreateBuilder();
            _thrownSubscriber?.Subscribe(OnPassThrown).AddTo(bag);
            _caughtSubscriber?.Subscribe(OnPassCaught).AddTo(bag);
            _resolvedSubscriber?.Subscribe(OnDownResolved).AddTo(bag);
            _subscriptions = bag.Build();
        }

        private void Update()
        {
            using var presentationCost = Systems_PresentationProfiler.Measure();

            if (!_allocated || _play == null)
            {
                return;
            }

            if (_play.Phase != Systems_PlayPhase.Live)
            {
                if (_overlayRenderer != null)
                {
                    _overlayRenderer.enabled = false;
                }

                return;
            }

            _refreshTimer -= Time.deltaTime;
            if (_refreshTimer > 0f)
            {
                return;
            }

            _refreshTimer = REFRESH_SECONDS;
            ComputeAnalytics();
            RenderOverlay();
        }

        private void OnDestroy()
        {
            _subscriptions?.Dispose();
            _subscriptions = null;

            if (_allocated)
            {
                _playerPosVel.Dispose();
                _sides.Dispose();
                _eligibleSlots.Dispose();
                _outXComp.Dispose();
                _outXYac.Dispose();
                _outSep.Dispose();
                _outBestLane.Dispose();
                _allocated = false;
            }

            if (_overlayMesh != null)
            {
                Destroy(_overlayMesh);
            }

            if (_overlayMaterial != null)
            {
                Destroy(_overlayMaterial);
            }
        }

        private void OnPassThrown(Systems_PassThrownMessage message)
        {
            _passThrownThisPlay = true;
            _lastThrowExpectedComp = _stats.FindExpectedCompletionFor(message.TargetId, 0.55f);
        }

        private void OnPassCaught(Systems_PassCaughtMessage message)
        {
            if (!_passThrownThisPlay)
            {
                return;
            }

            _stats.RecordPassOutcome(!message.Intercepted, _lastThrowExpectedComp);
            _passThrownThisPlay = false;
        }

        private void OnDownResolved(Systems_DownResolvedMessage message)
        {
            if (_passThrownThisPlay)
            {
                _stats.RecordPassOutcome(false, _lastThrowExpectedComp);
                _passThrownThisPlay = false;
            }
            else if (message.Call == Systems_PlayCall.KeepQuarterback
                || message.Call == Systems_PlayCall.HandoffFullback
                || message.Call == Systems_PlayCall.HandoffHalfback)
            {
                float expectedRush = 2.5f + (_stats.OptimalRushLaneScore * 4.5f);
                _stats.RecordRushOutcome(message.YardsGained, expectedRush);
            }
        }

        private void ComputeAnalytics()
        {
            int capacity = Systems_PlayerRegistry.CAPACITY;
            float2 qbPos = float2.zero;
            float2 carrierPos = _ball != null ? new float2(_ball.Position.x, _ball.Position.y) : float2.zero;

            for (int slot = 0; slot < capacity; slot++)
            {
                Systems_IPlayerHandle handle = _registry.Get(slot);
                if (handle == null)
                {
                    _sides[slot] = -1;
                    continue;
                }

                Vector2 pos = handle.Position;
                Vector2 vel = handle.Velocity;
                _playerPosVel[slot] = new float4(pos.x, pos.y, vel.x, vel.y);
                _sides[slot] = handle.Side == Systems_TeamSide.Offense ? 0 : 1;

                if (handle.Role == Systems_PlayerRole.Quarterback && handle.Side == Systems_TeamSide.Offense)
                {
                    qbPos = new float2(pos.x, pos.y);
                }
            }

            Systems_NextGenStatsJob job = new Systems_NextGenStatsJob
            {
                PlayerPosVel = _playerPosVel,
                Sides = _sides,
                EligibleReceiverSlots = _eligibleSlots,
                QuarterbackPos = qbPos,
                CarrierPos = carrierPos,
                LineOfScrimmageY = _play.LineOfScrimmageY,
                ReceiverCount = EligibleSlots.Length,
                OutExpectedCompletion = _outXComp,
                OutExpectedYac = _outXYac,
                OutSeparation = _outSep,
                OutBestRushLane = _outBestLane
            };

            job.Run();

            _stats.BeginFrame();
            for (int recIndex = 0; recIndex < EligibleSlots.Length; recIndex++)
            {
                int slot = EligibleSlots[recIndex];
                Systems_IPlayerHandle handle = _registry.Get(slot);
                if (handle == null)
                {
                    continue;
                }

                _stats.SetReceiver(
                    recIndex,
                    handle.Id,
                    handle.Position,
                    _outXComp[recIndex],
                    _outXYac[recIndex],
                    _outSep[recIndex]);
            }

            float3 bestLane = _outBestLane[0];
            _stats.SetOptimalRushLane(new Vector2(bestLane.x, bestLane.y), bestLane.z);
        }

        private void RenderOverlay()
        {
            if (_overlayRenderer == null || _overlayMesh == null)
            {
                return;
            }

            if (!Systems_BroadcastSettings.NextGenStats)
            {
                _overlayRenderer.enabled = false;
                return;
            }

            _verts.Clear();
            _cols.Clear();
            _tris.Clear();

            for (int recIndex = 0; recIndex < _stats.ReceiverCount; recIndex++)
            {
                float xComp = _stats.GetExpectedCompletion(recIndex);
                if (xComp < 0.45f)
                {
                    continue;
                }

                Vector2 pos = _stats.GetReceiverPosition(recIndex);
                Color windowColor = Color.Lerp(
                    new Color(0.95f, 0.72f, 0.18f, 0.42f),
                    new Color(0.24f, 0.92f, 0.56f, 0.62f),
                    Mathf.InverseLerp(0.45f, 0.85f, xComp));
                AppendRing(pos, 1.15f + (xComp * 0.75f), 0.14f, windowColor);
            }

            if (_stats.OptimalRushLaneScore > 0.35f)
            {
                AppendChevron(_stats.OptimalRushLanePoint, new Color(0.25f, 0.92f, 0.98f, 0.55f));
            }

            if (_verts.Count == 0)
            {
                _overlayRenderer.enabled = false;
                return;
            }

            _overlayRenderer.enabled = true;
            _overlayMesh.Clear();
            _overlayMesh.SetVertices(_verts);
            _overlayMesh.SetColors(_cols);
            _overlayMesh.SetTriangles(_tris, 0);
        }

        private void BuildOverlayRenderer()
        {
            Systems_OverlayMeshFactory.CreateDynamicLayer(
                transform,
                "NextGenStatsOverlay",
                "PoFootball_NextGenStatsMesh",
                1,
                out _overlayMesh,
                out _overlayRenderer,
                out _overlayMaterial);
            _overlayRenderer.enabled = false;
        }

        private void AppendRing(Vector2 center, float radius, float thickness, Color color)
        {
            const int SEGMENTS = 14;
            int baseV = _verts.Count;
            for (int seg = 0; seg <= SEGMENTS; seg++)
            {
                float a = (seg / (float)SEGMENTS) * Mathf.PI * 2f;
                float c = Mathf.Cos(a);
                float s = Mathf.Sin(a);

                _verts.Add(new Vector3(center.x + (c * (radius - thickness)), center.y + (s * (radius - thickness)), LAYER_Z));
                _verts.Add(new Vector3(center.x + (c * radius), center.y + (s * radius), LAYER_Z));
                _cols.Add(color);
                _cols.Add(color);

                if (seg < SEGMENTS)
                {
                    int v = baseV + (seg * 2);
                    _tris.Add(v);
                    _tris.Add(v + 2);
                    _tris.Add(v + 1);
                    _tris.Add(v + 1);
                    _tris.Add(v + 2);
                    _tris.Add(v + 3);
                }
            }
        }

        private void AppendChevron(Vector2 center, Color color)
        {
            int v = _verts.Count;
            _verts.Add(new Vector3(center.x, center.y + 1.4f, LAYER_Z));
            _verts.Add(new Vector3(center.x - 1.1f, center.y - 0.6f, LAYER_Z));
            _verts.Add(new Vector3(center.x + 1.1f, center.y - 0.6f, LAYER_Z));
            _cols.Add(color);
            _cols.Add(color);
            _cols.Add(color);
            _tris.Add(v);
            _tris.Add(v + 2);
            _tris.Add(v + 1);
        }
    }
}
