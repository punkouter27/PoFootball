using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using PoFootball.Agents;
using PoFootball.Models;
using PoFootball.Views;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace PoFootball.EditorTools
{
    /// <summary>
    /// Captures the material for a progress report: a training run's brains staged
    /// the way Editor_CheckpointRealism stages them (the promoted table is never
    /// touched), SCN_GAME played in inference, Game view stills and GIF frames, the
    /// DEBUG sheet, the physics overlay, QB CHALLENGE, attract mode, and Scene view
    /// grabs of players moved with the Move tool in edit mode and mid-play.
    ///
    /// `Unity.exe -projectPath . -executeMethod
    /// PoFootball.EditorTools.Editor_ReportCapture.Run -captureDir DIR -checkpointDir DIR`
    /// (GUI Editor, not batch mode: the Scene view and its handles must be drawn).
    /// Progress lives in SessionState, so a domain reload resumes the current step.
    /// Edit-mode moves are discarded, never saved; the Editor exits when it is done.
    /// </summary>
    [InitializeOnLoad]
    internal static class Editor_ReportCapture
    {
        private const string GAME_SCENE_PATH = "Assets/_Project/Scenes/SCN_GAME.unity";
        private const string STAGING_FOLDER = "Assets/_Project/RL_Models/_Checkpoint";
        private const string STAGING_TABLE = STAGING_FOLDER + "/CheckpointBrains.asset";
        private const string SCENE_TITLE = "Report Scene";
        private const string GAME_TITLE = "Report Game";
        private const string KEY_DIR = "PoFootball.ReportCapture.Dir";
        private const string KEY_STEP = "PoFootball.ReportCapture.Step";
        private const double FRAME_INTERVAL = 0.1;
        private const double SETTLE_SECONDS = 20.0;
        private const double PLAY_WAIT_LIMIT = 120.0;
        private const uint SEED = 2u;

        private static readonly List<Step> Steps = new List<Step>();

        private static bool _entered;
        private static double _stepStart;
        private static double _lastFrame;
        private static int _frameIndex;
        private static Vector3 _movedFrom;

        private delegate void StepAction();

        private sealed class Step
        {
            public string Name;
            public double Seconds;
            public StepAction Enter;
            public string GifPrefix;
            public bool NeedsPlay;
        }

        static Editor_ReportCapture()
        {
            if (StepIndex >= 0)
            {
                Resume();
            }
        }

        private static string Dir => SessionState.GetString(KEY_DIR, string.Empty);

        private static int StepIndex
        {
            get => SessionState.GetInt(KEY_STEP, -1);
            set => SessionState.SetInt(KEY_STEP, value);
        }

        public static void Run()
        {
            string dir = Argument("-captureDir") ?? Path.GetFullPath("results/report");
            string source = Argument("-checkpointDir");
            Directory.CreateDirectory(dir);
            SessionState.SetString(KEY_DIR, dir);
            File.WriteAllText(Path.Combine(dir, "capture_log.txt"), string.Empty);
            File.WriteAllText(Path.Combine(dir, "capture_facts.txt"), string.Empty);

            if (source != null && !Stage(source))
            {
                Note("staging failed; exiting");
                EditorApplication.Exit(2);
                return;
            }

            if (source != null)
            {
                SessionState.SetString(Agent_BrainTable.EDITOR_OVERRIDE_SESSION_KEY, STAGING_TABLE);
                Fact("brains_source", source);
            }

            StepIndex = 0;
            Resume();
        }

        private static void Resume()
        {
            Steps.Clear();
            BuildSteps();
            _entered = false;
            Application.logMessageReceived -= OnLog;
            Application.logMessageReceived += OnLog;
            EditorApplication.update -= Tick;
            EditorApplication.update += Tick;
            Note($"resumed at step {StepIndex}");
        }

        private static void BuildSteps()
        {
            Add("settle", SETTLE_SECONDS, null);
            Add("open-scene", 3, () => EditorSceneManager.OpenScene(GAME_SCENE_PATH));
            Add("layout", 4, OpenWindows);
            Add("edit-before", 2, () => SelectAndFrame("WR_X", false));
            Add("edit-before-shot", 2, () => SceneShot("01_edit_gizmo_before"));
            Add("edit-move", 2, () => MovePlayer("WR_X", new Vector3(6f, 8f, 0f), false));
            Add("edit-after-shot", 2, () => SceneShot("02_edit_gizmo_after"));
            Add("enter-play", 2, EnterPlay);
            Play("warm", 6, () => Fact("wr_x_in_play", Describe(Find("WR_X"))));
            Play("seed", 8, () => Systems_SceneRouter.ReplayGame(SEED));
            Play("start-shot", 1, () => GameShot("03_game_start"));
            Play("gif-opening", 9, null, "gif_opening");
            Play("fast", 25, () => Time.timeScale = 4f);
            Play("normal", 1, () => Time.timeScale = 1f);
            Play("mid-shot", 1, () => GameShot("04_game_mid"));
            Play("gif-midgame", 9, null, "gif_midgame");
            Play("debug-open", 2, ToggleDebug);
            Play("debug-shot", 1, () => GameShot("05_debug_sheet"));
            Play("benchmark", 7, PressBenchmark);
            Play("benchmark-shot", 1, () => GameShot("06_debug_benchmark"));
            Play("debug-close", 1, ToggleDebug);
            Play("physics-on", 1, () => SetPhysicsDebug(true));
            Play("physics-shot", 1, () => GameShot("07_physics_overlay"));
            Play("gif-physics", 6, null, "gif_physics");
            Play("physics-off", 1, () => SetPhysicsDebug(false));
            Play("play-before", 2, () => SelectAndFrame("LB_M", true));
            Play("play-before-shot", 2, () => SceneShot("08_play_gizmo_before"));
            Play("play-move", 1, () => MovePlayer("LB_M", new Vector3(-7f, 6f, 0f), true));
            Play("play-after-shot", 1, () => SceneShot("09_play_gizmo_after"));
            Play("play-follow", 3, () => Fact("LB_M_right_after_move", Describe(Find("LB_M"))));
            Play("play-follow-shot", 1, () => SceneShot("10_play_gizmo_after_3s"));
            Play("play-follow-game", 1, () => Fact("LB_M_3s_after_move", Describe(Find("LB_M"))));
            Play("play-follow-gameshot", 2, () => GameShot("11_play_after_move_game"));
            Play("qb", 9, () => Systems_SceneRouter.LoadGame(Systems_GameVariant.QbChallenge));
            Play("qb-shot", 1, () => GameShot("12_qb_challenge"));
            Play("menu", 4, Systems_SceneRouter.LoadMenu);
            Play("menu-shot", 1, () => GameShot("13_menu"));
            Play("attract-wait", 34, null);
            Play("attract-shot", 1, () => GameShot("14_attract"));
            Play("gif-attract", 8, null, "gif_attract");
            Add("exit-play", 4, EditorApplication.ExitPlaymode);
            Add("done", 1, Finish);
        }

        private static void Add(string name, double seconds, StepAction enter, string gifPrefix = null)
        {
            Steps.Add(new Step { Name = name, Seconds = seconds, Enter = enter, GifPrefix = gifPrefix });
        }

        private static void Play(string name, double seconds, StepAction enter, string gifPrefix = null)
        {
            Steps.Add(new Step { Name = name, Seconds = seconds, Enter = enter, GifPrefix = gifPrefix, NeedsPlay = true });
        }

        private static void Tick()
        {
            int index = StepIndex;

            if (index < 0 || index >= Steps.Count)
            {
                return;
            }

            Step step = Steps[index];
            double now = EditorApplication.timeSinceStartup;

            if (!_entered)
            {
                if (step.NeedsPlay && !EditorApplication.isPlaying)
                {
                    if (_stepStart <= 0)
                    {
                        _stepStart = now;
                    }

                    if (now - _stepStart > PLAY_WAIT_LIMIT)
                    {
                        Note($"step {step.Name}: play mode never started; giving up");
                        Finish();
                    }

                    return;
                }

                _entered = true;
                _stepStart = now;
                _frameIndex = 0;
                _lastFrame = 0;
                Note($"step {step.Name}");

                try
                {
                    step.Enter?.Invoke();
                }
                catch (Exception error)
                {
                    Note($"step {step.Name} threw: {error.GetType().Name}: {error.Message}");
                }

                return;
            }

            // The settle step restarts its clock while anything is still compiling.
            if (step.Name == "settle" && (EditorApplication.isCompiling || EditorApplication.isUpdating))
            {
                _stepStart = now;
                return;
            }

            if (step.GifPrefix != null && EditorApplication.isPlaying && now - _lastFrame >= FRAME_INTERVAL)
            {
                _lastFrame = now;
                string folder = Path.Combine(Dir, step.GifPrefix);
                Directory.CreateDirectory(folder);
                ScreenCapture.CaptureScreenshot(Path.Combine(folder, $"f{_frameIndex:D4}.png"));
                _frameIndex++;
                RepaintGame();
            }

            if (now - _stepStart >= step.Seconds)
            {
                StepIndex = index + 1;
                _entered = false;
                _stepStart = 0;
            }
        }

        private static void OpenWindows()
        {
            Type gameType = typeof(EditorWindow).Assembly.GetType("UnityEditor.GameView");
            EditorWindow game = ScriptableObject.CreateInstance(gameType) as EditorWindow;
            game.titleContent = new GUIContent(GAME_TITLE);
            game.Show();
            game.position = new Rect(40, 60, 450, 800);

            SceneView scene = ScriptableObject.CreateInstance<SceneView>();
            scene.titleContent = new GUIContent(SCENE_TITLE);
            scene.Show();
            scene.position = new Rect(520, 60, 900, 800);
            scene.in2DMode = true;
            scene.drawGizmos = true;
            Tools.current = Tool.Move;
        }

        private static EditorWindow FindWindow(string title)
        {
            EditorWindow[] windows = Resources.FindObjectsOfTypeAll<EditorWindow>();

            for (int index = 0; index < windows.Length; index++)
            {
                if (windows[index].titleContent.text == title)
                {
                    return windows[index];
                }
            }

            return null;
        }

        private static SceneView ReportScene()
        {
            return FindWindow(SCENE_TITLE) as SceneView;
        }

        private static void RepaintGame()
        {
            EditorWindow game = FindWindow(GAME_TITLE);

            if (game != null)
            {
                game.Repaint();
            }
        }

        private static Transform Find(string name)
        {
            GameObject target = GameObject.Find(name);
            return target != null ? target.transform : null;
        }

        private static void SelectAndFrame(string name, bool playing)
        {
            Transform target = Find(name);
            SceneView scene = ReportScene();

            if (target == null || scene == null)
            {
                Note($"select {name}: object or Scene view missing");
                return;
            }

            if (playing)
            {
                Time.timeScale = 0.25f;
            }

            Tools.current = Tool.Move;
            Selection.activeGameObject = target.gameObject;
            scene.Focus();
            scene.Frame(new Bounds(target.position, new Vector3(36f, 22f, 1f)), true);
            scene.Repaint();
            Fact($"{name}_{(playing ? "play" : "edit")}_before_move", Describe(target));
        }

        /// <summary>The same write the Move tool's handle makes: an undoable transform change.</summary>
        private static void MovePlayer(string name, Vector3 delta, bool playing)
        {
            Transform target = Find(name);
            SceneView scene = ReportScene();

            if (target == null || scene == null)
            {
                Note($"move {name}: object or Scene view missing");
                return;
            }

            _movedFrom = target.position;
            Undo.RecordObject(target, "Move " + name);
            target.position = _movedFrom + delta;

            if (playing && target.TryGetComponent(out Rigidbody2D body))
            {
                body.position = target.position;
            }

            Selection.activeGameObject = target.gameObject;
            scene.Frame(new Bounds(target.position - delta * 0.5f, new Vector3(36f, 22f, 1f)), true);
            scene.Repaint();
            Fact($"{name}_{(playing ? "play" : "edit")}_moved", $"{Vec(_movedFrom)} -> {Vec(target.position)}");

            if (playing)
            {
                Time.timeScale = 1f;
            }
        }

        private static void EnterPlay()
        {
            Fact("WR_X_entering_play", Describe(Find("WR_X")));
            EditorApplication.EnterPlaymode();
        }

        private static void ToggleDebug()
        {
            Systems_StatusHudView hud = UnityEngine.Object.FindAnyObjectByType<Systems_StatusHudView>();

            if (hud == null)
            {
                Note("no status HUD");
                return;
            }

            hud.ToggleDebugSheet();
        }

        private static void PressBenchmark()
        {
            Systems_StatusHudView hud = UnityEngine.Object.FindAnyObjectByType<Systems_StatusHudView>();

            if (hud != null)
            {
                hud.PressBenchmark();
            }
        }

        private static void SetPhysicsDebug(bool on)
        {
            Systems_PhysicsDebugView view = UnityEngine.Object.FindAnyObjectByType<Systems_PhysicsDebugView>();

            if (view == null)
            {
                Note("no physics debug view");
                return;
            }

            view.IsShowing = on;
        }

        private static void GameShot(string name)
        {
            EditorWindow game = FindWindow(GAME_TITLE);

            if (game != null)
            {
                game.Focus();
            }

            ScreenCapture.CaptureScreenshot(Path.Combine(Dir, name + ".png"));
        }

        /// <summary>The Scene view as drawn on screen, handles and all.</summary>
        private static void SceneShot(string name)
        {
            SceneView scene = ReportScene();

            if (scene == null)
            {
                Note($"shot {name}: no Scene view");
                return;
            }

            scene.Focus();
            scene.Repaint();
            EditorApplication.delayCall += () =>
            {
                try
                {
                    Rect rect = scene.position;
                    float scale = EditorGUIUtility.pixelsPerPoint;
                    int width = Mathf.RoundToInt(rect.width * scale);
                    int height = Mathf.RoundToInt(rect.height * scale);
                    Color[] pixels = UnityEditorInternal.InternalEditorUtility.ReadScreenPixel(
                        rect.position * scale, width, height);
                    Texture2D texture = new Texture2D(width, height, TextureFormat.RGB24, false);
                    texture.SetPixels(pixels);
                    texture.Apply();
                    File.WriteAllBytes(Path.Combine(Dir, name + ".png"), texture.EncodeToPNG());
                    UnityEngine.Object.DestroyImmediate(texture);
                    Note($"shot {name}: {width}x{height} at {Vec(rect.position * scale)} (scale {scale})");
                }
                catch (Exception error)
                {
                    Note($"shot {name} failed: {error.Message}");
                }
            };
        }

        private static string Describe(Transform transform)
        {
            if (transform == null)
            {
                return "missing";
            }

            string velocity = transform.TryGetComponent(out Rigidbody2D body) ? Vec(body.linearVelocity) : "n/a";
            return $"pos {Vec(transform.position)} vel {velocity}";
        }

        private static string Vec(Vector3 value)
        {
            return string.Format(CultureInfo.InvariantCulture, "({0:F2}, {1:F2})", value.x, value.y);
        }

        private static void OnLog(string condition, string stackTrace, LogType type)
        {
            bool error = type == LogType.Error || type == LogType.Exception || type == LogType.Assert;

            if (error || condition.Contains("[PoFootball]"))
            {
                Append("capture_log.txt", $"{type}: {condition.Split('\n')[0]}");
            }
        }

        private static void Note(string text)
        {
            Append("capture_log.txt", $"CAPTURE {DateTime.Now:HH:mm:ss}: {text}");
        }

        private static void Fact(string key, string value)
        {
            Append("capture_facts.txt", $"{key} = {value}");
        }

        private static void Append(string file, string line)
        {
            if (string.IsNullOrEmpty(Dir))
            {
                return;
            }

            File.AppendAllText(Path.Combine(Dir, file), line + Environment.NewLine);
        }

        private static void Finish()
        {
            Note("finished");
            EditorApplication.update -= Tick;
            Application.logMessageReceived -= OnLog;
            StepIndex = -1;
            SessionState.EraseString(Agent_BrainTable.EDITOR_OVERRIDE_SESSION_KEY);

            // Edit-mode moves are discarded, never saved: reopen the scene from disk.
            if (!EditorApplication.isPlaying)
            {
                EditorSceneManager.OpenScene(GAME_SCENE_PATH);
            }

            EditorApplication.Exit(0);
        }

        private static bool Stage(string source)
        {
            Directory.CreateDirectory(STAGING_FOLDER);
            Array groups = Enum.GetValues(typeof(Systems_BrainGroup));

            for (int index = 0; index < groups.Length; index++)
            {
                string name = $"{(Systems_BrainGroup)groups.GetValue(index)}.onnx";
                string from = Path.Combine(source, name);

                if (!File.Exists(from))
                {
                    Note($"no {name} in {source}");
                    return false;
                }

                File.Copy(from, $"{STAGING_FOLDER}/{name}", true);
            }

            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
            return Editor_BrainTableBuilder.WriteTable(STAGING_FOLDER, STAGING_TABLE);
        }

        private static string Argument(string name)
        {
            string[] arguments = Environment.GetCommandLineArgs();

            for (int index = 0; index < arguments.Length - 1; index++)
            {
                if (arguments[index] == name)
                {
                    return arguments[index + 1];
                }
            }

            return null;
        }
    }
}
