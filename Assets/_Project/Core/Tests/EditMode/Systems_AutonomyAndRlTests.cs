using System;
using NUnit.Framework;
using PoFootball.Models;
using PoFootball.Sensors;
using PoFootball.Systems;
using PoFootball.Views;
using UnityEngine;

namespace PoFootball.Tests
{
    /// <summary>
    /// Unit tests covering all atomic Rule-Based, Priority Scoring, Path/Goal Planning,
    /// Lightweight Memory, Shared Observation Cache, and Tiered Scouting modules (#1-#20).
    /// </summary>
    public sealed class Systems_AutonomyAndRlTests
    {
        [Test]
        public void ActionLegalityBitmask_ComputesExactPreSnapAndLiveMasks()
        {
            Systems_LegalActionFlags fourthInRange = Systems_ActionLegalityBitmask.Compute(
                Systems_PlayPhase.PreSnap, Systems_PlayKind.Scrimmage, 4, 25f, true, false, false);
            Assert.That(Systems_ActionLegalityBitmask.AllowsCall(fourthInRange, Systems_PlayCall.FieldGoal), Is.True);
            Assert.That(Systems_ActionLegalityBitmask.AllowsCall(fourthInRange, Systems_PlayCall.Punt), Is.True);

            Systems_LegalActionFlags fourthOutOfRange = Systems_ActionLegalityBitmask.Compute(
                Systems_PlayPhase.PreSnap, Systems_PlayKind.Scrimmage, 4, 70f, true, false, false);
            Assert.That(Systems_ActionLegalityBitmask.AllowsCall(fourthOutOfRange, Systems_PlayCall.FieldGoal), Is.False);
            Assert.That(Systems_ActionLegalityBitmask.AllowsCall(fourthOutOfRange, Systems_PlayCall.Punt), Is.True);

            Systems_LegalActionFlags liveThrown = Systems_ActionLegalityBitmask.Compute(
                Systems_PlayPhase.Live, Systems_PlayKind.Scrimmage, 2, 40f, true, true, false);
            Assert.That(Systems_ActionLegalityBitmask.Allows(liveThrown, Systems_LegalActionFlags.ForwardThrow), Is.False);
            Assert.That(Systems_ActionLegalityBitmask.Allows(liveThrown, Systems_LegalActionFlags.LateralPitch), Is.True);
        }

        [Test]
        public void ClockManagerFsm_EmitsKneelSpikeAndOnsideDirectives()
        {
            Assert.That(
                Systems_ClockManagerFsm.Evaluate(4, 12f, 24, 21, 1, 1, 0, true, false),
                Is.EqualTo(Systems_ClockDirective.KneelDown));
            Assert.That(
                Systems_ClockManagerFsm.Evaluate(4, 9f, 17, 20, 2, 0, 1, true, false),
                Is.EqualTo(Systems_ClockDirective.SpikeBall));
            Assert.That(
                Systems_ClockManagerFsm.Evaluate(4, 14f, 14, 21, 1, 0, 1, false, true),
                Is.EqualTo(Systems_ClockDirective.OnsideKick));
        }

        [Test]
        public void AudibleCounterTable_CountersZeroBlitzAndCover2()
        {
            Assert.That(
                Systems_AudibleCounterTable.TryGetHotAudible(
                    Systems_DefensiveFormation.ZeroBlitz, 8f, out Systems_Route blitzRoute, out Systems_PlayCall blitzCall),
                Is.True);
            Assert.That(blitzRoute, Is.EqualTo(Systems_Route.Slant));
            Assert.That(blitzCall, Is.EqualTo(Systems_PlayCall.Pass));

            Assert.That(
                Systems_AudibleCounterTable.TryGetHotAudible(
                    Systems_DefensiveFormation.Cover2, 10f, out Systems_Route cover2Route, out Systems_PlayCall cover2Call),
                Is.True);
            Assert.That(cover2Route, Is.EqualTo(Systems_Route.Post));
            Assert.That(cover2Call, Is.EqualTo(Systems_PlayCall.PassDeep));
        }

        [Test]
        public void PhysicsSafetyGuard_SanitizesNaNAndClampsSpeed()
        {
            Vector2 safe = Systems_PhysicsSafetyGuard.SanitizeDriveSteer(
                new Vector2(float.NaN, 5f), Vector2.zero, out bool sanitized);
            Assert.That(sanitized, Is.True);
            Assert.That(float.IsNaN(safe.x), Is.False);
            Assert.That(safe.magnitude, Is.LessThanOrEqualTo(0.86f));

            Vector2 clampedVel = Systems_PhysicsSafetyGuard.ClampBodyVelocity(
                new Vector2(50f, 0f), out bool clamped);
            Assert.That(clamped, Is.True);
            Assert.That(clampedVel.magnitude, Is.EqualTo(Systems_SimConstants.MAX_BODY_SPEED).Within(1e-3f));
        }

        [Test]
        public void PriorityScorers_RankOpenReceiverCarrierThreatAndFatigueConservation()
        {
            float openScore = Systems_ReceiverReadScorer.ScoreReceiver(
                Vector2.zero, new Vector2(5f, 12f), Vector2.up * 5f, 6f, 10f, 0.7f);
            float coveredScore = Systems_ReceiverReadScorer.ScoreReceiver(
                Vector2.zero, new Vector2(5f, 12f), Vector2.zero, 0.8f, 10f, 0.4f);
            Assert.That(openScore, Is.GreaterThan(coveredScore));

            float carrierThreat = Systems_DefenseThreatMatrix.ScoreThreat(Vector2.zero, new Vector2(4f, 4f), true, false, 0f);
            float decoyThreat = Systems_DefenseThreatMatrix.ScoreThreat(Vector2.zero, new Vector2(4f, 4f), false, false, 0f);
            Assert.That(carrierThreat, Is.GreaterThan(decoyThreat));

            Assert.That(Systems_FatigueEffortBudgeter.ComputeEffortScale(0.9f, 25f, true, false), Is.EqualTo(1f));
            Assert.That(Systems_FatigueEffortBudgeter.ComputeEffortScale(0.9f, 28f, false, false), Is.LessThan(0.75f));
        }

        [Test]
        public void UtilityPlayCaller_AdaptsToRunSpamAndSituations()
        {
            Systems_PlayCall afterRunSpam = Systems_UtilityPlayCaller.ChooseBestCall(
                down: 2, yardsToGo: 7f, yardsToGoal: 55f, scoreMargin: 0, secondsRemainingInHalf: 90f, quarter: 2, recentRunRate: 0.95f);
            Assert.That(afterRunSpam.IsPass(), Is.True, "heavy run spam should tilt utility toward pass");

            Systems_PlayCall fourthAndLong = Systems_UtilityPlayCaller.ChooseBestCall(
                down: 4, yardsToGo: 12f, yardsToGoal: 75f, scoreMargin: 0, secondsRemainingInHalf: 100f, quarter: 1, recentRunRate: 0.5f);
            Assert.That(fourthAndLong, Is.EqualTo(Systems_PlayCall.Punt));
        }

        [Test]
        public void PathAndGoalPlanners_EvadeDefenderAssignBlockersInterceptAndPlanDrive()
        {
            Vector2[] defenders = { new Vector2(0.2f, 3f) };
            Vector2 steer = Systems_PotentialFieldPlanner.ComputeSteeringDirection(Vector2.zero, defenders, 1, 1f);
            Assert.That(steer.x, Is.LessThan(0f), "carrier should evade left around defender at +0.2");

            Vector2[] blockers = { new Vector2(-2f, 0f), new Vector2(2f, 0f) };
            Vector2[] rushers = { new Vector2(2.2f, 1.5f), new Vector2(-1.8f, 1.5f) };
            int[] assignments = new int[2];
            Systems_BlockingAssignmentPlanner.AssignBlockers(blockers, 2, rushers, 2, new Vector2(0f, -4f), assignments);
            Assert.That(assignments[0], Is.EqualTo(1));
            Assert.That(assignments[1], Is.EqualTo(0));

            Vector2 intercept = Systems_PursuitInterceptPlanner.ComputeInterceptWaypoint(
                new Vector2(0f, 10f), 8f, new Vector2(0f, 0f), new Vector2(6f, 0f), enforceOutsideLeverage: true);
            Assert.That(intercept.x, Is.GreaterThan(3f), "intercept must lead a rightward sprinting carrier");

            Systems_DriveGoalPlanner planner = new Systems_DriveGoalPlanner();
            Assert.That(planner.Evaluate(4, 25f, 7, 40f, 1, 4f), Is.EqualTo(Systems_DriveGoalState.ClockDrain));
            Assert.That(planner.Evaluate(2, 18f, -3, 50f, 0, 0f), Is.EqualTo(Systems_DriveGoalState.TwoMinuteDrill));
            Assert.That(planner.Evaluate(1, 90f, 0, 50f, 3, 5.2f), Is.EqualTo(Systems_DriveGoalState.PlayActionShot));
        }

        [Test]
        public void LightweightMemoryLedgers_TrackTendenciesMatchupsAndSpatialHeat()
        {
            Systems_PlayTendencyMemory memory = new Systems_PlayTendencyMemory();
            for (int i = 0; i < 20; i++)
            {
                memory.Record(Systems_PlayCall.HandoffHalfback, 5f, true);
            }

            Assert.That(memory.Count, Is.EqualTo(Systems_PlayTendencyMemory.CAPACITY));
            Assert.That(memory.RecentRunRate(8), Is.EqualTo(1f).Within(1e-4f));
            Assert.That(memory.ConsecutiveRuns(), Is.EqualTo(Systems_PlayTendencyMemory.CAPACITY));
            Assert.That(memory.RecentRunYardsAverage(6), Is.EqualTo(5f).Within(1e-4f));

            Systems_MatchupConfidenceLedger ledger = new Systems_MatchupConfidenceLedger();
            ledger.RecordOutcome(6, true);
            ledger.RecordOutcome(6, true);
            ledger.RecordOutcome(7, false);
            Assert.That(ledger.ConfidenceOf(6), Is.GreaterThan(ledger.ConfidenceOf(7)));
            Assert.That(ledger.FindHottestSlot(0, 11, out _), Is.EqualTo(6));

            Systems_SpatialHeatMemory heat = new Systems_SpatialHeatMemory();
            Vector2 hotSpot = new Vector2(10f, 15f);
            heat.StampWorld(hotSpot, 0.75f);
            Assert.That(heat.SampleWorld(hotSpot), Is.GreaterThan(0.7f));
            heat.Decay(0.5f);
            Assert.That(heat.SampleWorld(hotSpot), Is.EqualTo(0.375f).Within(1e-3f));
        }

        [Test]
        public void SharedObservationCache_MatchesDirectSensorWriteBitForBit()
        {
            Systems_FieldModel field = new Systems_FieldModel();
            Sensor_SharedObservationCache cache = new Sensor_SharedObservationCache();

            Vector2 ballPos = new Vector2(-3.5f, 11.2f);
            Vector2 ballVel = new Vector2(4.2f, 14.5f);
            cache.Update(
                episodeIndex: 7,
                physicsTick: 185,
                ballPosition: ballPos,
                ballVelocity: ballVel,
                ballState: Systems_BallState.InFlight,
                call: Systems_PlayCall.PassDeep,
                lineOfScrimmageY: -6.4f,
                down: 3,
                yardsToGo: 8.5f,
                ballHeight: 4.1f,
                kind: Systems_PlayKind.Scrimmage,
                isPreSnap: false);

            float[] direct = new float[Sensor_FootballState.OBSERVATION_SIZE];
            float[] cached = new float[Sensor_FootballState.OBSERVATION_SIZE];

            foreach (Systems_PlayerRole role in Enum.GetValues(typeof(Systems_PlayerRole)))
            {
                Systems_PlayerTraits traits = new Systems_PlayerTraits(0.25f, -0.15f, 0.4f, 0.1f);
                Vector2 pos = new Vector2(4.5f, -2.2f);
                Vector2 vel = new Vector2(-1.4f, 6.2f);

                Sensor_FootballState.Write(
                    direct, field, role, traits, pos, vel, 33f, -18f, 0.42f, false,
                    ballPos, ballVel, Systems_BallState.InFlight, Systems_PlayCall.PassDeep,
                    -6.4f, 3, 8.5f, 185, 4.1f, -1f, Systems_PlayKind.Scrimmage, false);

                Sensor_FootballState.WriteWithCache(
                    cached, field, cache, role, traits, pos, vel, 33f, -18f, 0.42f, false, -1f);

                for (int i = 0; i < Sensor_FootballState.OBSERVATION_SIZE; i++)
                {
                    Assert.That(cached[i], Is.EqualTo(direct[i]).Within(1e-6f), $"role {role} slot {i} drifted");
                }
            }
        }

        [Test]
        public void ScoutingReportService_BuildsNonEmptyLocalReportOffline()
        {
            Systems_ScoutingReportService service = new Systems_ScoutingReportService();
            Systems_PlayTendencyMemory memory = new Systems_PlayTendencyMemory();
            memory.Record(Systems_PlayCall.HandoffHalfback, 6f, true);
            memory.Record(Systems_PlayCall.Pass, 14f, true);

            Systems_MatchupConfidenceLedger matchups = new Systems_MatchupConfidenceLedger();
            matchups.RecordOutcome(6, true);
            matchups.RecordOutcome(6, true);

            Systems_SpatialHeatMemory heat = new Systems_SpatialHeatMemory();
            heat.StampWorld(new Vector2(6f, 12f), 0.6f);

            Systems_NextGenStatsModel nextGen = new Systems_NextGenStatsModel();
            nextGen.RecordPassOutcome(true, 0.55f);

            Systems_DriveGoalPlanner planner = new Systems_DriveGoalPlanner();
            planner.Evaluate(4, 20f, 7, 35f, 2, 5f);

            string report = service.BuildLocalReport(24, 17, memory, matchups, heat, nextGen, planner);
            Assert.That(report, Does.Contain("24-17"));
            Assert.That(report, Does.Contain("Run/Pass mix"));
            Assert.That(report, Does.Contain("CPOE"));
        }
    }
}
