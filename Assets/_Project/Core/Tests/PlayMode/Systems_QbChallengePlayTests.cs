using System.Collections;
using System.Collections.Generic;
using NUnit.Framework;
using PoFootball.Models;
using PoFootball.Systems;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UIElements;

namespace PoFootball.Tests
{
    /// <summary>
    /// The QB challenge played the way a person plays it: QB CHALLENGE pressed on
    /// the menu, a card picked and the field tapped on every one of his downs, the
    /// ball handed off, thrown or run, until the three minutes are up.
    ///
    /// The taps go into Systems_HumanControlModel, which is where the HUD's
    /// pointer handler puts them (Systems_HudView.HumanPointer); only the pointer
    /// device itself is stood in for.
    ///
    /// Written after a manual play-through found what no EditMode test could: with
    /// the promoted brains loaded, the quarterback ignored every tap (the human's
    /// commands were only ever written from Heuristic, which ML-Agents does not
    /// call for an agent with a model), and on fourth down the brain latched a
    /// punt before he had picked a card.
    /// </summary>
    public sealed class Systems_QbChallengePlayTests
    {
        private const string QB_BEST_KEY = "PoFootball.QbChallenge.ArcadeBest";

        /// <summary>Real seconds a whole challenge may take at the 4x it is run at.</summary>
        private const float GAME_DEADLINE_SECONDS = 240f;

        /// <summary>Real seconds after the snap before a pass call throws.</summary>
        private const float THROW_AFTER_SECONDS = 0.35f;

        /// <summary>His downs the steering test may use before calling it unjudgeable.</summary>
        private const int STEER_ATTEMPTS = 3;

        private bool _hadBest;
        private int _savedBest;

        [SetUp]
        public void SetUp()
        {
            // A test run must not be the player's high score, nor be beaten by it.
            _hadBest = PlayerPrefs.HasKey(QB_BEST_KEY);
            _savedBest = PlayerPrefs.GetInt(QB_BEST_KEY, 0);
            PlayerPrefs.DeleteKey(QB_BEST_KEY);
        }

        [TearDown]
        public void TearDown()
        {
            Time.timeScale = 1f;

            if (_hadBest)
            {
                PlayerPrefs.SetInt(QB_BEST_KEY, _savedBest);
            }
            else
            {
                PlayerPrefs.DeleteKey(QB_BEST_KEY);
            }

            PlayerPrefs.Save();
        }

        [UnityTest]
        [Timeout(300000)]
        public IEnumerator Tap_SteersTheQuarterback_WhateverDecidesForTheOthers()
        {
            yield return StartFromTheMenu();

            Harness harness = Harness.Resolve();

            // A down can die under him before the run can be judged — a sack in
            // the first second — so up to three of his downs are tried.
            for (int attempt = 0; attempt < STEER_ATTEMPTS; attempt++)
            {
                yield return WaitForHumanSnap(harness, 90f);

                // A pass card: on a run card the quarterback hands off by himself
                // (RunCard_HandsOffWithoutATap) and is no longer the man steered.
                harness.Control.Pick(FirstCard(harness.Control, design => design.IsPass && !design.IsKick));
                yield return new WaitForFixedUpdate();
                yield return new WaitForFixedUpdate();
                harness.Control.Click(new Vector2(0f, harness.Game.LineOfScrimmageY - 5f));

                yield return WaitUntilRealtime(
                    () => harness.Play.Phase == Systems_PlayPhase.Live && harness.HumanCarrier() != null, 10f);

                Systems_IPlayerHandle quarterback = harness.HumanCarrier();
                Assert.That(quarterback, Is.Not.Null, "the human's snap never went live with a carrier");
                Assert.That(quarterback.Id, Is.EqualTo(Systems_Formation.QUARTERBACK_SLOT_INDEX));

                // Straight sideways, well clear of the line: nowhere a brain's own
                // dropback goes.
                Vector2 start = quarterback.Position;
                Vector2 target = start + new Vector2(start.x > 0f ? -8f : 8f, 0f);
                harness.Control.Click(target);

                // From a standstill he has to turn and accelerate: measured, about
                // 6 m of the 8 in 2.6 s. Half of it in three seconds is a man
                // running there.
                float before = Vector2.Distance(start, target);
                float settle = Time.time + 3f;

                yield return new WaitUntil(
                    () => Time.time >= settle || Vector2.Distance(quarterback.Position, target) < before * 0.5f
                        || harness.Play.Phase != Systems_PlayPhase.Live);

                float after = Vector2.Distance(quarterback.Position, target);

                if (after >= before * 0.5f && harness.Play.Phase != Systems_PlayPhase.Live)
                {
                    continue;
                }

                Assert.That(after, Is.LessThan(before * 0.5f),
                    $"the quarterback did not run to the tapped spot ({before:F1} m away, then {after:F1} m)");
                yield break;
            }

            Assert.Inconclusive($"every one of {STEER_ATTEMPTS} downs ended before the run could be judged");
        }

        [UnityTest]
        [Timeout(300000)]
        public IEnumerator RunCard_HandsOffWithoutATap()
        {
            yield return StartFromTheMenu();

            Harness harness = Harness.Resolve();

            // A sack or a fumble at the mesh can end a down before the exchange,
            // and a hand need not hold a handoff card: up to three downs are tried.
            for (int attempt = 0; attempt < STEER_ATTEMPTS; attempt++)
            {
                yield return WaitForHumanSnap(harness, 90f);

                int card = FirstCard(harness.Control,
                    design => !design.IsKick && Systems_Formation.HandoffSlotOf(design.Call) >= 0);

                if (card < 0)
                {
                    card = FirstCard(harness.Control, design => !design.IsKick);
                    harness.Control.Pick(card);
                    yield return new WaitForFixedUpdate();
                    harness.Control.Click(new Vector2(0f, harness.Game.LineOfScrimmageY - 5f));
                    yield return WaitUntilRealtime(() => harness.Play.Phase != Systems_PlayPhase.PreSnap, 10f);
                    continue;
                }

                int back = Systems_Formation.HandoffSlotOf(harness.Control.Hand[card].Call);
                harness.Control.Pick(card);
                yield return new WaitForFixedUpdate();
                yield return new WaitForFixedUpdate();

                // The hike, and then nothing: no tap on the back.
                harness.Control.Click(new Vector2(0f, harness.Game.LineOfScrimmageY - 5f));

                yield return WaitUntilRealtime(
                    () => harness.Play.Phase == Systems_PlayPhase.Live, 10f);
                yield return WaitUntilRealtime(
                    () => harness.Play.Phase != Systems_PlayPhase.Live
                        || (harness.HumanCarrier() != null && harness.HumanCarrier().Id == back), 6f);

                Systems_IPlayerHandle carrier = harness.HumanCarrier();

                if (carrier == null && harness.Play.Phase != Systems_PlayPhase.Live)
                {
                    continue;
                }

                Assert.That(carrier, Is.Not.Null, "nobody of his had the ball on his live snap");
                Assert.That(carrier.Id, Is.EqualTo(back),
                    $"the run card's back (slot {back}) never got the handoff; slot {carrier.Id} had it");
                yield break;
            }

            Assert.Inconclusive($"every one of {STEER_ATTEMPTS} downs ended before the handoff could be judged");
        }

        [UnityTest]
        [Timeout(300000)]
        public IEnumerator FromTheMenu_PlaysTheTwoMinuteDrillToTheFinalWhistle()
        {
            yield return StartFromTheMenu();

            Harness harness = Harness.Resolve();
            var sim = (Systems_SimSpeedSystem)harness.Resolve(typeof(Systems_SimSpeedSystem));

            // 4x for his downs; the computer's run at FAST_FORWARD_SCALE.
            sim.Cycle();
            sim.Cycle();

            int humanDowns = 0;
            int handoffs = 0;
            int kickLatchedBeforePick = 0;
            float deadline = Time.realtimeSinceStartup + GAME_DEADLINE_SECONDS;

            while (harness.Game.Phase != Systems_GamePhase.Final && Time.realtimeSinceStartup < deadline)
            {
                if (!IsAwaitingPick(harness))
                {
                    yield return null;
                    continue;
                }

                humanDowns++;

                if (harness.Play.CallIsLatched)
                {
                    kickLatchedBeforePick++;
                }

                bool fourthDown = harness.Play.Down >= Systems_GameRules.DOWNS_PER_SERIES;
                int card = fourthDown
                    ? FirstCard(harness.Control, design => design.IsKick)
                    : FirstCard(harness.Control, design => !design.IsKick);

                if (card < 0)
                {
                    card = 0;
                }

                Systems_PlayDesign picked = harness.Control.Hand[card];
                harness.Control.Pick(card);

                yield return new WaitUntil(() => harness.Control.SelectedCard >= 0 || !IsAwaitingPick(harness));
                harness.Control.Click(new Vector2(0f, harness.Game.LineOfScrimmageY - 5f));

                yield return PlayTheDown(harness, picked, () => handoffs++);
            }

            Assert.That(harness.Game.Phase, Is.EqualTo(Systems_GamePhase.Final),
                $"no final whistle within {GAME_DEADLINE_SECONDS} s "
                + $"({harness.Game.SecondsRemaining:F0} s left on the clock)");
            Assert.That(humanDowns, Is.GreaterThan(2), "the human barely got the ball");
            Assert.That(kickLatchedBeforePick, Is.Zero,
                "a kick was called on the human's down before he picked a card");

            Systems_TeamStatLine home =
                ((Systems_BoxScore)harness.Resolve(typeof(Systems_BoxScore))).Team(Systems_QbChallengeSystem.HUMAN_TEAM);

            Assert.That(home.TotalYards, Is.EqualTo(home.RushingYards + home.PassingYards).Within(0.01f),
                "the box score's yards do not add up");

            if (handoffs > 0)
            {
                Assert.That(home.Carries, Is.GreaterThan(0),
                    $"{handoffs} handoffs were made and none was booked as a carry");
            }

            yield return null;
            yield return null;

            int arcade = ((Systems_ChallengeScoreModel)harness.Resolve(typeof(Systems_ChallengeScoreModel))).Points;

            Assert.That(FinalHeadline(), Does.StartWith($"{arcade} PTS"), "no QB challenge result on the final card");
            // Zero is never written (only a score above the best is), so it reads as the default.
            Assert.That(PlayerPrefs.GetInt(QB_BEST_KEY, 0), Is.EqualTo(arcade),
                "the arcade score was not recorded as the best");
        }

        /// <summary>
        /// One down of his, as a person plays it: a run card hands off to the back
        /// its call names, a pass card throws to the deepest eligible man, and
        /// whoever has the ball then runs for the far goal.
        /// </summary>
        private static IEnumerator PlayTheDown(Harness harness, Systems_PlayDesign picked, System.Action onHandoff)
        {
            yield return WaitUntilRealtime(
                () => harness.Play.Phase == Systems_PlayPhase.Live || harness.Game.Phase == Systems_GamePhase.Final, 10f);

            float snapped = Time.realtimeSinceStartup;
            bool acted = picked.IsKick;
            float direction = harness.Game.FirstDownMarkerY >= harness.Game.LineOfScrimmageY ? 1f : -1f;

            while (harness.Play.Phase == Systems_PlayPhase.Live && harness.Game.Phase != Systems_GamePhase.Final)
            {
                Systems_IPlayerHandle carrier = harness.HumanCarrier();
                bool quarterbackHasIt = carrier != null && carrier.Id == Systems_Formation.QUARTERBACK_SLOT_INDEX;

                if (!acted && quarterbackHasIt && !picked.IsPass)
                {
                    // A keeper has no back to hand to (HandoffSlotOf is -1): he runs it.
                    int backSlot = Systems_Formation.HandoffSlotOf(picked.Call);
                    Systems_IPlayerHandle back = backSlot >= 0 ? harness.Registry.Get(backSlot) : null;

                    if (back != null)
                    {
                        harness.Control.Click(back.Position);
                        onHandoff();
                    }

                    acted = true;
                }
                else if (!acted && quarterbackHasIt
                    && Time.realtimeSinceStartup - snapped >= THROW_AFTER_SECONDS)
                {
                    Systems_IPlayerHandle receiver = harness.DeepestReceiver(carrier, direction);

                    if (receiver != null)
                    {
                        harness.Control.DoubleTap(receiver.Position + new Vector2(0f, direction * 2f));
                    }

                    acted = true;
                }
                else if (carrier != null && (acted || !quarterbackHasIt))
                {
                    harness.Control.Click(carrier.Position + new Vector2(0f, direction * 10f));
                }

                yield return new WaitForSecondsRealtime(0.1f);
            }
        }

        private static IEnumerator StartFromTheMenu()
        {
            yield return Systems_UiTestKit.LoadAndSettle(Views.Systems_SceneRouter.MENU_SCENE);

            Button button = Systems_UiTestKit.FindButton(
                Systems_UiTestKit.RootOf<Views.Systems_MenuView>(), "QB CHALLENGE");
            Systems_UiTestKit.Press(button);

            yield return Systems_UiTestKit.WaitForScene(Views.Systems_SceneRouter.GAME_SCENE);
        }

        private static IEnumerator WaitForHumanSnap(Harness harness, float seconds)
        {
            yield return WaitUntilRealtime(() => IsAwaitingPick(harness), seconds);
            Assert.That(IsAwaitingPick(harness), Is.True, "the human was never dealt a hand");
        }

        private static bool IsAwaitingPick(Harness harness)
        {
            return harness.Play.Phase == Systems_PlayPhase.PreSnap
                && harness.Control.IsAwaitingSnap
                && harness.Control.HandCount > 0
                && harness.Control.SelectedCard < 0;
        }

        private static IEnumerator WaitUntilRealtime(System.Func<bool> condition, float seconds)
        {
            float deadline = Time.realtimeSinceStartup + seconds;

            while (!condition() && Time.realtimeSinceStartup < deadline)
            {
                yield return null;
            }
        }

        private static int FirstCard(Systems_HumanControlModel control, System.Predicate<Systems_PlayDesign> wanted)
        {
            for (int cardIndex = 0; cardIndex < control.HandCount; cardIndex++)
            {
                if (wanted(control.Hand[cardIndex]))
                {
                    return cardIndex;
                }
            }

            return -1;
        }

        private static string FinalHeadline()
        {
            List<Label> labels = Systems_UiTestKit.RootOf<Views.Systems_HudView>().Query<Label>().ToList();

            for (int labelIndex = 0; labelIndex < labels.Count; labelIndex++)
            {
                string text = labels[labelIndex].text;

                if (text != null && text.Contains(" PTS · "))
                {
                    return text;
                }
            }

            return string.Empty;
        }

        /// <summary>The game scope's models, resolved once per test.</summary>
        private sealed class Harness
        {
            private VContainer.IObjectResolver _container;

            public Systems_HumanControlModel Control { get; private set; }

            public Systems_GameModel Game { get; private set; }

            public Systems_PlayModel Play { get; private set; }

            public Systems_PlayerRegistry Registry { get; private set; }

            public static Harness Resolve()
            {
                Systems_GameLifetimeScope scope = Object.FindAnyObjectByType<Systems_GameLifetimeScope>();
                Assert.That(scope, Is.Not.Null, "no game scope after QB CHALLENGE");

                var harness = new Harness { _container = scope.Container };
                harness.Control = (Systems_HumanControlModel)harness.Resolve(typeof(Systems_HumanControlModel));
                harness.Game = (Systems_GameModel)harness.Resolve(typeof(Systems_GameModel));
                harness.Play = (Systems_PlayModel)harness.Resolve(typeof(Systems_PlayModel));
                harness.Registry = (Systems_PlayerRegistry)harness.Resolve(typeof(Systems_PlayerRegistry));

                Assert.That(harness.Control.IsEnabled, Is.True, "QB CHALLENGE loaded a game with no human");
                Assert.That(harness.Game.Length.Periods, Is.EqualTo(1), "QB CHALLENGE loaded a full-length game");
                return harness;
            }

            public object Resolve(System.Type type)
            {
                return _container.Resolve(type);
            }

            public Systems_IPlayerHandle HumanCarrier()
            {
                for (int slot = 0; slot < Systems_FormationBook.SLOTS_PER_SIDE; slot++)
                {
                    Systems_IPlayerHandle player = Registry.Get(slot);

                    if (player != null && player.IsCarrier)
                    {
                        return player;
                    }
                }

                return null;
            }

            public Systems_IPlayerHandle DeepestReceiver(Systems_IPlayerHandle passer, float direction)
            {
                Systems_IPlayerHandle best = null;
                float bestDepth = float.MinValue;

                for (int slot = 0; slot < Systems_FormationBook.SLOTS_PER_SIDE; slot++)
                {
                    Systems_IPlayerHandle player = Registry.Get(slot);

                    if (player == null || player.IsCarrier || player.Role == Systems_PlayerRole.OffensiveLine)
                    {
                        continue;
                    }

                    float depth = (player.Position.y - passer.Position.y) * direction;

                    if (depth > bestDepth)
                    {
                        bestDepth = depth;
                        best = player;
                    }
                }

                return best;
            }
        }
    }
}
