using System.Collections.Generic;
using NUnit.Framework;
using PoFootball.Models;
using PoFootball.Systems;
using PoFootball.Views;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;
using UnityEngine;

namespace PoFootball.Tests
{
    /// <summary>
    /// Unit tests verifying core math, Burst jobs, serialization, validation, and
    /// decision logic across the 20-item multi-domain feature suite.
    /// </summary>
    public sealed class Systems_FeatureSuiteTests
    {
        [Test]
        public void NextGenStatsJob_HigherSeparation_ProducesHigherExpectedCompletion()
        {
            NativeArray<float4> posVel = new NativeArray<float4>(22, Allocator.TempJob);
            NativeArray<int> sides = new NativeArray<int>(22, Allocator.TempJob);
            NativeArray<int> eligible = new NativeArray<int>(2, Allocator.TempJob);
            NativeArray<float> outXComp = new NativeArray<float>(2, Allocator.TempJob);
            NativeArray<float> outXYac = new NativeArray<float>(2, Allocator.TempJob);
            NativeArray<float> outSep = new NativeArray<float>(2, Allocator.TempJob);
            NativeArray<float3> outLane = new NativeArray<float3>(1, Allocator.TempJob);

            try
            {
                for (int index = 0; index < 22; index++)
                {
                    sides[index] = -1;
                }

                // Slot 6: Wide-open receiver (defender 8m away). Slot 7: tightly covered (1m away).
                posVel[6] = new float4(-8f, 10f, 0f, 0f);
                sides[6] = 0;
                posVel[7] = new float4(8f, 10f, 0f, 0f);
                sides[7] = 0;

                posVel[11] = new float4(8f, 11f, 0f, 0f);
                sides[11] = 1;

                eligible[0] = 6;
                eligible[1] = 7;

                Systems_NextGenStatsJob job = new Systems_NextGenStatsJob
                {
                    PlayerPosVel = posVel,
                    Sides = sides,
                    EligibleReceiverSlots = eligible,
                    QuarterbackPos = new float2(0f, 0f),
                    CarrierPos = new float2(0f, 0f),
                    LineOfScrimmageY = 0f,
                    ReceiverCount = 2,
                    OutExpectedCompletion = outXComp,
                    OutExpectedYac = outXYac,
                    OutSeparation = outSep,
                    OutBestRushLane = outLane
                };
                job.Run();

                Assert.That(outXComp[0], Is.GreaterThan(outXComp[1]), "open receiver must have higher xComp");
                Assert.That(outXYac[0], Is.GreaterThan(outXYac[1]), "open receiver must have higher xYAC");
                Assert.That(outLane[0].z, Is.GreaterThan(0f));
            }
            finally
            {
                posVel.Dispose();
                sides.Dispose();
                eligible.Dispose();
                outXComp.Dispose();
                outXYac.Dispose();
                outSep.Dispose();
                outLane.Dispose();
            }
        }

        [Test]
        public void WindFluidJob_RelaxesTowardAmbientWindAndSamplesSmoothly()
        {
            int count = Systems_WindFieldModel.GRID_WIDTH * Systems_WindFieldModel.GRID_HEIGHT;
            NativeArray<float2> velocity = new NativeArray<float2>(count, Allocator.TempJob);
            NativeArray<float4> wakes = new NativeArray<float4>(1, Allocator.TempJob);

            try
            {
                wakes[0] = new float4(0.5f, 0.5f, 0f, 8f);

                Systems_WindFluidJob job = new Systems_WindFluidJob
                {
                    Velocity = velocity,
                    PlayerWakes = wakes,
                    Width = Systems_WindFieldModel.GRID_WIDTH,
                    Height = Systems_WindFieldModel.GRID_HEIGHT,
                    WakeCount = 1,
                    AmbientWind = new float2(6f, 0f),
                    GustPhase = 0f,
                    DeltaTime = 0.25f,
                    Damping = 2f
                };
                job.Schedule(count, Systems_WindFieldModel.GRID_WIDTH).Complete();

                Systems_WindFieldModel model = new Systems_WindFieldModel();
                for (int index = 0; index < count; index++)
                {
                    model.VelocityGrid[index] = new Vector2(velocity[index].x, velocity[index].y);
                }

                Vector2 sampled = model.SampleWorld(Vector2.zero);
                Assert.That(sampled.x, Is.GreaterThan(1f), "wind field must advect toward +X ambient wind");
            }
            finally
            {
                velocity.Dispose();
                wakes.Dispose();
            }
        }

        [Test]
        public void VerletClothJob_MaintainsPinAndSegmentLengths()
        {
            const int NODES = 6;
            const float SEG_LEN = 0.5f;

            NativeArray<float2> current = new NativeArray<float2>(NODES, Allocator.TempJob);
            NativeArray<float2> previous = new NativeArray<float2>(NODES, Allocator.TempJob);
            NativeArray<float2> pins = new NativeArray<float2>(1, Allocator.TempJob);
            NativeArray<float2> winds = new NativeArray<float2>(1, Allocator.TempJob);

            try
            {
                pins[0] = new float2(2f, 3f);
                winds[0] = new float2(12f, 2f);

                for (int node = 0; node < NODES; node++)
                {
                    float2 p = pins[0] + new float2(node * SEG_LEN, 0f);
                    current[node] = p;
                    previous[node] = p;
                }

                Systems_VerletClothJob job = new Systems_VerletClothJob
                {
                    CurrentPositions = current,
                    PreviousPositions = previous,
                    PinPositions = pins,
                    RibbonWinds = winds,
                    RibbonCount = 1,
                    NodesPerRibbon = NODES,
                    SegmentLength = SEG_LEN,
                    DeltaTime = 0.02f,
                    Damping = 0.92f
                };

                for (int step = 0; step < 10; step++)
                {
                    job.Run();
                }

                Assert.That(math.distance(current[0], pins[0]), Is.LessThan(1e-4f), "pin node moved");
                float firstSegment = math.distance(current[0], current[1]);
                Assert.That(firstSegment, Is.EqualTo(SEG_LEN).Within(0.05f), "distance constraint drifted");
            }
            finally
            {
                current.Dispose();
                previous.Dispose();
                pins.Dispose();
                winds.Dispose();
            }
        }

        [Test]
        public void CoachAdvisor_RecommendsPuntBackedUpAndGoForItShortYardage()
        {
            Systems_CoachAdvisorView.ComputeCalibratedFourthDown(
                yardsToGo: 10f, yardsToGoal: 82f, margin: 0f, timeFrac: 0.75f,
                out float goBacked, out float fgBacked, out float puntBacked);

            Assert.That(puntBacked, Is.GreaterThan(goBacked), "4th & 10 from own 18 should favor punt");
            Assert.That(fgBacked, Is.EqualTo(0f), "own 18 is out of field goal range");

            Systems_CoachAdvisorView.ComputeCalibratedFourthDown(
                yardsToGo: 1f, yardsToGoal: 42f, margin: -3f, timeFrac: 0.15f,
                out float goShort, out float fgShort, out float puntShort);

            Assert.That(goShort, Is.GreaterThan(puntShort), "trailing late on 4th & 1 should favor going for it");
            Assert.That(goShort, Is.GreaterThanOrEqualTo(fgShort));
        }

        [Test]
        public void ReplaySerializer_RoundTripsTapeThroughShareCode()
        {
            Systems_ReplayTape original = new Systems_ReplayTape(20, 4);
            for (int frame = 0; frame < 8; frame++)
            {
                int slot = original.Append();
                original.WriteBall(slot, new Vector2(frame * 1.25f, -5f + frame), frame * 0.5f);
                original.WriteCarrier(slot, frame % 4);
                for (int player = 0; player < 4; player++)
                {
                    original.WritePlayer(slot, player, new Vector2(player * 2f, frame * 0.75f), player * 45f);
                }
            }

            string code = Systems_ReplaySerializer.EncodeShareCode(original);
            Assert.That(code, Is.Not.Empty);
            Assert.That(Systems_ReplaySerializer.TryDecodeShareCode(code, out Systems_ReplayTape decoded), Is.True);
            Assert.That(decoded.Count, Is.EqualTo(original.Count));
            Assert.That(decoded.PlayerCount, Is.EqualTo(original.PlayerCount));

            decoded.SampleBall(5f, out Vector2 ballPos, out float ballHeight);
            Assert.That(ballPos.x, Is.EqualTo(6.25f).Within(0.02f));
            Assert.That(ballHeight, Is.EqualTo(2.5f).Within(0.02f));
            Assert.That(decoded.CarrierAt(5f), Is.EqualTo(1));
        }

        [Test]
        public void PlaybookJsonCodec_ValidatesDefaultAndRejectsInvalidSchema()
        {
            Systems_CustomPlaybookData sample = Systems_PlaybookJsonCodec.CreateDefaultSample();
            string json = Systems_PlaybookJsonCodec.Serialize(sample);

            Assert.That(
                Systems_PlaybookJsonCodec.TryDeserializeAndValidate(json, out Systems_CustomPlaybookData parsed, out List<string> errors),
                Is.True,
                string.Join("; ", errors));
            Assert.That(parsed.Plays.Count, Is.EqualTo(3));

            sample.HomeColorHex = "NOT_A_COLOR";
            sample.Plays[0].BasePlayCall = "IllegalFakePlay";
            string badJson = Systems_PlaybookJsonCodec.Serialize(sample);

            Assert.That(
                Systems_PlaybookJsonCodec.TryDeserializeAndValidate(badJson, out _, out List<string> badErrors),
                Is.False);
            Assert.That(badErrors.Count, Is.GreaterThanOrEqualTo(2));
        }

        [Test]
        public void CommentaryBooth_AddsAnalystNoteOnHotCompletionStreak()
        {
            Systems_CommentaryBooth booth = new Systems_CommentaryBooth();
            Systems_NextGenStatsModel stats = new Systems_NextGenStatsModel();

            string lastLine = string.Empty;
            for (int play = 0; play < 3; play++)
            {
                Systems_PlayFacts facts = new Systems_PlayFacts
                {
                    Resolved = true,
                    Offense = Systems_TeamId.Home,
                    Kind = Systems_PlayKind.Scrimmage,
                    Result = Systems_DownResult.NextDown,
                    Outcome = Systems_PlayOutcome.Tackle,
                    Call = Systems_PlayCall.Pass,
                    Thrown = true,
                    Caught = true,
                    YardsGained = 8f
                };
                lastLine = booth.Compose(facts, stats);
            }

            Assert.That(booth.LastLineWasAnalyst, Is.True);
            Assert.That(lastLine, Does.Contain("[ANALYST]"));
        }

        [Test]
        public void ProceduralAudio_GeneratesAllAnimalVoicesAndFoleyWithoutNaN()
        {
            AudioClip[] clips =
            {
                Systems_ToneBank.AnimalHawkCry(),
                Systems_ToneBank.AnimalPantherSnarl(),
                Systems_ToneBank.AnimalCheetahChirp(),
                Systems_ToneBank.AnimalBearGrowl(),
                Systems_ToneBank.AnimalWolfHowl(),
                Systems_ToneBank.AnimalPredatorSnap(),
                Systems_ToneBank.MudSquelch(),
                Systems_ToneBank.SnowCrunch(),
                Systems_ToneBank.TensionSnare(),
                Systems_ToneBank.BrassFanfare(),
                Systems_ToneBank.TurnoverSting(),
                Systems_ToneBank.UiPrimaryChime(),
                Systems_ToneBank.UiToggleDetent()
            };

            for (int index = 0; index < clips.Length; index++)
            {
                AudioClip clip = clips[index];
                Assert.That(clip, Is.Not.Null);
                Assert.That(clip.samples, Is.GreaterThan(0));

                float[] samples = new float[clip.samples];
                clip.GetData(samples, 0);
                float peak = 0f;
                for (int s = 0; s < samples.Length; s++)
                {
                    Assert.That(float.IsNaN(samples[s]), Is.False, clip.name + " produced NaN");
                    peak = Mathf.Max(peak, Mathf.Abs(samples[s]));
                }

                Assert.That(peak, Is.GreaterThan(0.05f), clip.name + " was silent");
                Assert.That(peak, Is.LessThanOrEqualTo(1f), clip.name + " clipped above 1");
                Object.DestroyImmediate(clip);
            }
        }

        [Test]
        public void AnimalVoiceMapper_AssignsDistinctSpeciesByRole()
        {
            AudioClip hawk = Systems_ToneBank.AnimalHawkCry();
            AudioClip panther = Systems_ToneBank.AnimalPantherSnarl();
            AudioClip bear = Systems_ToneBank.AnimalBearGrowl();
            AudioClip wolf = Systems_ToneBank.AnimalWolfHowl();
            AudioClip snap = Systems_ToneBank.AnimalPredatorSnap();

            try
            {
                Assert.That(
                    Systems_AgentAnimalVoiceSynth.SelectRoleAnimalClip(
                        Systems_PlayerRole.Quarterback, hawk, panther, bear, wolf, snap, 0.5f),
                    Is.SameAs(hawk));
                Assert.That(
                    Systems_AgentAnimalVoiceSynth.SelectRoleAnimalClip(
                        Systems_PlayerRole.WideReceiver, hawk, panther, bear, wolf, snap, 0.5f),
                    Is.SameAs(panther));
                Assert.That(
                    Systems_AgentAnimalVoiceSynth.SelectRoleAnimalClip(
                        Systems_PlayerRole.OffensiveLine, hawk, panther, bear, wolf, snap, 0.5f),
                    Is.SameAs(bear));
                Assert.That(
                    Systems_AgentAnimalVoiceSynth.SelectRoleAnimalClip(
                        Systems_PlayerRole.Linebacker, hawk, panther, bear, wolf, snap, 0.3f),
                    Is.SameAs(wolf));
                Assert.That(
                    Systems_AgentAnimalVoiceSynth.SelectRoleAnimalClip(
                        Systems_PlayerRole.Cornerback, hawk, panther, bear, wolf, snap, 0.85f),
                    Is.SameAs(snap));
            }
            finally
            {
                Object.DestroyImmediate(hawk);
                Object.DestroyImmediate(panther);
                Object.DestroyImmediate(bear);
                Object.DestroyImmediate(wolf);
                Object.DestroyImmediate(snap);
            }
        }

        [Test]
        public void UiMotion_ConfigureScaleXBar_UsesTransformScaleNotWidth()
        {
            UnityEngine.UIElements.VisualElement bar = new UnityEngine.UIElements.VisualElement();
            Systems_UiMotion.ConfigureScaleXBar(bar);
            Systems_UiMotion.SetScaleX(bar, 0.65f);

            Assert.That(bar.style.scale.value.value.x, Is.EqualTo(0.65f).Within(1e-4f));
            Assert.That(bar.style.scale.value.value.y, Is.EqualTo(1f).Within(1e-4f));
        }
    }
}
