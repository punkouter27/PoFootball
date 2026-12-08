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
    /// Runs the 2D Eulerian wind & player air-wake fluid solver (#7) and publishes
    /// the velocity grid into Systems_WindFieldModel for VFX, Verlet Cloth, and DSP audio.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class Systems_WindFluidView : MonoBehaviour, Systems_IInjectableView
    {
        private const float STEP_INTERVAL = 0.08f;

        private Systems_PresentationBudget _budget;
        private Systems_WeatherModel _weather;
        private Systems_PlayerRegistry _registry;
        private Systems_WindFieldModel _windField;

        private NativeArray<float2> _velocity;
        private NativeArray<float4> _playerWakes;
        private bool _allocated;
        private float _stepTimer;
        private float _gustPhase;

        [Inject]
        public void Construct(
            Systems_PresentationBudget budget,
            Systems_WeatherModel weather,
            Systems_PlayerRegistry registry,
            Systems_WindFieldModel windField)
        {
            _budget = budget;
            _weather = weather;
            _registry = registry;
            _windField = windField;
        }

        private void Start()
        {
            if (_budget == null || !_budget.EffectsEnabled || _windField == null)
            {
                enabled = false;
                return;
            }

            int cellCount = Systems_WindFieldModel.GRID_WIDTH * Systems_WindFieldModel.GRID_HEIGHT;
            _velocity = new NativeArray<float2>(cellCount, Allocator.Persistent);
            _playerWakes = new NativeArray<float4>(Systems_PlayerRegistry.CAPACITY, Allocator.Persistent);
            _allocated = true;
        }

        private void Update()
        {
            using var presentationCost = Systems_PresentationProfiler.Measure();

            if (!_allocated)
            {
                return;
            }

            _stepTimer -= Time.deltaTime;
            if (_stepTimer > 0f)
            {
                return;
            }

            _stepTimer = STEP_INTERVAL;
            StepFluid(STEP_INTERVAL);
        }

        private void OnDestroy()
        {
            if (_allocated)
            {
                _velocity.Dispose();
                _playerWakes.Dispose();
                _allocated = false;
            }
        }

        private void StepFluid(float dt)
        {
            Vector2 ambient = ComputeAmbientWind();
            _gustPhase += dt * (1.2f + (ambient.magnitude * 0.15f));
            float gustMod = 1f + (0.25f * Mathf.Sin(_gustPhase));
            Vector2 gustWind = ambient * gustMod;
            _windField.SetAmbientWind(gustWind, gustMod);

            int wakeCount = 0;
            if (_registry != null)
            {
                int capacity = Systems_PlayerRegistry.CAPACITY;
                for (int slot = 0; slot < capacity; slot++)
                {
                    Systems_IPlayerHandle handle = _registry.Get(slot);
                    if (handle == null)
                    {
                        continue;
                    }

                    Vector2 vel = handle.Velocity;
                    if (vel.sqrMagnitude < 4f)
                    {
                        continue;
                    }

                    float u = Mathf.Clamp01((handle.Position.x + Systems_FieldModel.HALF_WIDTH) / Systems_FieldModel.FIELD_WIDTH);
                    float v = Mathf.Clamp01((handle.Position.y + (Systems_FieldModel.TOTAL_LENGTH * 0.5f)) / Systems_FieldModel.TOTAL_LENGTH);
                    _playerWakes[wakeCount++] = new float4(u, v, vel.x, vel.y);
                }
            }

            Systems_WindFluidJob job = new Systems_WindFluidJob
            {
                Velocity = _velocity,
                PlayerWakes = _playerWakes,
                Width = Systems_WindFieldModel.GRID_WIDTH,
                Height = Systems_WindFieldModel.GRID_HEIGHT,
                WakeCount = wakeCount,
                AmbientWind = new float2(gustWind.x, gustWind.y),
                GustPhase = _gustPhase,
                DeltaTime = dt,
                Damping = 2.4f
            };

            job.Schedule(_velocity.Length, Systems_WindFieldModel.GRID_WIDTH).Complete();

            Vector2[] managedGrid = _windField.VelocityGrid;
            for (int index = 0; index < managedGrid.Length; index++)
            {
                float2 v = _velocity[index];
                managedGrid[index] = new Vector2(v.x, v.y);
            }
        }

        private Vector2 ComputeAmbientWind()
        {
            if (_weather == null || !_weather.IsReady)
            {
                return new Vector2(1.8f, 0.7f);
            }

            float speedMetersPerSecond = _weather.WindSpeedKmh / 3.6f;
            // Meteorological "from" angle rotated 180 deg to blowing-toward vector.
            float towardRad = (_weather.WindFromDegrees + 180f) * Mathf.Deg2Rad;
            return new Vector2(Mathf.Sin(towardRad), Mathf.Cos(towardRad)) * speedMetersPerSecond;
        }
    }
}
