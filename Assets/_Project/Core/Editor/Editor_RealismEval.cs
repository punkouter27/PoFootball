using System;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using PoFootball.Agents;
using PoFootball.Systems;
using PoFootball.Views;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace PoFootball.EditorTools
{
    /// <summary>
    /// Plays four full games of SCN_GAME at 8x and writes their REALISM lines to
    /// results/realism/realism-&lt;stamp&gt;.json, for
    /// `Tools/promote_brain.py --check-realism` to judge.
    ///
    /// WHY THIS EXISTS. CLAUDE.md makes the REALISM line the only test of whether
    /// the simulation is football, and says single games are too noisy to judge
    /// (4.48 to 7.37 yards a play on one config). Collecting three by hand meant
    /// watching three games and copying numbers out of the console. A promoted brain
    /// is exactly when that measurement matters most and is most likely to be
    /// skipped, so the promotion gate now asks for this file.
    ///
    /// HEADLESS AS WELL. `Unity.exe -batchmode -projectPath . -executeMethod
    /// PoFootball.EditorTools.Editor_RealismEval.RunBatch` (no -quit) plays the same
    /// four games and exits 0, or 1 if a game never reached the whistle. Batch mode
    /// turns the presentation off through Systems_PresentationBudget, which changes
    /// nothing a policy sees.
    ///
    /// THE SAME FOUR SEEDS EVERY RUN. The games go through
    /// Systems_SceneRouter.ReplayGame, the route SAME GAME takes, on
    /// <see cref="SEEDS"/> — so each starts with a fresh container and two runs of
    /// this tool on the same code produce the same four games. It used to draw a
    /// fresh seed per game, and CLAUDE.md's own measurements put one config's
    /// single games anywhere from 4.5 to 13 yards a play: two runs could disagree
    /// by more than any change being judged. "Judge balance on fixed seeds" is
    /// now what this does rather than something to remember.
    /// Fixed delta time is untouched: 8x is Editor_SimSpeed's measurement mode.
    /// State lives in SessionState because entering play mode may reload the domain.
    /// </summary>
    [InitializeOnLoad]
    internal static class Editor_RealismEval
    {
        private const string GAME_SCENE_PATH = "Assets/_Project/Scenes/SCN_GAME.unity";
        /// <summary>The games, in order. Four, as CLAUDE.md's fixed-seed comparisons use.</summary>
        private static readonly uint[] SEEDS = { 1u, 2u, 3u, 4u };

        private static int GAMES => SEEDS.Length;
        private const float SIM_SPEED = 8f;

        /// <summary>
        /// Real seconds one game may take before the run is abandoned. A game is about
        /// 100 s at 8x; ten times that means it is not going to finish.
        /// </summary>
        private const double GAME_TIMEOUT_SECONDS = 1000.0;

        private const string KEY_REMAINING = "PoFootball.Realism.Remaining";
        private const string KEY_RESULTS = "PoFootball.Realism.Results";
        private const string KEY_BATCH = "PoFootball.Realism.Batch";
        private const string KEY_GAME_STARTED = "PoFootball.Realism.GameStarted";
        private const string KEY_EXIT_CODE = "PoFootball.Realism.ExitCode";
        private const string KEY_SEEDED = "PoFootball.Realism.Seeded";

        /// <summary>
        /// What the brains under test are, for the report: set by
        /// Editor_CheckpointRealism to "run@step", absent for the promoted table.
        /// </summary>
        internal const string KEY_BRAIN_LABEL = "PoFootball.Realism.BrainLabel";

        /// <summary>Must match the Debug.Log in Systems_GameFlowSystem's final whistle.</summary>
        private static readonly Regex RealismLine = new Regex(
            @"\[PoFootball\] REALISM\s+yards/play (-?[\d.]+) \| 4th downs faced (\d+) "
            + @"\| TD/drive ([\d.]+) \| scrimmage plays (\d+)"
            + @"(?: \| rush yd/carry (-?[\d.]+|n/a) \| first downs (\d+) \| completion ([\d.]+|n/a))?");

        /// <summary>
        /// Revision 19's second line, logged just BEFORE the one above: held until
        /// that one arrives and then filed with it.
        /// </summary>
        private static readonly Regex RealismLine2 = new Regex(
            @"\[PoFootball\] REALISM2 sack rate ([\d.]+|n/a) \| int rate ([\d.]+|n/a) "
            + @"\| 3rd down ([\d.]+|n/a) \| explosive ([\d.]+|n/a) \| flags/play ([\d.]+|n/a) "
            + @"\| turnovers/drive ([\d.]+|n/a) \| net punt (-?[\d.]+|n/a) \| fg ([\d.]+|n/a)");

        private const string KEY_PENDING_LINE2 = "PoFootball.Realism.PendingLine2";

        /// <summary>The JSON keys of RealismLine2's groups, in order.</summary>
        private static readonly string[] Line2Keys =
        {
            "sack_rate", "interception_rate", "third_down_rate", "explosive_rate",
            "penalties_per_play", "turnovers_per_drive", "net_punt_yards", "field_goal_rate",
        };

        static Editor_RealismEval()
        {
            EditorApplication.playModeStateChanged += OnPlayModeChanged;
            SceneManager.sceneLoaded += OnSceneLoaded;
            EditorApplication.update += WatchTimeout;

            // Re-attached after every domain reload, including the one entering play
            // mode can cause, because the handler list does not survive it.
            if (IsRunning)
            {
                Application.logMessageReceived += OnLog;
            }
        }

        private static bool IsRunning => SessionState.GetInt(KEY_REMAINING, 0) > 0;

        [MenuItem("Tools/PoFootball/Evaluate Realism (4 fixed seeds)")]
        private static void RunFromMenu()
        {
            Begin(false);
        }

        /// <summary>Entry point for -executeMethod. Leaves the Editor running; it exits when done.</summary>
        public static void RunBatch()
        {
            Begin(true);
        }

        /// <summary>
        /// The Editor that is already open, driven by Tools/checkpoint_realism.py
        /// --in-editor (through Editor_CheckpointRealism.RunInEditor): no save
        /// prompt, because nobody is there to answer it, and the Editor stays open
        /// when the four games are done.
        /// </summary>
        internal static void RunUnattended()
        {
            Begin(false, false);
        }

        private static void Begin(bool batch, bool askToSave = true)
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                Debug.LogError("[PoFootball] Evaluate Realism: leave play mode first.");
                return;
            }

            if (!batch && askToSave && !EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
            {
                return;
            }

            SessionState.SetInt(KEY_REMAINING, GAMES);
            SessionState.SetString(KEY_RESULTS, string.Empty);
            SessionState.SetBool(KEY_BATCH, batch);
            SessionState.SetInt(KEY_EXIT_CODE, 0);
            SessionState.SetBool(KEY_SEEDED, false);
            MarkGameStarted();

            EditorSceneManager.OpenScene(GAME_SCENE_PATH);

            Application.logMessageReceived -= OnLog;
            Application.logMessageReceived += OnLog;

            Debug.Log($"[PoFootball] Evaluate Realism: playing {GAMES} games at {SIM_SPEED:F0}x.");
            EditorApplication.EnterPlaymode();
        }

        private static void OnPlayModeChanged(PlayModeStateChange change)
        {
            if (change == PlayModeStateChange.EnteredPlayMode && IsRunning)
            {
                // After Editor_SimSpeed, which applies its own setting on the same event.
                EditorApplication.delayCall += ApplySimSpeed;

                // The scene that play mode opened is on whatever seed it drew; the
                // first measured game is the reload onto SEEDS[0].
                if (!SessionState.GetBool(KEY_SEEDED, false))
                {
                    SessionState.SetBool(KEY_SEEDED, true);
                    EditorApplication.delayCall += LoadNextSeededGame;
                }

                return;
            }

            if (change == PlayModeStateChange.ExitingPlayMode && IsRunning)
            {
                Debug.LogWarning("[PoFootball] Evaluate Realism abandoned: play mode was exited.");
                SessionState.SetInt(KEY_EXIT_CODE, 1);
                Clear();
                return;
            }

            if (change == PlayModeStateChange.EnteredEditMode && SessionState.GetBool(KEY_BATCH, false))
            {
                SessionState.SetBool(KEY_BATCH, false);
                EditorApplication.Exit(SessionState.GetInt(KEY_EXIT_CODE, 1));
            }
        }

        /// <summary>
        /// Each game's container is disposed on the reload, and anything it owned that
        /// touched the time scale puts it back to 1, so the speed is reapplied per game.
        /// </summary>
        private static void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            if (IsRunning && EditorApplication.isPlaying)
            {
                EditorApplication.delayCall += ApplySimSpeed;
            }
        }

        private static void ApplySimSpeed()
        {
            if (IsRunning && EditorApplication.isPlaying)
            {
                Time.timeScale = SIM_SPEED;
            }
        }

        private static void OnLog(string condition, string stackTrace, LogType type)
        {
            if (!IsRunning)
            {
                return;
            }

            Match second = RealismLine2.Match(condition);

            if (second.Success)
            {
                string[] values = new string[Line2Keys.Length];

                for (int index = 0; index < values.Length; index++)
                {
                    values[index] = OrMissing(second.Groups[index + 1]);
                }

                SessionState.SetString(KEY_PENDING_LINE2, string.Join(",", values));
                return;
            }

            Match match = RealismLine.Match(condition);

            if (!match.Success)
            {
                return;
            }

            string line2 = SessionState.GetString(KEY_PENDING_LINE2, string.Empty);
            SessionState.EraseString(KEY_PENDING_LINE2);

            int played = GAMES - SessionState.GetInt(KEY_REMAINING, 0);

            string game = string.Join(
                ",",
                match.Groups[1].Value,
                match.Groups[2].Value,
                match.Groups[3].Value,
                match.Groups[4].Value,
                OrMissing(match.Groups[5]),
                OrMissing(match.Groups[6]),
                OrMissing(match.Groups[7]),
                // The seed the game ACTUALLY ran on. A ReplayGame the router
                // swallowed (a load already in flight) plays whatever seed was
                // drawn instead, and recording SEEDS[played] would have filed it
                // silently under the wrong one.
                Systems_EpisodeSeed.Value.ToString(CultureInfo.InvariantCulture));

            if (line2.Length > 0)
            {
                game += "," + line2;
            }

            if (Systems_EpisodeSeed.Value != SEEDS[Math.Min(played, GAMES - 1)])
            {
                Debug.LogWarning(
                    $"[PoFootball] Evaluate Realism: game {played + 1} ran on seed "
                    + $"{Systems_EpisodeSeed.Value}, not {SEEDS[Math.Min(played, GAMES - 1)]}. "
                    + "Its report is not comparable to one on the fixed seeds.");
            }

            SessionState.SetString(KEY_RESULTS, SessionState.GetString(KEY_RESULTS, string.Empty) + game + ";");

            int remaining = SessionState.GetInt(KEY_REMAINING, 0) - 1;
            SessionState.SetInt(KEY_REMAINING, Math.Max(remaining, 0));

            Debug.Log($"[PoFootball] Evaluate Realism: game {GAMES - remaining} of {GAMES} recorded.");

            if (remaining > 0)
            {
                // Deferred: this runs inside the final whistle's own log call.
                MarkGameStarted();
                EditorApplication.delayCall += LoadNextSeededGame;
                return;
            }

            // IsRunning is already false here, so the play-mode exit Finish causes is
            // not mistaken for an abandoned run. The results are still in SessionState.
            EditorApplication.delayCall += Finish;
        }

        /// <summary>The next game on its fixed seed, through the SAME GAME route.</summary>
        private static void LoadNextSeededGame()
        {
            if (!IsRunning || !EditorApplication.isPlaying)
            {
                return;
            }

            int played = GAMES - SessionState.GetInt(KEY_REMAINING, 0);
            Systems_SceneRouter.ReplayGame(SEEDS[Math.Min(played, GAMES - 1)]);
        }

        /// <summary>A group the line did not carry — one written before the split was logged.</summary>
        private static string OrMissing(Group group)
        {
            return group.Success && group.Value != "n/a" ? group.Value : "null";
        }

        private static void Finish()
        {
            string path = WriteReport(SessionState.GetString(KEY_RESULTS, string.Empty));
            Debug.Log($"[PoFootball] Evaluate Realism: wrote {path}. Judge it with "
                + "Tools/promote_brain.py --check-realism.");

            SessionState.SetInt(KEY_EXIT_CODE, 0);
            Clear();
            EditorApplication.ExitPlaymode();
        }

        private static void WatchTimeout()
        {
            if (!IsRunning)
            {
                return;
            }

            double started = double.Parse(
                SessionState.GetString(KEY_GAME_STARTED, "0"), CultureInfo.InvariantCulture);

            if (EditorApplication.timeSinceStartup - started < GAME_TIMEOUT_SECONDS)
            {
                return;
            }

            Debug.LogError(
                $"[PoFootball] Evaluate Realism: no final whistle within {GAME_TIMEOUT_SECONDS:F0} s. "
                + "Abandoned; nothing written.");

            SessionState.SetInt(KEY_EXIT_CODE, 1);
            Clear();

            if (EditorApplication.isPlaying)
            {
                EditorApplication.ExitPlaymode();
            }
            else if (SessionState.GetBool(KEY_BATCH, false))
            {
                EditorApplication.Exit(1);
            }
        }

        private static void MarkGameStarted()
        {
            SessionState.SetString(
                KEY_GAME_STARTED,
                EditorApplication.timeSinceStartup.ToString(CultureInfo.InvariantCulture));
        }

        private static void Clear()
        {
            Application.logMessageReceived -= OnLog;
            SessionState.EraseInt(KEY_REMAINING);
            SessionState.EraseString(KEY_RESULTS);
            SessionState.EraseString(KEY_GAME_STARTED);
            SessionState.EraseBool(KEY_SEEDED);

            // A checkpoint's override lasts exactly one evaluation, finished or not,
            // so the next play-mode session is back on the promoted table.
            SessionState.EraseString(KEY_BRAIN_LABEL);
            SessionState.EraseString(Agent_BrainTable.EDITOR_OVERRIDE_SESSION_KEY);
        }

        private static string WriteReport(string results)
        {
            string overridePath = SessionState.GetString(
                Agent_BrainTable.EDITOR_OVERRIDE_SESSION_KEY, string.Empty);
            Agent_BrainTable table = string.IsNullOrEmpty(overridePath)
                ? Resources.Load<Agent_BrainTable>(Agent_BrainTable.RESOURCE_PATH)
                : AssetDatabase.LoadAssetAtPath<Agent_BrainTable>(overridePath);
            bool brainsLoaded = table != null && table.MatchesCurrentContract;
            string label = SessionState.GetString(KEY_BRAIN_LABEL, string.Empty);

            StringBuilder json = new StringBuilder();
            json.Append("{\n");
            json.Append($"  \"contract_revision\": {Agent_ActionContract.CONTRACT_REVISION},\n");
            json.Append($"  \"brains_loaded\": {(brainsLoaded ? "true" : "false")},\n");
            json.Append($"  \"brains\": \"{(label.Length > 0 ? label : "promoted")}\",\n");
            json.Append($"  \"sim_speed\": {SIM_SPEED.ToString(CultureInfo.InvariantCulture)},\n");
            json.Append($"  \"seeds\": [{string.Join(", ", SEEDS)}],\n");
            json.Append("  \"games\": [\n");

            string[] games = results.Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries);

            for (int gameIndex = 0; gameIndex < games.Length; gameIndex++)
            {
                string[] fields = games[gameIndex].Split(',');
                json.Append("    {")
                    .Append($"\"yards_per_play\": {fields[0]}, ")
                    .Append($"\"fourth_downs\": {fields[1]}, ")
                    .Append($"\"touchdowns_per_drive\": {fields[2]}, ")
                    .Append($"\"scrimmage_plays\": {fields[3]}, ")
                    .Append($"\"rush_yards_per_carry\": {fields[4]}, ")
                    .Append($"\"first_downs\": {fields[5]}, ")
                    .Append($"\"completion_rate\": {fields[6]}, ")
                    .Append($"\"seed\": {fields[7]}");

                for (int index = 0; index < Line2Keys.Length && 8 + index < fields.Length; index++)
                {
                    json.Append($", \"{Line2Keys[index]}\": {fields[8 + index]}");
                }

                json.Append(gameIndex < games.Length - 1 ? "},\n" : "}\n");
            }

            json.Append("  ]\n}\n");

            string directory = Path.Combine(Directory.GetCurrentDirectory(), "results", "realism");
            Directory.CreateDirectory(directory);

            string path = Path.Combine(
                directory, $"realism-{DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture)}.json");

            File.WriteAllText(path, json.ToString());
            return path;
        }
    }
}
