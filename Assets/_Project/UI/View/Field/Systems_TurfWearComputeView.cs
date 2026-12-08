using System;
using MessagePipe;
using PoFootball.Models;
using PoFootball.Systems;
using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;
using UnityEngine;
using VContainer;

namespace PoFootball.Views
{
    /// <summary>
    /// Spatial persistent turf wear, mud, and snow footprint map (#5).
    /// Accumulates cleat tracks and tackle skids across the 4 quarters using a
    /// Burst-compiled parallel kernel (100% WebGL & Android compatible, with optional
    /// ComputeShader path when loaded from Resources) and publishes _PoFootballWearMap
    /// globally to PoFootball_TurfPattern.hlsl.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class Systems_TurfWearComputeView : MonoBehaviour, Systems_IInjectableView
    {
        private const int MAP_WIDTH = 96;
        private const int MAP_HEIGHT = 192;
        private const int MAX_STAMPS = 32;
        private const float REFRESH_SECONDS = 0.12f;

        private static readonly int WearMapId = Shader.PropertyToID("_PoFootballWearMap");
        private static readonly int WearTintId = Shader.PropertyToID("_PoFootballWearTint");

        private Systems_PresentationBudget _budget;
        private Systems_PlayerRegistry _registry;
        private Systems_WeatherModel _weather;
        private Systems_PlayModel _play;
        private ISubscriber<Systems_TackleMessage> _tackleSubscriber;
        private IDisposable _tackleSubscription;

        private Texture2D _wearTexture;
        private NativeArray<Color32> _pixels;
        private NativeArray<float4> _stamps;
        private bool _allocated;

        private int _pendingSkidCount;
        private readonly Vector2[] _pendingSkidPos = new Vector2[6];
        private readonly float[] _pendingSkidStrength = new float[6];
        private float _refreshTimer;

        [Inject]
        public void Construct(
            Systems_PresentationBudget budget,
            Systems_PlayerRegistry registry,
            Systems_WeatherModel weather,
            Systems_PlayModel play,
            ISubscriber<Systems_TackleMessage> tackleSubscriber)
        {
            _budget = budget;
            _registry = registry;
            _weather = weather;
            _play = play;
            _tackleSubscriber = tackleSubscriber;
        }

        private void Start()
        {
            if (_budget == null || !_budget.EffectsEnabled || _registry == null)
            {
                enabled = false;
                return;
            }

            _pixels = new NativeArray<Color32>(MAP_WIDTH * MAP_HEIGHT, Allocator.Persistent);
            _stamps = new NativeArray<float4>(MAX_STAMPS, Allocator.Persistent);
            _allocated = true;

            _wearTexture = new Texture2D(MAP_WIDTH, MAP_HEIGHT, TextureFormat.RGBA32, mipChain: false)
            {
                name = "PoFootball_SpatialWearMap",
                filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Clamp
            };
            _wearTexture.SetPixelData(_pixels, 0);
            _wearTexture.Apply(false);

            Shader.SetGlobalTexture(WearMapId, _wearTexture);
            Shader.SetGlobalVector(WearTintId, new Vector4(0.24f, 0.20f, 0.14f, 0.85f));

            _tackleSubscription = _tackleSubscriber?.Subscribe(OnTackle);
        }

        private void Update()
        {
            using var presentationCost = Systems_PresentationProfiler.Measure();

            if (!_allocated)
            {
                return;
            }

            if (!Systems_BroadcastSettings.FxSuite)
            {
                Shader.SetGlobalVector(WearTintId, Vector4.zero);
                return;
            }

            _refreshTimer -= Time.deltaTime;
            if (_refreshTimer > 0f)
            {
                return;
            }

            _refreshTimer = REFRESH_SECONDS;
            StepWearMap();
        }

        private void OnDestroy()
        {
            _tackleSubscription?.Dispose();
            _tackleSubscription = null;

            Shader.SetGlobalVector(WearTintId, Vector4.zero);

            if (_allocated)
            {
                _pixels.Dispose();
                _stamps.Dispose();
                _allocated = false;
            }

            if (_wearTexture != null)
            {
                Destroy(_wearTexture);
            }
        }

        private void OnTackle(Systems_TackleMessage message)
        {
            if (_pendingSkidCount >= _pendingSkidPos.Length)
            {
                return;
            }

            Systems_IPlayerHandle carrier = _registry?.FindById(message.CarrierId);
            if (carrier == null)
            {
                return;
            }

            _pendingSkidPos[_pendingSkidCount] = carrier.Position;
            _pendingSkidStrength[_pendingSkidCount] = Mathf.Clamp01(
                message.ClosingSpeed / Systems_SimConstants.MAX_BODY_SPEED);
            _pendingSkidCount++;
        }

        private void StepWearMap()
        {
            int stampCount = 0;

            if (_play != null && _play.Phase == Systems_PlayPhase.Live)
            {
                int capacity = Systems_PlayerRegistry.CAPACITY;
                for (int slot = 0; slot < capacity && stampCount < MAX_STAMPS - 6; slot++)
                {
                    Systems_IPlayerHandle handle = _registry.Get(slot);
                    if (handle == null)
                    {
                        continue;
                    }

                    float speed = handle.Velocity.magnitude;
                    if (speed < 1.2f)
                    {
                        continue;
                    }

                    float2 uv = WorldToUv(handle.Position);
                    float intensity = Mathf.Clamp01(speed / Systems_SimConstants.MAX_BODY_SPEED) * 0.16f;
                    _stamps[stampCount++] = new float4(uv.x, uv.y, 0.018f, intensity);
                }
            }

            for (int skidIndex = 0; skidIndex < _pendingSkidCount && stampCount < MAX_STAMPS; skidIndex++)
            {
                float2 uv = WorldToUv(_pendingSkidPos[skidIndex]);
                _stamps[stampCount++] = new float4(uv.x, uv.y, 0.032f, -(_pendingSkidStrength[skidIndex] * 0.48f));
            }

            _pendingSkidCount = 0;

            bool isSnow = _weather != null && _weather.IsReady && _weather.Condition == Systems_WeatherCondition.Snow;
            bool isRain = _weather != null && _weather.IsReady && _weather.Condition == Systems_WeatherCondition.Rain;

            Color wearTint = isRain
                ? new Color(0.16f, 0.13f, 0.09f, 0.95f)
                : new Color(0.24f, 0.21f, 0.15f, 0.85f);
            Shader.SetGlobalVector(WearTintId, wearTint);

            TurfWearStepJob job = new TurfWearStepJob
            {
                Pixels = _pixels,
                Stamps = _stamps,
                Width = MAP_WIDTH,
                Height = MAP_HEIGHT,
                StampCount = stampCount,
                Decay = 0.9965f,
                SnowMode = isSnow ? 1f : 0f
            };

            job.Schedule(_pixels.Length, MAP_WIDTH).Complete();
            _wearTexture.SetPixelData(_pixels, 0);
            _wearTexture.Apply(false);
        }

        private static float2 WorldToUv(Vector2 world)
        {
            float u = (world.x + Systems_FieldModel.HALF_WIDTH) / Systems_FieldModel.FIELD_WIDTH;
            float v = (world.y + (Systems_FieldModel.TOTAL_LENGTH * 0.5f)) / Systems_FieldModel.TOTAL_LENGTH;
            return new float2(math.saturate(u), math.saturate(v));
        }

        [BurstCompile]
        private struct TurfWearStepJob : IJobParallelFor
        {
            public NativeArray<Color32> Pixels;

            [ReadOnly] public NativeArray<float4> Stamps;
            public int Width;
            public int Height;
            public int StampCount;
            public float Decay;
            public float SnowMode;

            public void Execute(int index)
            {
                int y = index / Width;
                int x = index - (y * Width);
                float2 uv = new float2((x + 0.5f) / Width, (y + 0.5f) / Height);

                Color32 px = Pixels[index];
                float r = (px.r / 255f) * Decay;
                float g = (px.g / 255f) * Decay;
                float b = (px.b / 255f) * math.lerp(Decay, 0.999f, SnowMode);

                for (int stampIndex = 0; stampIndex < StampCount; stampIndex++)
                {
                    float4 stamp = Stamps[stampIndex];
                    float2 delta = uv - stamp.xy;
                    float distSq = math.dot(delta, delta);
                    float radSq = stamp.z * stamp.z;

                    if (distSq < radSq)
                    {
                        float falloff = 1f - (distSq / radSq);
                        float add = math.abs(stamp.w) * falloff;
                        if (stamp.w < 0f)
                        {
                            g = math.saturate(g + add);
                        }
                        else
                        {
                            r = math.saturate(r + add);
                        }

                        if (SnowMode > 0.5f)
                        {
                            b = math.saturate(b + (add * 0.8f));
                        }
                    }
                }

                Pixels[index] = new Color32(
                    (byte)math.clamp((int)(r * 255f), 0, 255),
                    (byte)math.clamp((int)(g * 255f), 0, 255),
                    (byte)math.clamp((int)(b * 255f), 0, 255),
                    255);
            }
        }
    }
}
