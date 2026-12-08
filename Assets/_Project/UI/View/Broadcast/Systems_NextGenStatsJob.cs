using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;

namespace PoFootball.Views
{
    /// <summary>
    /// Burst-compiled Next-Gen Stats analytics kernel (#6):
    /// computes Expected Completion % (xComp), Expected Yards After Catch (xYAC),
    /// defender separation, and optimal rushing gap from live 22-player kinematics.
    /// </summary>
    [BurstCompile]
    public struct Systems_NextGenStatsJob : IJob
    {
        [ReadOnly] public NativeArray<float4> PlayerPosVel;
        [ReadOnly] public NativeArray<int> Sides; // 0 = offense, 1 = defense, -1 = absent
        [ReadOnly] public NativeArray<int> EligibleReceiverSlots;

        public float2 QuarterbackPos;
        public float2 CarrierPos;
        public float LineOfScrimmageY;
        public int ReceiverCount;

        public NativeArray<float> OutExpectedCompletion;
        public NativeArray<float> OutExpectedYac;
        public NativeArray<float> OutSeparation;
        public NativeArray<float3> OutBestRushLane; // xy = world point, z = lane score

        public void Execute()
        {
            for (int recIndex = 0; recIndex < ReceiverCount; recIndex++)
            {
                int slot = EligibleReceiverSlots[recIndex];
                if (slot < 0 || slot >= PlayerPosVel.Length || Sides[slot] != 0)
                {
                    OutExpectedCompletion[recIndex] = 0f;
                    OutExpectedYac[recIndex] = 0f;
                    OutSeparation[recIndex] = 0f;
                    continue;
                }

                float2 pos = PlayerPosVel[slot].xy;
                float minDefDist = 30f;

                for (int defIndex = 0; defIndex < PlayerPosVel.Length; defIndex++)
                {
                    if (Sides[defIndex] != 1)
                    {
                        continue;
                    }

                    float d = math.distance(pos, PlayerPosVel[defIndex].xy);
                    if (d < minDefDist)
                    {
                        minDefDist = d;
                    }
                }

                float airDist = math.distance(QuarterbackPos, pos);
                float sidelineDist = math.max(0f, 24.38f - math.abs(pos.x));

                // Logistic xComp curve calibrated to air distance, separation, and sideline margin.
                float logit = 0.65f
                    + (math.min(minDefDist, 8f) * 0.42f)
                    - (airDist * 0.055f)
                    - (sidelineDist < 2.2f ? 0.45f : 0f);
                float xComp = 1f / (1f + math.exp(-logit));

                float xYac = math.max(0.5f, (minDefDist * 1.45f) + (sidelineDist > 4f ? 1.5f : 0f));

                OutExpectedCompletion[recIndex] = math.saturate(xComp);
                OutExpectedYac[recIndex] = xYac;
                OutSeparation[recIndex] = minDefDist;
            }

            // Evaluate 9 rushing gaps across the line of scrimmage to find the best lane.
            float bestScore = -1f;
            float2 bestPoint = CarrierPos + new float2(0f, 4f);

            for (int gap = -4; gap <= 4; gap++)
            {
                float2 probe = new float2(gap * 2.2f, LineOfScrimmageY + 3.5f);
                float nearestDef = 25f;

                for (int defIndex = 0; defIndex < PlayerPosVel.Length; defIndex++)
                {
                    if (Sides[defIndex] != 1)
                    {
                        continue;
                    }

                    float d = math.distance(probe, PlayerPosVel[defIndex].xy);
                    if (d < nearestDef)
                    {
                        nearestDef = d;
                    }
                }

                float carrierDist = math.distance(CarrierPos, probe);
                float score = math.saturate((nearestDef / 7.5f) - (carrierDist * 0.025f));
                if (score > bestScore)
                {
                    bestScore = score;
                    bestPoint = probe;
                }
            }

            OutBestRushLane[0] = new float3(bestPoint.x, bestPoint.y, math.saturate(bestScore));
        }
    }
}
