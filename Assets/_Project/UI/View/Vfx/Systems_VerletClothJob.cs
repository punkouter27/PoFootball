using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;

namespace PoFootball.Views
{
    /// <summary>
    /// Zero-allocation Burst 2D Verlet cloth/ribbon integration & constraint solver (#8).
    /// Simulates multiple independent pinned ribbons (goalpost wind ribbons, carrier towel,
    /// sideline banners) in parallel.
    /// </summary>
    [BurstCompile]
    public struct Systems_VerletClothJob : IJob
    {
        public NativeArray<float2> CurrentPositions;
        public NativeArray<float2> PreviousPositions;

        [ReadOnly] public NativeArray<float2> PinPositions;
        [ReadOnly] public NativeArray<float2> RibbonWinds;

        public int RibbonCount;
        public int NodesPerRibbon;
        public float SegmentLength;
        public float DeltaTime;
        public float Damping;

        public void Execute()
        {
            float dtSq = DeltaTime * DeltaTime;

            for (int ribbon = 0; ribbon < RibbonCount; ribbon++)
            {
                int baseIndex = ribbon * NodesPerRibbon;
                float2 pin = PinPositions[ribbon];
                float2 wind = RibbonWinds[ribbon];

                CurrentPositions[baseIndex] = pin;
                PreviousPositions[baseIndex] = pin;

                for (int node = 1; node < NodesPerRibbon; node++)
                {
                    int idx = baseIndex + node;
                    float2 cur = CurrentPositions[idx];
                    float2 prev = PreviousPositions[idx];
                    float2 vel = (cur - prev) * Damping;

                    float flutter = math.sin((node * 1.9f) + (cur.x * 0.7f)) * 0.6f;
                    float2 accel = wind + new float2(-wind.y * 0.15f * flutter, wind.x * 0.15f * flutter);

                    PreviousPositions[idx] = cur;
                    CurrentPositions[idx] = cur + vel + (accel * dtSq);
                }

                // 4 distance-constraint relaxation iterations.
                for (int iter = 0; iter < 4; iter++)
                {
                    CurrentPositions[baseIndex] = pin;
                    for (int node = 0; node < NodesPerRibbon - 1; node++)
                    {
                        int i0 = baseIndex + node;
                        int i1 = i0 + 1;
                        float2 p0 = CurrentPositions[i0];
                        float2 p1 = CurrentPositions[i1];
                        float2 delta = p1 - p0;
                        float dist = math.length(delta);
                        if (dist < 1e-5f)
                        {
                            delta = new float2(SegmentLength, 0f);
                            dist = SegmentLength;
                        }

                        float diff = (dist - SegmentLength) / dist;
                        if (node == 0)
                        {
                            CurrentPositions[i1] = p1 - (delta * diff);
                        }
                        else
                        {
                            float2 corr = delta * (diff * 0.5f);
                            CurrentPositions[i0] = p0 + corr;
                            CurrentPositions[i1] = p1 - corr;
                        }
                    }
                }
            }
        }
    }
}
