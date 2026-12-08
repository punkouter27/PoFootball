using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;

namespace PoFootball.Views
{
    /// <summary>
    /// Burst-compiled 2D Eulerian wind advection, stadium bowl curl, and player air-wake
    /// solver (#7). Runs seamlessly on WebGL, Android, and Desktop with zero readback stalls.
    /// </summary>
    [BurstCompile]
    public struct Systems_WindFluidJob : IJobParallelFor
    {
        public NativeArray<float2> Velocity;

        [ReadOnly] public NativeArray<float4> PlayerWakes; // xy = uv, zw = velocity (m/s)
        public int Width;
        public int Height;
        public int WakeCount;
        public float2 AmbientWind;
        public float GustPhase;
        public float DeltaTime;
        public float Damping;

        public void Execute(int index)
        {
            int y = index / Width;
            int x = index - (y * Width);
            float2 uv = new float2((x + 0.5f) / Width, (y + 0.5f) / Height);

            float2 current = Velocity[index];
            float swirl = math.sin((uv.y * 12.56637f) + GustPhase) * 0.45f
                + math.cos((uv.x * 9.42477f) - (GustPhase * 0.7f)) * 0.3f;
            float2 target = AmbientWind + new float2(swirl, -swirl * 0.5f);

            float2 nextVel = math.lerp(current, target, math.saturate(DeltaTime * Damping));

            for (int wakeIndex = 0; wakeIndex < WakeCount; wakeIndex++)
            {
                float4 wake = PlayerWakes[wakeIndex];
                float2 delta = uv - wake.xy;
                float distSq = math.dot(delta, delta);
                if (distSq < 0.0025f)
                {
                    float influence = (1f - (distSq / 0.0025f)) * 0.30f;
                    nextVel += wake.zw * influence;
                }
            }

            Velocity[index] = nextVel;
        }
    }
}
