using NUnit.Framework;
using PoFootball.Models;
using PoFootball.Systems;
using UnityEngine;

namespace PoFootball.Tests
{
    /// <summary>
    /// Comprehensive EditMode unit tests verifying all 20 American football realism
    /// upgrades (#1-#20) across schemes, biomechanics, trench play, passing/catching,
    /// special teams, rules, and tactical coaching adaptation.
    /// </summary>
    public sealed class Systems_FootballRealism20Tests
    {
        private sealed class StubHandle : Systems_IPlayerHandle
        {
            public int Id { get; set; }
            public Systems_PlayerRole Role { get; set; }
            public Systems_TeamSide Side => Systems_RoleTable.SideOf(Role);
            public Vector2 Position { get; set; }
            public Vector2 Velocity { get; set; }
            public Vector2 Facing { get; set; } = Vector2.up;
            public bool IsCarrier { get; private set; }
            public float Fatigue => 0f;
            public void SetCarrier(bool isCarrier) => IsCarrier = isCarrier;
            public void ResetTo(Vector2 position) => Position = position;
            public void Freeze() { }
            public void RestBetweenPlays() { }
            public void SetTeamColor(Color color) { }
            public void Nudge(Vector2 velocity) => Velocity = velocity;
        }

        // --- #1-#5: Schemes, Spacing & Formations --------------------------------

        [Test]
        public void Realism01_ZoneCoverageAndPatternMatching_AssignsDistinctShellsAndCarriesVerticals()
        {
            Assert.That(Systems_ZoneCoveragePlanner.UsesZoneRules(Systems_DefensiveFormation.Cover2), Is.True);
            Assert.That(Systems_ZoneCoveragePlanner.UsesZoneRules(Systems_DefensiveFormation.ZeroBlitz), Is.False);

            // Cover 2 puts safeties in deep halves and corners in cloud flats.
            Vector2 fs = Systems_ZoneCoveragePlanner.ComputeLandmark(
                Systems_ZoneCoveragePlanner.AssignmentFor(Systems_CoverageShell.Cover2Zone, Systems_FormationBook.FREE_SAFETY_SLOT_INDEX),
                0f, 0f, Vector2.zero);
            Vector2 ss = Systems_ZoneCoveragePlanner.ComputeLandmark(
                Systems_ZoneCoveragePlanner.AssignmentFor(Systems_CoverageShell.Cover2Zone, Systems_FormationBook.STRONG_SAFETY_SLOT_INDEX),
                0f, 0f, Vector2.zero);
            Vector2 cbL = Systems_ZoneCoveragePlanner.ComputeLandmark(
                Systems_ZoneCoveragePlanner.AssignmentFor(Systems_CoverageShell.Cover2Zone, Systems_FormationBook.CORNERBACK_LEFT_SLOT_INDEX),
                0f, 0f, Vector2.zero);

            Assert.That(fs.x, Is.LessThan(-4f));
            Assert.That(ss.x, Is.GreaterThan(4f));
            Assert.That(cbL.y, Is.LessThan(fs.y - 6f), "cloud flat corner plays shallow beneath deep half safety");

            // Pattern-match carries a receiver running vertically into the deep left third.
            Systems_PlayerRegistry reg = new Systems_PlayerRegistry();
            reg.Register(Systems_FormationBook.WIDE_RECEIVER_LEFT_SLOT_INDEX, new StubHandle
            {
                Id = Systems_FormationBook.WIDE_RECEIVER_LEFT_SLOT_INDEX,
                Role = Systems_PlayerRole.WideReceiver,
                Position = new Vector2(-13f, 11f),
                Velocity = new Vector2(0f, 7.5f),
            });

            Vector2 matched = Systems_ZoneCoveragePlanner.ResolveZoneOrPatternMatch(
                Systems_CoverageShell.Cover3Match,
                Systems_FormationBook.CORNERBACK_LEFT_SLOT_INDEX,
                0f, 0f, Vector2.zero, reg);
            Assert.That(matched.y, Is.GreaterThan(11f), "pattern-match stays goalside over vertical threat");
            Assert.That(Mathf.Abs(matched.x - (-13f)), Is.LessThan(2f));
        }

        [Test]
        public void Realism02_HashMarksAndFieldBoundaryGeometry_SpotsAndAnglesCorrectly()
        {
            float leftSpot = Systems_HashGeometry.ClampSpotToHashes(-18f);
            float rightSpot = Systems_HashGeometry.ClampSpotToHashes(18f);

            Assert.That(leftSpot, Is.EqualTo(-Systems_HashGeometry.NFL_HASH_HALF_WIDTH_METRES).Within(1e-4f));
            Assert.That(rightSpot, Is.EqualTo(Systems_HashGeometry.NFL_HASH_HALF_WIDTH_METRES).Within(1e-4f));
            Assert.That(Systems_HashGeometry.ClassifyHash(leftSpot), Is.EqualTo(Systems_HashSide.LeftHash));
            Assert.That(Systems_HashGeometry.FieldSideSign(leftSpot), Is.EqualTo(1f));
            Assert.That(Systems_HashGeometry.FieldWidthMetres(leftSpot), Is.GreaterThan(Systems_HashGeometry.BoundaryWidthMetres(leftSpot)));

            Systems_HashGeometry.ComputeFieldGoalGeometry(rightSpot, 20f, out float angledYards, out float angleDeg);
            Systems_HashGeometry.ComputeFieldGoalGeometry(0f, 20f, out float centerYards, out float centerDeg);
            Assert.That(angledYards, Is.GreaterThan(centerYards), "hash-mark kick is slightly longer than centered");
            Assert.That(Mathf.Abs(angleDeg), Is.GreaterThan(2f));
            Assert.That(centerDeg, Is.EqualTo(0f).Within(1e-4f));
        }

        [Test]
        public void Realism03_PersonnelPackages_MatchDefenseAndGateHandoffLegality()
        {
            Assert.That(
                Systems_PersonnelPackage.SelectOffense(3, 10f, 50f, false),
                Is.EqualTo(Systems_OffensivePersonnel.P10_FourWide));
            Assert.That(
                Systems_PersonnelPackage.MatchDefense(Systems_OffensivePersonnel.P11_Spread),
                Is.EqualTo(Systems_DefensivePackage.Nickel));
            Assert.That(
                Systems_PersonnelPackage.MatchDefense(Systems_OffensivePersonnel.P00_Empty),
                Is.EqualTo(Systems_DefensivePackage.Dime));

            // In 21 Base, FB is within handoff reach; in 11 Spread, FB is flexed to slot WR so handoff is illegal.
            Assert.That(
                Systems_PersonnelPackage.CanHandoffToSlot(
                    Systems_OffensiveFormation.ProI, Systems_OffensivePersonnel.P21_Base,
                    Systems_AlignmentVariation.Balanced, Systems_FormationBook.FULLBACK_SLOT_INDEX),
                Is.True);
            Assert.That(
                Systems_PersonnelPackage.CanHandoffToSlot(
                    Systems_OffensiveFormation.Shotgun, Systems_OffensivePersonnel.P11_Spread,
                    Systems_AlignmentVariation.TripsRight, Systems_FormationBook.FULLBACK_SLOT_INDEX),
                Is.False);
            Assert.That(
                Systems_PersonnelPackage.CanHandoffToSlot(
                    Systems_OffensiveFormation.Shotgun, Systems_OffensivePersonnel.P00_Empty,
                    Systems_AlignmentVariation.EmptySpread, Systems_FormationBook.HALFBACK_SLOT_INDEX),
                Is.False);
        }

        [Test]
        public void Realism04_PreSnapMotionAndShellDisguise_DiagnosesManVsZoneLegally()
        {
            Systems_PreSnapMotionPlanner motion = new Systems_PreSnapMotionPlanner();
            motion.BeginSnap(
                Systems_MotionKind.JetAcross,
                Systems_FormationBook.WIDE_RECEIVER_RIGHT_SLOT_INDEX,
                new Vector2(12f, -0.8f),
                0f,
                disguiseShellRotation: true);

            Vector2 mid = motion.EvaluateMotionPosition(0.5f, 0f);
            Assert.That(mid.y, Is.LessThan(-0.8f), "motioning player stays legally behind LOS");

            // Defender followed across formation -> Man detected.
            Assert.That(
                motion.DiagnoseCoverage(12f, 4f, -16f),
                Is.EqualTo(Systems_CoverageDiagnosis.ManDetected));
            // Defender held zone landmark -> Zone detected.
            Assert.That(
                motion.DiagnoseCoverage(12f, 11.5f, -16f),
                Is.EqualTo(Systems_CoverageDiagnosis.ZoneDetected));

            Vector2 disguisedFs = motion.ComputeDisguisedSafetyPosition(
                Systems_FormationBook.FREE_SAFETY_SLOT_INDEX, 0f, 0f, new Vector2(0f, 13.5f));
            Assert.That(disguisedFs.x, Is.LessThan(-5f), "single-high FS disguises in two-high shell pre-snap");
        }

        [Test]
        public void Realism05_PreSnapPlayCallCoordinator_SeparatesQuickThreeStepFromDeepDrops()
        {
            Systems_PlayDesign slants = Systems_Playbook.Plays[8]; // SLANTS
            Systems_PlayDesign paDeep = Systems_Playbook.Plays[18]; // PA DEEP

            Systems_PreSnapPlayCallPlan quickPlan = Systems_PreSnapPlayCallCoordinator.PlanFor(
                slants, Systems_DefensiveFormation.ZeroBlitz, 2, 7f);
            Systems_PreSnapPlayCallPlan deepPlan = Systems_PreSnapPlayCallCoordinator.PlanFor(
                paDeep, Systems_DefensiveFormation.Cover2, 1, 10f);

            Assert.That(quickPlan.IsQuickGame, Is.True);
            Assert.That(quickPlan.TargetReleaseTick, Is.LessThan(Systems_SimConstants.DROPBACK_TICKS));
            Assert.That(deepPlan.Timing, Is.EqualTo(Systems_DropTimingKind.DeepSevenStep));
            Assert.That(deepPlan.TargetReleaseTick, Is.GreaterThan(quickPlan.TargetReleaseTick));
        }

        // --- #6-#11: Trench Play, Physics & Biomechanics -------------------------

        [Test]
        public void Realism06_BiomechanicsFrictionCircle_CapsTurnRateAtHighSpeedAndWetTurf()
        {
            float slowRate = Systems_BiomechanicsModel.MaxTurnRateAtSpeed(
                Systems_PlayerRole.WideReceiver, default, 2.0f, 1.0f);
            float sprintRate = Systems_BiomechanicsModel.MaxTurnRateAtSpeed(
                Systems_PlayerRole.WideReceiver, default, 9.0f, 1.0f);
            float wetSprintRate = Systems_BiomechanicsModel.MaxTurnRateAtSpeed(
                Systems_PlayerRole.WideReceiver, default, 9.0f, 0.72f);

            Assert.That(sprintRate, Is.LessThan(slowRate), "full-speed turning is bounded by lateral turf friction");
            Assert.That(wetSprintRate, Is.LessThan(sprintRate), "wet turf further reduces lateral grip");
            Assert.That(
                Systems_BiomechanicsModel.BreakEntrySpeed(9.0f, 90f, 1f),
                Is.LessThan(Systems_BiomechanicsModel.BreakEntrySpeed(9.0f, 10f, 1f)));
        }

        [Test]
        public void Realism07_TrenchEngagementSystem_ResolvesBullRushShedAndEdgeContain()
        {
            Systems_TrenchEngagementSystem trench = new Systems_TrenchEngagementSystem();
            Systems_PlayerTraits eliteEdge = new Systems_PlayerTraits(0.8f, 0.9f, 0.8f, 0f);
            Systems_PlayerTraits tiredGuard = new Systems_PlayerTraits(-0.2f, -0.3f, -0.2f, 0f);

            Systems_EngagementOutcome last = Systems_EngagementOutcome.Neutral;
            Vector2 impulse = Vector2.zero;
            for (int tick = 0; tick < 25; tick++)
            {
                last = trench.TickEngagement(
                    0, 11, Systems_RushMoveKind.BullRush, tiredGuard, 0.6f, eliteEdge, 0.1f, out impulse);
                if (last == Systems_EngagementOutcome.RusherShedClean)
                {
                    break;
                }
            }

            Assert.That(last, Is.EqualTo(Systems_EngagementOutcome.RusherShedClean));
            Assert.That(impulse.y, Is.LessThan(0f), "bull rush drives rusher into the backfield");

            Vector2 contain = Systems_TrenchEngagementSystem.ComputeEdgeContainTarget(
                new Vector2(-3f, 0.8f), new Vector2(0f, -6f), isLeftEdgeDefender: true);
            Assert.That(contain.x, Is.LessThan(-1.5f), "left edge contain protects outside shoulder");
        }

        [Test]
        public void Realism08_BlockingSchemesPullsAndStunts_ComputeAuthenticLineAssignments()
        {
            Vector2[] blockers = { new Vector2(-3f, -0.8f), new Vector2(-1.5f, -0.8f), new Vector2(0f, -0.8f) };
            Vector2[] rushers = { new Vector2(-2.2f, 0.8f), new Vector2(0.5f, 0.8f) };
            int[] assignments = new int[3];

            Systems_BlockingAssignmentPlanner.AssignProtectionScheme(
                Systems_BlockingAssignmentPlanner.ProtectionScheme.SlideLeft,
                blockers, 3, rushers, 2, new Vector2(0f, -5f), assignments);

            // All 3 blockers have valid assignments (unassigned blocker forms a combo double-team).
            Assert.That(assignments[0], Is.GreaterThanOrEqualTo(0));
            Assert.That(assignments[1], Is.GreaterThanOrEqualTo(0));
            Assert.That(assignments[2], Is.GreaterThanOrEqualTo(0));

            Assert.That(
                Systems_BlockingAssignmentPlanner.TryGetPullTarget(
                    Systems_BlockingAssignmentPlanner.RunBlockingConcept.PowerPull, 1, true, 0f, 0f, out Vector2 pull),
                Is.True);
            Assert.That(pull.x, Is.GreaterThan(2.5f), "left guard pulls to right C-gap on Power Right");

            Vector2 dtCrash = Systems_BlockingAssignmentPlanner.ComputeStuntRushTarget(
                Systems_BlockingAssignmentPlanner.DefensiveStuntKind.TackleEndTwist, 1, 10, new Vector2(0f, -6f), 0f);
            Vector2 deLoop = Systems_BlockingAssignmentPlanner.ComputeStuntRushTarget(
                Systems_BlockingAssignmentPlanner.DefensiveStuntKind.TackleEndTwist, 0, 30, new Vector2(0f, -6f), 0f);
            Assert.That(dtCrash.x, Is.LessThan(-2f), "DT crashes wide across tackle");
            Assert.That(Mathf.Abs(deLoop.x), Is.LessThan(1.5f), "DE loops inside behind DT crash");
        }

        [Test]
        public void Realism09_PocketAndLanePlanner_ClimbsCollapsingEdgesAndFindsDaylightGap()
        {
            Vector2 qb = new Vector2(0f, -7f);
            Vector2[] edgeRushers = { new Vector2(-2.8f, -6.5f), new Vector2(2.8f, -6.5f) };
            Vector2 climb = Systems_PocketAndLanePlanner.ComputeQuarterbackPocketSlide(qb, 0f, edgeRushers, 2);
            Assert.That(climb.y, Is.GreaterThan(qb.y + 1.0f), "QB climbs up into clean interior pocket when edges collapse");

            Vector2[] crowdedMiddle = { new Vector2(-0.6f, 1.5f), new Vector2(0.7f, 1.5f), new Vector2(-2.3f, 1.6f) };
            Vector2 lane = Systems_PocketAndLanePlanner.SelectBestRunLane(new Vector2(0f, -3f), 0f, 0f, crowdedMiddle, 3);
            Assert.That(lane.x, Is.GreaterThan(1.5f), "RB one-cuts to open right-side daylight lane");
        }

        [Test]
        public void Realism10_PressReleaseResolver_JamsInsideFiveYardsAndDisengagesPastFive()
        {
            Systems_PlayerTraits physicalDb = new Systems_PlayerTraits(0f, 0.9f, 0f, 0f, 0f, 0f, 0.9f);
            Systems_PlayerTraits lightWr = new Systems_PlayerTraits(0f, -0.4f, -0.3f, 0f);

            Systems_PressResult jam = Systems_PressReleaseResolver.ResolvePress(
                new Vector2(12f, 1.0f), new Vector2(11.6f, 2.0f), 0f, lightWr, physicalDb, defenderInsideLeverage: true);
            Assert.That(jam.Outcome, Is.EqualTo(Systems_PressOutcome.JammedSlowed));
            Assert.That(jam.TimingDelayTicks, Is.GreaterThan(0));
            Assert.That(jam.SpeedMultiplier, Is.LessThan(1f));

            Systems_PressResult pastFive = Systems_PressReleaseResolver.ResolvePress(
                new Vector2(12f, 8.0f), new Vector2(11.6f, 8.5f), 0f, lightWr, physicalDb, true);
            Assert.That(pastFive.Outcome, Is.EqualTo(Systems_PressOutcome.NoPress), "no press chuck beyond 5 yards");
        }

        [Test]
        public void Realism11_BallCarrierMoves_SupportJukeTruckCoverBallAndQbSlide()
        {
            Systems_CarrierMoveEffect slide = Systems_BallCarrierMoves.Execute(
                Systems_CarrierMoveKind.QbSlide, Systems_PlayerRole.Quarterback, default, 0.2f, 1f, 50, 1f, 0.5f);
            Assert.That(slide.GivesSelfUp, Is.True);
            Assert.That(slide.FumbleRiskMultiplier, Is.EqualTo(0f));

            Systems_CarrierMoveEffect cover = Systems_BallCarrierMoves.Execute(
                Systems_CarrierMoveKind.CoverBall, Systems_PlayerRole.RunningBack, default, 0.2f, 1f, 0, 1f, 0.5f);
            Assert.That(cover.FumbleRiskMultiplier, Is.LessThan(0.5f));
            Assert.That(cover.SpeedScale, Is.LessThan(1f));

            Systems_CarrierMoveEffect juke = Systems_BallCarrierMoves.Execute(
                Systems_CarrierMoveKind.Juke, Systems_PlayerRole.RunningBack, new Systems_PlayerTraits(0f, 0f, 0.8f, 0f),
                0.2f, 1f, 50, -1f, 0.9f);
            Assert.That(juke.LateralImpulse.x, Is.LessThan(-2f));
            Assert.That(juke.TackleBreakBonus, Is.GreaterThan(0.2f));

            Systems_CarrierMoveEffect wetSlip = Systems_BallCarrierMoves.Execute(
                Systems_CarrierMoveKind.Juke, Systems_PlayerRole.RunningBack, default, 0.2f, 0.55f, 50, 1f, 0.05f);
            Assert.That(wetSlip.SlippedOnTurf, Is.True);
        }

        // --- #12-#15: Passing, Catching & Run-Pass Conflict ----------------------

        [Test]
        public void Realism12And13_TippedBallsSidelineFeetAndBangBangDislodge_BehaveAuthentically()
        {
            // #12: Tipped ball pops upward and remains live in flight.
            Systems_BallModel ball = new Systems_BallModel();
            ball.Throw(8, Vector2.zero, new Vector2(0f, 18f), Systems_PassKind.Forward, 4f);
            Systems_CatchContestResolver.ComputeTipDeflection(
                ball.Velocity, new Vector2(0.2f, 5f), new Vector2(0f, 4.5f),
                out Vector2 tipVel, out float popSpeed);
            ball.TipInFlight(new Vector2(0f, 4.5f), tipVel, popSpeed);

            Assert.That(ball.IsInFlight, Is.True);
            Assert.That(ball.IsTipped, Is.True);
            Assert.That(ball.TipCount, Is.EqualTo(1));
            Assert.That(ball.VerticalVelocity, Is.GreaterThan(3f));

            // #13a: Sideline two-feet check fails when sprinting outward right on the chalk.
            float nearChalk = Systems_FieldModel.HALF_WIDTH - 0.3f;
            Assert.That(
                Systems_CatchContestResolver.AreTwoFeetInBounds(
                    new Vector2(nearChalk, 10f), new Vector2(6f, 2f), default),
                Is.False);
            Assert.That(
                Systems_CatchContestResolver.AreTwoFeetInBounds(
                    new Vector2(nearChalk, 10f), new Vector2(-1f, 3f), new Systems_PlayerTraits(0f, 0f, 0.8f, 0f, 0f, 0.8f, 0f)),
                Is.True);

            // #13b: Bang-bang hit within 12-tick catch process jars pass incomplete; later hit does not.
            Assert.That(
                Systems_CatchContestResolver.IsJarredIncompleteDuringCatchProcess(4, 9.0f, default, default, 0.1f),
                Is.True);
            Assert.That(
                Systems_CatchContestResolver.IsJarredIncompleteDuringCatchProcess(20, 9.0f, default, default, 0.01f),
                Is.False);
        }

        [Test]
        public void Realism14_PlayActionBiteAndRpoReads_CreateAuthenticConflict()
        {
            Vector2 trueZone = new Vector2(0f, 10f);
            Vector2 lbPos = new Vector2(0f, 4.5f);
            Vector2 mesh = new Vector2(0f, -3f);

            Vector2 bitten = Systems_RunPassConflictSystem.ApplyPlayActionBite(
                trueZone, lbPos, mesh, liveTick: 10, isPlayActionFakeActive: true,
                Systems_PlayerRole.Linebacker, default);
            Assert.That(bitten.y, Is.LessThan(lbPos.y), "LB steps down toward play-action mesh");

            // Read-option: crashing edge -> QB keeps; flat/staying edge -> handoff.
            Assert.That(
                Systems_RunPassConflictSystem.ReadEdgeDefender(
                    new Vector2(0f, -5f), new Vector2(1.5f, -4.5f), new Vector2(4f, -1f), new Vector2(-4f, -3f)),
                Is.EqualTo(Systems_RpoDecision.QuarterbackKeep));
            Assert.That(
                Systems_RunPassConflictSystem.ReadEdgeDefender(
                    new Vector2(0f, -5f), new Vector2(1.5f, -4.5f), new Vector2(5f, -2f), Vector2.zero),
                Is.EqualTo(Systems_RpoDecision.HandOff));

            // RPO: stacked box / crashing overhang -> throw quick RPO.
            Assert.That(
                Systems_RunPassConflictSystem.ReadApexRpoDefender(
                    new Vector2(0f, 0f), new Vector2(10f, 1f), new Vector2(6f, 2f), new Vector2(-4f, -2f), 7),
                Is.EqualTo(Systems_RpoDecision.ThrowQuickRpo));
        }

        [Test]
        public void Realism15_RedZoneRouteCompressionAndBallPlacement_StayInsideEndZoneAndUseLeverage()
        {
            // From opponent's 5-yard line, Go/Post/Curl routes never target past end-zone back line.
            float fiveYardLine = Systems_FieldModel.ATTACKING_GOAL_LINE_Y - (5f * Systems_FieldModel.YARD);
            Vector2 start = new Vector2(10f, fiveYardLine - 0.8f);
            bool leg = false;

            Vector2 goTarget = Systems_RouteBook.TargetFor(
                Systems_Route.Go, start, fiveYardLine, start, ref leg, out _);
            Assert.That(goTarget.y, Is.LessThan(Systems_FieldModel.ATTACKING_BACK_LINE_Y),
                "routes never run out of the back of the end zone");

            // Ball placement chooses back-shoulder against over-the-top corner.
            Vector2 placed = Systems_BallPlacementPlanner.AdjustTargetSpot(
                new Vector2(12f, 15f), new Vector2(0f, 7f), new Vector2(12f, 22f),
                new Vector2(12.2f, 17f), hasDefender: true,
                out Systems_ThrowPlacementKind placement, out _);
            Assert.That(placement, Is.EqualTo(Systems_ThrowPlacementKind.BackShoulder));
            Assert.That(placed.y, Is.LessThan(22f));
        }

        // --- #16-#18: Special Teams & Rule Nuances -------------------------------

        [Test]
        public void Realism16_DynamicKickoff2025_EnforcesLandingZoneMovementFreezeAndOnsideRules()
        {
            Assert.That(Systems_DynamicKickoffRules.CanCoverageAndBlockersMove(false, false, false), Is.False);
            Assert.That(Systems_DynamicKickoffRules.CanCoverageAndBlockersMove(false, true, false), Is.True);
            Assert.That(Systems_DynamicKickoffRules.IsDeclaredOnsideLegal(2, -10), Is.False);
            Assert.That(Systems_DynamicKickoffRules.IsDeclaredOnsideLegal(4, -7), Is.True);

            // Short kick -> own 40; fly into end zone -> own 35; bounce into end zone -> own 20.
            float shortSpot;
            Assert.That(
                Systems_DynamicKickoffRules.ResolveKickoffLanding(new Vector2(0f, 10f), false, false, false, out shortSpot),
                Is.EqualTo(Systems_DynamicKickoffOutcome.ShortOfLandingZonePenaltyAt40));
            Assert.That(shortSpot, Is.EqualTo(40f));

            float flyTbSpot;
            Assert.That(
                Systems_DynamicKickoffRules.ResolveKickoffLanding(
                    new Vector2(0f, Systems_FieldModel.ATTACKING_GOAL_LINE_Y + 2f), false, false, false, out flyTbSpot),
                Is.EqualTo(Systems_DynamicKickoffOutcome.TouchbackAt35));
            Assert.That(flyTbSpot, Is.EqualTo(35f));

            float bounceTbSpot;
            Assert.That(
                Systems_DynamicKickoffRules.ResolveKickoffLanding(
                    new Vector2(0f, Systems_FieldModel.ATTACKING_GOAL_LINE_Y - (10f * Systems_FieldModel.YARD)),
                    false, true, false, out bounceTbSpot),
                Is.EqualTo(Systems_DynamicKickoffOutcome.TouchbackAt20));
            Assert.That(bounceTbSpot, Is.EqualTo(20f));
        }

        [Test]
        public void Realism17_SpecialTeamsOps_SimulatesLongSnapsCoffinCornerAndOblongBounce()
        {
            Systems_LongSnapResult clean = Systems_SpecialTeamsOperationSystem.EvaluateLongSnap(
                isPunt: true, default, wetness01: 0f, roll01: 0.95f);
            Systems_LongSnapResult muffed = Systems_SpecialTeamsOperationSystem.EvaluateLongSnap(
                isPunt: true, default, wetness01: 1f, roll01: 0.001f);

            Assert.That(clean.Quality, Is.EqualTo(Systems_SnapQuality.Clean));
            Assert.That(muffed.Quality, Is.EqualTo(Systems_SnapQuality.WildMuffed));
            Assert.That(muffed.CausesLooseBall, Is.True);

            Vector2 coffin = Systems_SpecialTeamsOperationSystem.ComputeCoffinCornerAim(
                new Vector2(0f, 10f), 1f, out float distYards);
            Assert.That(coffin.x, Is.GreaterThan(Systems_FieldModel.HALF_WIDTH - 4f));
            Assert.That(distYards, Is.LessThan(45f), "coffin-corner shortens distance to avoid touchback");

            Vector2 backspinBounce = Systems_SpecialTeamsOperationSystem.ComputeOblongBounceVelocity(
                new Vector2(0f, 10f), noseAngleRollNeg1To1: -1f, lateralRollNeg1To1: 0.5f, wetness01: 0f);
            Assert.That(backspinBounce.y, Is.LessThan(0f), "backspin oblong bounce checks backward");
        }

        [Test]
        public void Realism18_PenaltyExtensions_HandleFreePlaysTenSecondRunoffAndReplayReview()
        {
            Assert.That(
                Systems_PenaltyRulesExtension.EvaluateNeutralZoneFoul(true, false, false, true),
                Is.EqualTo(Systems_NeutralZoneCall.LiveFreePlayOffside));
            Assert.That(
                Systems_PenaltyRulesExtension.EvaluateNeutralZoneFoul(true, true, false, false),
                Is.EqualTo(Systems_NeutralZoneCall.DeadBallEncroachment));

            // Free play interception -> accept 5-yard penalty! Free play 35-yard TD -> decline!
            Systems_FreePlayResolution intFreePlay = Systems_PenaltyRulesExtension.ResolveFreePlayChoice(
                0f, 10f, Systems_PlayOutcome.Interception, 0f, turnoverOccurred: true);
            Systems_FreePlayResolution tdFreePlay = Systems_PenaltyRulesExtension.ResolveFreePlayChoice(
                0f, 10f, Systems_PlayOutcome.Touchdown, 45f, turnoverOccurred: false);
            Assert.That(intFreePlay.AcceptPenalty, Is.True);
            Assert.That(tdFreePlay.AcceptPenalty, Is.False);

            float runoff = Systems_PenaltyRulesExtension.ComputeTenSecondRunoffSeconds(
                quarter: 4, secondsRemaining: 10f, offensiveClockStoppingFoul: true,
                offenseTimeoutsRemaining: 0, defenseDeclinesRunoff: false);
            Assert.That(runoff, Is.GreaterThan(0f));

            Assert.That(
                Systems_PenaltyRulesExtension.IsIntentionalGroundingSafety(
                    new Vector2(0f, Systems_FieldModel.OWN_GOAL_LINE_Y - 2f)),
                Is.True);

            Systems_ReplayReviewResult review = Systems_PenaltyRulesExtension.EvaluateReplayReview(
                isScoringOrTurnover: true, insideTwoMinutes: false, coachHasChallengesAndTimeout: false,
                rulingErrorMarginMetres: 0.1f, overturnRoll01: 0.05f);
            Assert.That(review.Triggered, Is.True);
            Assert.That(review.Overturned, Is.True);
            Assert.That(review.ChargeTimeout, Is.False, "automatic booth review never costs a timeout");
        }

        // --- #19-#20: Coaching Chess & AI Adaptation -----------------------------

        [Test]
        public void Realism19_PreSnapChess_TracksPlayClockHardCountsAndAudibles()
        {
            Systems_PreSnapChessSystem chess = new Systems_PreSnapChessSystem();
            chess.ResetPlayClock(afterAdminStoppage: false, offenseSubstitutedLate: true);
            Assert.That(chess.CanSnapNow, Is.False, "late offensive substitution holds snap for defense matchup");

            chess.Tick(5.0f);
            Assert.That(chess.CanSnapNow, Is.True);
            Assert.That(chess.PlayClockRemaining, Is.EqualTo(35f).Within(1e-3f));

            Assert.That(
                chess.RunHardCount(0.5f, -0.5f, false, 0.05f),
                Is.EqualTo(Systems_HardCountOutcome.DefenseDrawnOffside));

            Systems_PlayCall checkedCall = Systems_PreSnapChessSystem.EvaluateLineAudible(
                Systems_PlayCall.HandoffHalfback, Systems_DefensiveFormation.ZeroBlitz, 8, 6f, out bool audibled);
            Assert.That(audibled, Is.True);
            Assert.That(checkedCall, Is.EqualTo(Systems_PlayCall.Pass));
        }

        [Test]
        public void Realism20_TacticalContextAdapter_AdaptsToWeatherMatchupsAndWritesBoundedSlice()
        {
            Systems_FieldConditions storm = new Systems_FieldConditions();
            storm.Set(new Vector2(10f, -10f), 1.0f, 0.8f); // strong crosswind + headwind + rain

            Systems_PlayTendencyMemory memory = new Systems_PlayTendencyMemory();
            memory.Record(Systems_PlayCall.HandoffHalfback, 5f, true);
            memory.Record(Systems_PlayCall.HandoffHalfback, 4f, true);

            Systems_TacticalAdaptationSnapshot stormSnap = Systems_TacticalContextAdapter.Capture(storm, null, memory);
            Systems_TacticalAdaptationSnapshot calmSnap = Systems_TacticalContextAdapter.Capture(
                new Systems_FieldConditions(), null, memory);

            float calmPass = Systems_TacticalContextAdapter.AdaptPassProbability(0.58f, in calmSnap);
            float stormPass = Systems_TacticalContextAdapter.AdaptPassProbability(0.58f, in stormSnap);

            Assert.That(stormPass, Is.LessThan(calmPass - 0.15f), "stormy crosswind/headwind + rain shifts offense toward run");
            Assert.That(stormSnap.PursuitCushionMultiplier, Is.GreaterThan(1.1f), "wet turf widens pursuit cushion");

            float[] ext = new float[Systems_TacticalContextAdapter.TACTICAL_EXTENSION_SIZE];
            Systems_TacticalContextAdapter.WriteTacticalExtension(ext, 0, in stormSnap);
            for (int i = 0; i < ext.Length; i++)
            {
                Assert.That(ext[i], Is.InRange(-1f, 1f), $"extension slot {i} out of [-1, 1]");
            }
        }
    }
}
