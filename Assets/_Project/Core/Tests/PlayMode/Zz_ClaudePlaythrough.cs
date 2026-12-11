using System.Collections;
using System.IO;
using System.Text;
using NUnit.Framework;
using PoFootball.Models;
using PoFootball.Systems;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UIElements;

namespace PoFootball.Tests
{
    /// <summary>
    /// TEMPORARY (Claude's hands-on playthrough; delete after use). Plays one QB
    /// challenge at 1x like a person: reads the cards for a moment, picks by down
    /// and distance, throws to the most open man, runs away from defenders, and
    /// screenshots the Game view at key moments.
    /// </summary>
    public sealed class Zz_ClaudePlaythrough
    {
        private const string OUT = "C:/Users/punko/AppData/Local/Temp/claude/s/208761182013/scratchpad/playthrough";
        private const string QB_BEST_KEY = "PoFootball.QbChallenge.ArcadeBest";

        private readonly StringBuilder _log = new StringBuilder();

        /// <summary>Real seconds per game second: 0.25 at 4x, so the bot's reading and reactions stay human-paced in game time.</summary>
        private float _pace = 1f;
        private int _shot;
        private System.Random _rng = new System.Random(7);

        [UnityTest]
        [Timeout(600000)]
        public IEnumerator PlayOneDrill()
        {
            Directory.CreateDirectory(OUT);
            int savedBest = PlayerPrefs.GetInt(QB_BEST_KEY, 0);
            bool hadBest = PlayerPrefs.HasKey(QB_BEST_KEY);

            yield return Systems_UiTestKit.LoadAndSettle(Views.Systems_SceneRouter.MENU_SCENE);

            Button button = Systems_UiTestKit.FindButton(
                Systems_UiTestKit.RootOf<Views.Systems_MenuView>(), "QB CHALLENGE");
            Systems_UiTestKit.Press(button);
            yield return Systems_UiTestKit.WaitForScene(Views.Systems_SceneRouter.GAME_SCENE);

            for (int drill = 1; drill <= DRILLS; drill++)
            {
                if (drill > 1)
                {
                    Views.Systems_SceneRouter.LoadGame(Systems_GameVariant.QbChallenge);
                    yield return new WaitForSecondsRealtime(1f);
                    yield return Systems_UiTestKit.WaitForScene(Views.Systems_SceneRouter.GAME_SCENE);
                    yield return new WaitForSecondsRealtime(1f);
                }

                Note($"=== DRILL {drill} ===");
                yield return PlayDrill(drill);
            }

            File.WriteAllText(Path.Combine(OUT, "playbyplay.txt"), _log.ToString());

            if (hadBest)
            {
                PlayerPrefs.SetInt(QB_BEST_KEY, savedBest);
            }
            else
            {
                PlayerPrefs.DeleteKey(QB_BEST_KEY);
            }

            PlayerPrefs.Save();
        }

        private const int DRILLS = 4;

        private IEnumerator PlayDrill(int drill)
        {

            var scope = Object.FindAnyObjectByType<Systems_GameLifetimeScope>();
            var c = scope.Container;
            var control = (Systems_HumanControlModel)c.Resolve(typeof(Systems_HumanControlModel));
            var game = (Systems_GameModel)c.Resolve(typeof(Systems_GameModel));
            var play = (Systems_PlayModel)c.Resolve(typeof(Systems_PlayModel));
            var registry = (Systems_PlayerRegistry)c.Resolve(typeof(Systems_PlayerRegistry));
            var score = (Systems_ChallengeScoreModel)c.Resolve(typeof(Systems_ChallengeScoreModel));
            var sim = (Systems_SimSpeedSystem)c.Resolve(typeof(Systems_SimSpeedSystem));
            sim.Cycle();
            sim.Cycle();
            _pace = 0.25f;

            float started = Time.realtimeSinceStartup;
            int downs = 0;
            int lastVersion = score.Version;

            while (game.Phase != Systems_GamePhase.Final && Time.realtimeSinceStartup - started < 400f)
            {
                bool awaiting = play.Phase == Systems_PlayPhase.PreSnap && control.IsAwaitingSnap
                    && control.HandCount > 0 && control.SelectedCard < 0;

                if (score.Version != lastVersion)
                {
                    lastVersion = score.Version;
                    Note($"   -> {score.LastLabel}   (total {score.Points}, streak x{score.Multiplier:0.#}, clock {game.SecondsRemaining:F0}s)");
                    yield return new WaitForSecondsRealtime(0.25f * _pace);
                }

                if (!awaiting)
                {
                    yield return null;
                    continue;
                }

                downs++;

                // A person reads the cards.
                yield return new WaitForSecondsRealtime((1.2f + (float)_rng.NextDouble() * 1.3f) * _pace);

                if (game.Phase == Systems_GamePhase.Final)
                {
                    break;
                }

                int card = Choose(control, game);
                Systems_PlayDesign picked = control.Hand[card];
                Note($"#{downs} {Ordinal(game.Down)} & {game.YardsToGo:F0} at own {(game.LineOfScrimmageY - Systems_FieldModel.OWN_GOAL_LINE_Y) / Systems_FieldModel.YARD:F0}, {game.SecondsRemaining:F0}s left: picked {picked.Name} ({picked.Call})");
                control.Pick(card);

                // One tap on the card snaps it now; the next tap is the drop.
                yield return new WaitForSecondsRealtime(0.2f * _pace);
                control.Click(new Vector2(0f, game.LineOfScrimmageY - 5f));

                yield return PlayTheDown(control, game, play, registry, picked, downs);
            }

            yield return new WaitForSecondsRealtime(1.5f);
            Systems_TeamStatLine home = ((Systems_BoxScore)c.Resolve(typeof(Systems_BoxScore))).Team(Systems_TeamId.Home);
            Note($"FINAL drill {drill}: {score.Points} PTS, {score.Plays} plays, {score.Touchdowns} TD, "
                + $"{score.FirstDowns} first downs, {score.Turnovers} turnovers, best streak n/a, "
                + $"passing {home.Completions}/{home.PassAttempts} for {home.PassingYards:F0}, rushing {home.Carries} for {home.RushingYards:F0}, "
                + $"yds/play {(score.Plays > 0 ? home.TotalYards / score.Plays : 0f):F1}. Phase {game.Phase}.");
            yield return Shot($"final_{drill}");
        }

        private int Choose(Systems_HumanControlModel control, Systems_GameModel game)
        {
            bool fourth = game.Down >= Systems_GameRules.DOWNS_PER_SERIES;

            if (fourth)
            {
                int kick = First(control, d => d.IsKick);

                if (kick >= 0 && game.YardsToGo > 3f)
                {
                    return kick;
                }
            }

            bool wantPass = game.YardsToGo >= 7f || _rng.NextDouble() < 0.55;
            int pick = First(control, d => !d.IsKick && d.IsPass == wantPass);
            return pick >= 0 ? pick : First(control, d => !d.IsKick) is int any && any >= 0 ? any : 0;
        }

        private static int First(Systems_HumanControlModel control, System.Predicate<Systems_PlayDesign> wanted)
        {
            for (int i = 0; i < control.HandCount; i++)
            {
                if (wanted(control.Hand[i]))
                {
                    return i;
                }
            }

            return -1;
        }

        private IEnumerator PlayTheDown(
            Systems_HumanControlModel control, Systems_GameModel game, Systems_PlayModel play,
            Systems_PlayerRegistry registry, Systems_PlayDesign picked, int downs)
        {
            float wait = Time.realtimeSinceStartup + 10f;

            while (play.Phase != Systems_PlayPhase.Live && game.Phase != Systems_GamePhase.Final
                && Time.realtimeSinceStartup < wait)
            {
                yield return null;
            }

            float snapped = Time.realtimeSinceStartup;
            bool acted = picked.IsKick;
            bool shotTaken = false;

            while (play.Phase == Systems_PlayPhase.Live && game.Phase != Systems_GamePhase.Final)
            {
                Systems_IPlayerHandle carrier = Carrier(registry);
                bool qbHasIt = carrier != null && carrier.Id == Systems_Formation.QUARTERBACK_SLOT_INDEX;
                float elapsed = Time.realtimeSinceStartup - snapped;

                if (!acted && qbHasIt && !picked.IsPass)
                {
                    int backSlot = Systems_Formation.HandoffSlotOf(picked.Call);
                    Systems_IPlayerHandle back = backSlot >= 0 ? registry.Get(backSlot) : null;

                    if (back != null)
                    {
                        control.Click(back.Position);
                    }

                    acted = true;
                }
                else if (!acted && qbHasIt && (elapsed >= 1.3f * _pace || NearestDefender(registry, carrier.Position) < 2.5f && elapsed > 0.5f * _pace))
                {
                    Systems_IPlayerHandle target = MostOpen(registry, carrier);

                    if (target != null)
                    {
                        // The phone control: one tap on the receiver.
                        control.Click(target.Position);
                        Note($"   threw to slot {target.Id} at {elapsed / _pace:F1}s (open by {NearestDefender(registry, target.Position):F1} m)");
                    }

                    acted = true;
                }
                else if (carrier != null && (acted || !qbHasIt))
                {
                    control.Click(RunSpot(registry, carrier));
                }

                if (!shotTaken && (downs == 2 || downs == 5) && elapsed > 1.0f)
                {
                    shotTaken = true;
                }

                yield return new WaitForSecondsRealtime(0.12f * _pace);
            }
        }

        private static Systems_IPlayerHandle Carrier(Systems_PlayerRegistry registry)
        {
            for (int slot = 0; slot < Systems_FormationBook.SLOTS_PER_SIDE; slot++)
            {
                Systems_IPlayerHandle p = registry.Get(slot);

                if (p != null && p.IsCarrier)
                {
                    return p;
                }
            }

            return null;
        }

        private static float NearestDefender(Systems_PlayerRegistry registry, Vector2 at)
        {
            float best = float.MaxValue;

            for (int slot = Systems_FormationBook.SLOTS_PER_SIDE; slot < 2 * Systems_FormationBook.SLOTS_PER_SIDE; slot++)
            {
                Systems_IPlayerHandle d = registry.Get(slot);

                if (d != null)
                {
                    best = Mathf.Min(best, Vector2.Distance(d.Position, at));
                }
            }

            return best;
        }

        private static Systems_IPlayerHandle MostOpen(Systems_PlayerRegistry registry, Systems_IPlayerHandle passer)
        {
            Systems_IPlayerHandle best = null;
            float bestScore = float.MinValue;

            for (int slot = 0; slot < Systems_FormationBook.SLOTS_PER_SIDE; slot++)
            {
                Systems_IPlayerHandle p = registry.Get(slot);

                if (p == null || p.IsCarrier || p.Role == Systems_PlayerRole.OffensiveLine)
                {
                    continue;
                }

                float depth = p.Position.y - passer.Position.y;

                // A double tap that starts on a back beside or behind him is a pitch (Systems_QbChallengeSystem.OnTap).
                if (depth <= Systems_SimConstants.LATERAL_LEVEL_TOLERANCE + 1f)
                {
                    continue;
                }

                float open = NearestDefender(registry, p.Position);
                float s = Mathf.Min(open, 6f) * 2f + Mathf.Clamp(depth, -2f, 18f) * 0.4f;

                if (s > bestScore)
                {
                    bestScore = s;
                    best = p;
                }
            }

            return best;
        }

        /// <summary>Forward, bent away from the nearest defender.</summary>
        private static Vector2 RunSpot(Systems_PlayerRegistry registry, Systems_IPlayerHandle carrier)
        {
            Vector2 pos = carrier.Position;
            Vector2 away = Vector2.zero;

            for (int slot = Systems_FormationBook.SLOTS_PER_SIDE; slot < 2 * Systems_FormationBook.SLOTS_PER_SIDE; slot++)
            {
                Systems_IPlayerHandle d = registry.Get(slot);

                if (d == null)
                {
                    continue;
                }

                Vector2 delta = pos - d.Position;
                float dist = delta.magnitude;

                if (dist < 6f && dist > 0.01f && d.Position.y > pos.y - 1f)
                {
                    away += new Vector2(delta.x, 0f).normalized * (6f - dist);
                }
            }

            float sideways = Mathf.Clamp(away.x, -6f, 6f);
            float x = Mathf.Clamp(pos.x + sideways, -Systems_FieldModel.HALF_WIDTH + 2f, Systems_FieldModel.HALF_WIDTH - 2f);
            return new Vector2(x, pos.y + 10f);
        }

        private IEnumerator Shot(string name)
        {
            _shot++;
            string path = Path.Combine(OUT, $"{_shot:D2}_{name}.png");
            ScreenCapture.CaptureScreenshot(path);
            yield return new WaitForSecondsRealtime(0.35f);
        }

        private void Note(string line)
        {
            _log.AppendLine(line);
            Debug.Log("[PLAYTHROUGH] " + line);
        }

        private static string Ordinal(int down)
        {
            return down == 1 ? "1st" : down == 2 ? "2nd" : down == 3 ? "3rd" : "4th";
        }
    }
}
