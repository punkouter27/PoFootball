using System;
using MessagePipe;
using NUnit.Framework;
using PoFootball.Models;
using PoFootball.Systems;
using UnityEngine;

namespace PoFootball.Tests
{
    /// <summary>
    /// The QB challenge as an arcade game: the arcade score's rules
    /// (Systems_ChallengeScoreModel), the phone controls, and the game flow
    /// under Systems_GameLength.Arcade — his ball first on his own 25, football's
    /// changes of possession after that, and a clock that runs only on his
    /// possession, with no dead-ball hold between the computer's own snaps.
    /// </summary>
    public sealed class Systems_ChallengeDrillTests
    {
        private sealed class StubPublisher<T> : IPublisher<T>
        {
            public int Count { get; private set; }

            public T Last { get; private set; }

            public void Publish(T message)
            {
                Count++;
                Last = message;
            }
        }

        private sealed class StubSubscriber<T> : ISubscriber<T>
        {
            private sealed class Unsubscriber : IDisposable
            {
                public void Dispose() { }
            }

            private IMessageHandler<T> _handler;

            public IDisposable Subscribe(
                IMessageHandler<T> handler, params MessageHandlerFilter<T>[] filters)
            {
                _handler = handler;
                return new Unsubscriber();
            }

            public void Emit(T message)
            {
                _handler?.Handle(message);
            }
        }

        private sealed class StubGate : Systems_ISnapGate
        {
            public bool IsOpen { get; set; }

            public bool IsHumanSnap => true;
        }

        private Systems_GameModel _game;
        private Systems_PlayModel _play;
        private StubSubscriber<Systems_PlayEndedMessage> _ended;
        private StubPublisher<Systems_DownResolvedMessage> _resolved;
        private StubPublisher<Systems_GameOverMessage> _gameOver;
        private StubGate _gate;
        private Systems_GameFlowSystem _flow;

        private static float OwnYard(float yardLine)
        {
            return Systems_FieldModel.OWN_GOAL_LINE_Y + (yardLine * Systems_FieldModel.YARD);
        }

        private static float DrillStartY => OwnYard(Systems_GameRules.DRILL_START_YARD_LINE);

        private void SetUp()
        {
            _game = new Systems_GameModel(Systems_GameLength.QbChallenge);
            _play = new Systems_PlayModel();
            _ended = new StubSubscriber<Systems_PlayEndedMessage>();
            _resolved = new StubPublisher<Systems_DownResolvedMessage>();
            _gameOver = new StubPublisher<Systems_GameOverMessage>();
            _gate = new StubGate();

            _flow = new Systems_GameFlowSystem(
                _game, _play, new Systems_SimHealthModel(), _ended, _resolved, _gameOver);
            _flow.UseSnapGate(_gate);
            _flow.Start();
        }

        private void TearDown()
        {
            _flow.Dispose();
        }

        /// <summary>The next snap set up and waiting, as the director leaves it before the hike.</summary>
        private void SetUpSnap()
        {
            Systems_PlaySituation situation = _flow.NextSituation();

            _play.BeginEpisode(
                situation.LineOfScrimmageY, situation.LineOfScrimmageY,
                situation.Down, situation.YardsToGo, situation.Kind, situation.OnsideKick);
        }

        private void EndPlayAt(float spotY, Systems_PlayOutcome outcome, Systems_PlayCall call = Systems_PlayCall.HandoffHalfback)
        {
            SetUpSnap();
            _play.Snap();

            bool turnover = outcome == Systems_PlayOutcome.Interception || outcome == Systems_PlayOutcome.FumbleLost;
            Systems_TeamSide side = turnover ? Systems_TeamSide.Defense : Systems_TeamSide.Offense;

            _ended.Emit(new Systems_PlayEndedMessage(
                outcome, call, new Vector2(0f, spotY), 0f, 100, false,
                _game.NextPlayKind, side, turnover, spotY, _play.FoulCount));
        }

        private void AssertFreshDrillDrive()
        {
            Assert.That(_game.Possession, Is.EqualTo(Systems_TeamId.Home));
            Assert.That(_game.NextPlayKind, Is.EqualTo(Systems_PlayKind.Scrimmage));
            Assert.That(_game.Down, Is.EqualTo(1));
            Assert.That(_game.LineOfScrimmageY, Is.EqualTo(DrillStartY).Within(0.05f));
        }

        // --- The flow --------------------------------------------------------------

        private void TheDrill_OpensWithHomesBallOnItsOwn25_NoKickoff()
        {
            AssertFreshDrillDrive();
            Assert.That(_game.SecondsRemaining, Is.EqualTo(Systems_GameLength.QB_CHALLENGE_SECONDS));
            Assert.That(_flow.DeadBallTicks, Is.EqualTo(Systems_GameRules.DRILL_DEAD_BALL_TICKS));
        }

        private void ATouchdown_IsFollowedByTheTry_AsInFootball()
        {
            EndPlayAt(Systems_FieldModel.ATTACKING_GOAL_LINE_Y, Systems_PlayOutcome.Touchdown);

            Assert.That(_resolved.Last.PlayResult, Is.EqualTo(Systems_DownResult.Touchdown));
            Assert.That(_game.NextPlayKind.IsTry(), Is.True);
            Assert.That(_flow.DeadBallTicks, Is.EqualTo(Systems_GameRules.DRILL_DEAD_BALL_TICKS),
                "his touchdown is held long enough to read");
        }

        private void AnInterception_GivesTheComputerTheBall_OffHisClock()
        {
            EndPlayAt(OwnYard(45f), Systems_PlayOutcome.Interception, Systems_PlayCall.Pass);

            Assert.That(_resolved.Last.PlayResult, Is.EqualTo(Systems_DownResult.Interception));
            Assert.That(_game.Possession, Is.EqualTo(Systems_TeamId.Away));

            // The computer's snap: no clock, and no hold after it.
            float before = _game.SecondsRemaining;
            SetUpSnap();

            for (int tick = 0; tick < 100; tick++)
            {
                _flow.FixedTick();
            }

            _play.Snap();

            for (int tick = 0; tick < 100; tick++)
            {
                _flow.FixedTick();
            }

            Assert.That(_game.SecondsRemaining, Is.EqualTo(before), "his clock ran on the computer's ball");

            _ended.Emit(new Systems_PlayEndedMessage(
                Systems_PlayOutcome.Tackle, Systems_PlayCall.HandoffHalfback,
                new Vector2(0f, _game.LineOfScrimmageY + 2f), 0f, 100, false,
                _game.NextPlayKind, Systems_TeamSide.Offense, false, 0f, _play.FoulCount));

            Assert.That(_game.Possession, Is.EqualTo(Systems_TeamId.Away));
            Assert.That(_flow.DeadBallTicks, Is.Zero, "the computer's drive does not stop between snaps");
        }

        private void AnOrdinaryGain_KeepsTheSeriesGoing()
        {
            EndPlayAt(DrillStartY + (4f * Systems_FieldModel.YARD), Systems_PlayOutcome.Tackle);

            Assert.That(_game.Possession, Is.EqualTo(Systems_TeamId.Home));
            Assert.That(_game.Down, Is.EqualTo(2));
            Assert.That(_game.YardsToGo, Is.EqualTo(6f).Within(0.1f));
        }

        private void TheClock_RunsWhileThePlayerPicks()
        {
            SetUpSnap();
            float before = _game.SecondsRemaining;

            for (int tick = 0; tick < 50; tick++)
            {
                _flow.FixedTick();
            }

            Assert.That(before - _game.SecondsRemaining, Is.EqualTo(1f).Within(0.001f));
        }

        private void ZeroWithTheSnapUnhiked_EndsTheGameThere()
        {
            SetUpSnap();
            _gate.IsOpen = false;

            int ticks = Mathf.CeilToInt(_game.SecondsRemaining / Systems_GameRules.SECONDS_PER_TICK) + 2;

            for (int tick = 0; tick < ticks; tick++)
            {
                _flow.FixedTick();
            }

            Assert.That(_game.Phase, Is.EqualTo(Systems_GamePhase.Final));
            Assert.That(_gameOver.Count, Is.EqualTo(1));
            Assert.That(_flow.HasNextPlay, Is.False);
        }

        private void ZeroAfterTheHike_PlaysTheSnapOut_ThenEnds()
        {
            SetUpSnap();
            _gate.IsOpen = true;

            int ticks = Mathf.CeilToInt(_game.SecondsRemaining / Systems_GameRules.SECONDS_PER_TICK) + 2;

            for (int tick = 0; tick < ticks; tick++)
            {
                _flow.FixedTick();
            }

            Assert.That(_game.Phase, Is.Not.EqualTo(Systems_GamePhase.Final), "the hiked snap is still owed");

            _play.Snap();
            _ended.Emit(new Systems_PlayEndedMessage(
                Systems_PlayOutcome.Touchdown, Systems_PlayCall.Pass,
                new Vector2(0f, Systems_FieldModel.ATTACKING_GOAL_LINE_Y), 0f, 100, false,
                _game.NextPlayKind, Systems_TeamSide.Offense, false, 0f, _play.FoulCount));

            Assert.That(_resolved.Last.PlayResult, Is.EqualTo(Systems_DownResult.Touchdown), "the last snap still counts");
            Assert.That(_game.Phase, Is.EqualTo(Systems_GamePhase.Final));
            Assert.That(_gameOver.Count, Is.EqualTo(1));
        }

        private void NoHuddle_IsChargedAtTheWhistle()
        {
            float before = _game.SecondsRemaining;

            EndPlayAt(DrillStartY + (3f * Systems_FieldModel.YARD), Systems_PlayOutcome.Tackle);

            Assert.That(_game.SecondsRemaining, Is.EqualTo(before));
            Assert.That(_resolved.Last.TimeoutCalled, Is.False);
        }

        // --- The arcade score ------------------------------------------------------

        private static void AYard_IsAPoint_AndAFirstDownTen()
        {
            Systems_ChallengeScoreModel score = new Systems_ChallengeScoreModel();

            score.Record(Systems_DownResult.NextDown, 3f);
            Assert.That(score.Points, Is.EqualTo(3));
            Assert.That(score.Streak, Is.Zero, "three yards is not a successful play");

            score.Record(Systems_DownResult.FirstDown, 7f);
            Assert.That(score.LastAward, Is.EqualTo(7 + Systems_ChallengeScoreModel.FIRST_DOWN_POINTS));
            Assert.That(score.FirstDowns, Is.EqualTo(1));
        }

        private static void AStreak_MultipliesTheNextPlays_UpToTheCap()
        {
            Systems_ChallengeScoreModel score = new Systems_ChallengeScoreModel();

            score.Record(Systems_DownResult.NextDown, 5f);
            Assert.That(score.LastAward, Is.EqualTo(5));
            Assert.That(score.Multiplier, Is.EqualTo(1.5f));

            score.Record(Systems_DownResult.NextDown, 6f);
            Assert.That(score.LastAward, Is.EqualTo(9), "6 yards at x1.5");

            for (int play = 0; play < 10; play++)
            {
                score.Record(Systems_DownResult.NextDown, 5f);
            }

            Assert.That(score.Multiplier, Is.EqualTo(Systems_ChallengeScoreModel.MAX_MULTIPLIER));

            score.Record(Systems_DownResult.NextDown, 0f);
            Assert.That(score.Streak, Is.Zero);
            Assert.That(score.Multiplier, Is.EqualTo(1f));
        }

        private static void ATouchdownAndABigPlay_PayTheirBonuses()
        {
            Systems_ChallengeScoreModel score = new Systems_ChallengeScoreModel();

            score.Record(Systems_DownResult.Touchdown, 30f);

            Assert.That(score.LastAward, Is.EqualTo(
                30 + Systems_ChallengeScoreModel.BIG_PLAY_POINTS + Systems_ChallengeScoreModel.TOUCHDOWN_POINTS));
            Assert.That(score.Touchdowns, Is.EqualTo(1));
            StringAssert.Contains("TOUCHDOWN", score.LastLabel);
        }

        private static void ATurnover_CostsPoints_NeverBelowZero_AndAFlagNothing()
        {
            Systems_ChallengeScoreModel score = new Systems_ChallengeScoreModel();

            score.Record(Systems_DownResult.NextDown, 10f);
            score.Record(Systems_DownResult.Interception, 0f);
            Assert.That(score.Points, Is.Zero);
            Assert.That(score.LastAward, Is.EqualTo(-10));
            Assert.That(score.Turnovers, Is.EqualTo(1));

            int version = score.Version;
            score.Record(Systems_DownResult.Penalty, 15f);
            Assert.That(score.Points, Is.Zero);
            Assert.That(score.Version, Is.EqualTo(version));
        }

        // --- The phone controls -----------------------------------------------------

        private static void AHeldFinger_IsADragOnlyPastTheSlop_AndEndsOnRelease()
        {
            Systems_HumanControlModel control = new Systems_HumanControlModel(true);

            control.Tap(Vector2.zero, 10f);
            control.Drag(new Vector2(0.5f, 0f));
            Assert.That(control.TakeDrag(out _), Is.False, "a wobble under the slop is still a tap");

            control.Drag(new Vector2(0f, Systems_HumanControlModel.DRAG_START_METRES + 0.5f));
            Assert.That(control.TakeDrag(out Vector2 dragged), Is.True);
            Assert.That(dragged.y, Is.EqualTo(Systems_HumanControlModel.DRAG_START_METRES + 0.5f));

            // Once dragging, every move counts, even back near the start.
            control.Drag(new Vector2(0.2f, 0f));
            Assert.That(control.TakeDrag(out _), Is.True);

            control.Release();
            control.Drag(new Vector2(0f, 9f));
            Assert.That(control.TakeDrag(out _), Is.False, "a lifted finger drags nothing");

            // A drag is never half of a double tap.
            control.Tap(Vector2.zero, 20f);
            control.Drag(new Vector2(0f, 3f));
            control.Release();
            control.TakeClick();
            control.Tap(Vector2.zero, 20.1f);
            Assert.That(control.TakeDoubleTap(), Is.False);
        }

        private static void APickSix_IsATurnover_NotHisTouchdown()
        {
            Systems_ChallengeScoreModel score = new Systems_ChallengeScoreModel();
            score.Record(Systems_DownResult.NextDown, 30f);

            // What Systems_QbChallengeSystem.OnResolved books a defensive score on his snap as.
            score.Record(Systems_DownResult.Interception, 0f);

            Assert.That(score.Touchdowns, Is.Zero);
            Assert.That(score.Turnovers, Is.EqualTo(1));
            Assert.That(score.LastAward, Is.EqualTo(-Systems_ChallengeScoreModel.TURNOVER_POINTS));
        }

        private void RunCase(Action body)
        {
            SetUp();

            try
            {
                body();
            }
            finally
            {
                TearDown();
            }
        }

        [Test]
        public void Systems_ChallengeDrill_Flow()
        {
            RunCase(TheDrill_OpensWithHomesBallOnItsOwn25_NoKickoff);
            RunCase(ATouchdown_IsFollowedByTheTry_AsInFootball);
            RunCase(AnInterception_GivesTheComputerTheBall_OffHisClock);
            RunCase(AnOrdinaryGain_KeepsTheSeriesGoing);
            RunCase(TheClock_RunsWhileThePlayerPicks);
            RunCase(ZeroWithTheSnapUnhiked_EndsTheGameThere);
            RunCase(ZeroAfterTheHike_PlaysTheSnapOut_ThenEnds);
            RunCase(NoHuddle_IsChargedAtTheWhistle);
        }

        [Test]
        public void Systems_ChallengeDrill_Score()
        {
            AYard_IsAPoint_AndAFirstDownTen();
            AStreak_MultipliesTheNextPlays_UpToTheCap();
            ATouchdownAndABigPlay_PayTheirBonuses();
            ATurnover_CostsPoints_NeverBelowZero_AndAFlagNothing();
            APickSix_IsATurnover_NotHisTouchdown();
        }

        [Test]
        public void Systems_ChallengeDrill_PhoneControls()
        {
            AHeldFinger_IsADragOnlyPastTheSlop_AndEndsOnRelease();
        }
    }
}
