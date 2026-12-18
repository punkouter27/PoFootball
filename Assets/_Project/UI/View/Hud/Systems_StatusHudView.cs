using System;
using System.Globalization;
using System.IO;
using System.Text;
using PoFootball.Models;
using PoFootball.Systems;
using Unity.Profiling;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.UIElements;
using VContainer;

namespace PoFootball.Views
{
    /// <summary>
    /// The persistent status HUD: the five-corner chrome that is identical on
    /// every player-facing screen.
    ///
    ///     top-left      the title, so a screenshot always says what it is of
    ///     top-centre    the live frame rate
    ///     top-right     MENU
    ///     bottom-left   DEBUG, which opens the diagnostic sheet — development
    ///                   builds and the Editor only, see DiagnosticsAllowed
    ///     bottom-right  the build version
    ///
    /// WHY IT IS SPAWNED AND NOT PLACED IN THE SCENES. Every other screen in this
    /// project is a component someone dropped on a GameObject, which means the two
    /// player-facing scenes can and did drift apart — SCN_GAME had a frame-time
    /// pill and SCN_MENU had none, SCN_MENU had a version stamp and SCN_GAME had
    /// none. "Consistent" is not something you can assert about chrome that is
    /// authored twice. <see cref="Systems_StatusHudBootstrap"/> creates exactly one
    /// of these per player-facing scene load, so there is one authority for where
    /// the five corners are and no scene edit can disagree with it.
    ///
    /// IT REPLACED Systems_PerformanceOverlayView, which stood down in every scene
    /// this HUD is spawned in and has since been deleted along with its SCN_GAME
    /// object; the frame timing and draw-call readings it carried live here.
    ///
    /// THE DEBUG SHEET IS WRITTEN IN ENGLISH, WORST FIRST. The old panel printed
    /// four rows of instrument readings — "FRAME 16.8 ms p50 41.2 ms p99" — which
    /// tells someone who already knows this codebase what is wrong and tells
    /// everyone else nothing. Every line on this sheet is a finding: what is wrong,
    /// how bad, and what to do about it, sorted so the worst thing is the first
    /// thing read. The raw numbers are still there, underneath, for when the
    /// finding is not enough.
    ///
    /// It costs one float written into a pre-allocated ring per frame. Everything
    /// that allocates is behind a quarter-second countdown, and the findings are
    /// only composed while the sheet is actually open.
    ///
    /// IT CAN SAY WHERE THE TIME WENT, NOT ONLY THAT IT WENT. "Below target" used
    /// to end with "it is rendering or simulation load", which is the question,
    /// not the answer. ProfilerRecorders settle it: the render counters say
    /// how much was drawn, two player-loop timers say what a physics tick
    /// costs before anything is drawn at all, and Systems_PresentationProfiler's
    /// marker says what the decoration's own scripts cost a frame. They are read by the engine, not
    /// sampled here, so they add nothing to the per-frame path above.
    ///
    /// EVERY ONE OF THOSE NAMES WAS READ OFF THE RUNNING EDITOR, and two of the
    /// obvious ones were wrong. Unity 6.6 has no "Draw Calls Count" in the Render
    /// category — it is split by how the call was issued — and the counter that
    /// does carry that exact name belongs to UI Toolkit, so a recorder opened by
    /// name alone silently reports the HUD's own draw calls as the game's. And
    /// ML-Agents brackets inference with the legacy Profiler.BeginSample, which a
    /// ProfilerRecorder cannot see at all: there is no separate inference timer
    /// here because there is nothing to attach one to. The agent step below
    /// contains it.
    /// </summary>
    [DefaultExecutionOrder(-70)]
    [DisallowMultipleComponent]
    public sealed partial class Systems_StatusHudView : Systems_ScreenView
    {
        /// <summary>Frames kept for the percentile window — two seconds at 60 FPS.</summary>
        private const int SAMPLE_CAPACITY = 120;

        /// <summary>How often the labels are rewritten. Faster than this is unreadable.</summary>
        private const float REFRESH_INTERVAL = 0.25f;

        /// <summary>Above the HUD and above the old diagnostic panel, so it is never occluded.</summary>
        private const float PANEL_SORT_ORDER = 300f;

        private const string MENU_LABEL = "MENU";
        /// <summary>
        /// Short enough to fit the chip's own width: "QUIT GAME?" widened it past its
        /// minimum and, on a narrow screen, into the FPS readout centred beside it.
        /// </summary>
        private const string MENU_CONFIRM_LABEL = "QUIT?";

        /// <summary>
        /// The MENU chip's label while Android Back on the menu is armed to close
        /// the app. The same chip and the same two-press confirm as QUIT? in a
        /// game, so leaving the app works the way leaving a game does.
        /// </summary>
        private const string EXIT_CONFIRM_LABEL = "EXIT?";

        /// <summary>How long an armed MENU waits for the second tap, in real milliseconds.</summary>
        private const long MENU_CONFIRM_MS = 3000;

        private const float BYTES_PER_MEGABYTE = 1024f * 1024f;

        /// <summary>Longest log line the sheet quotes back. Beyond this it is a stack trace, not a message.</summary>
        private const int MAX_QUOTED_LOG = 110;

        /// <summary>Findings the sheet will show. Beyond six the point is lost anyway.</summary>
        private const int MAX_FINDINGS = 6;

        /// <summary>
        /// Frames each timer keeps. One second at 60 FPS: the step cost is steady
        /// from tick to tick, so a short window is enough and stays current.
        /// </summary>
        private const int TIMER_WINDOW = 60;

        /// <summary>
        /// Every MonoBehaviour FixedUpdate in one tick. In a game scene that is
        /// the ML-Agents academy step and nothing else of any size: twenty-two
        /// players observing, deciding — heuristic or model — and applying the
        /// action. The referee and the director are VContainer entry points and
        /// run in their own player-loop slot, outside this marker.
        /// </summary>
        private const string AGENT_STEP_MARKER = "FixedUpdate.ScriptRunBehaviourFixedUpdate";

        private const string PHYSICS_STEP_MARKER = "FixedUpdate.Physics2DFixedUpdate";

        /// <summary>
        /// What one tick may cost before it is a finding, in milliseconds. Half a
        /// 60 FPS frame: at 1x a frame carries a tick five times in six, so past
        /// this the simulation has taken most of the budget before the renderer
        /// has started.
        /// </summary>
        private const float STEP_BUDGET_MS = 8f;

        /// <summary>
        /// Set-pass calls a frame before it is a finding: twice what SCN_GAME
        /// costs today.
        ///
        /// MEASURED 2026-10-02, 1080x1920, every effect on: 139 set-pass calls,
        /// of which 52 are everything that is not a shadow. The other ninety are
        /// Systems_StadiumRigView's one casting light — about four passes per
        /// caster. With two lights casting, which is how this rig used to be
        /// built, the same scene cost 225.
        ///
        /// A tripwire rather than a limit. Nobody has measured what a handset
        /// tolerates, so this cannot say 139 is too many; it can say the number
        /// doubled, which nothing in this game should make it do.
        /// </summary>
        private const int SET_PASS_BUDGET = 280;

        /// <summary>
        /// What the presentation views may cost a frame, in milliseconds, before
        /// it is a finding: a quarter of a 60 FPS frame. Every effect is optional
        /// decoration on a simulation, and past this the decoration is a large
        /// enough share of the frame to be the reason a device misses 60.
        /// </summary>
        private const float PRESENTATION_BUDGET_MS = 4f;

        /// <summary>Plays before "fatigue never saw a contact" can be a finding: the line has engaged by then.</summary>
        private const int MIN_PLAYS_FOR_LOAD = 3;

        /// <summary>
        /// Smallest text, in typographic points on the device, below which the
        /// sheet says it is too small to read at arm's length. Android's own
        /// floor for body text is about 9 sp; this is lower, for captions.
        /// </summary>
        private const float SMALLEST_LEGIBLE_POINTS = 6.5f;

        /// <summary>A timer that has no reading yet, or no marker to read.</summary>
        private const float NO_READING = -1f;

        private const float NANOSECONDS_PER_MILLISECOND = 1000000f;

        private readonly float[] _samples = new float[SAMPLE_CAPACITY];
        private readonly float[] _sortScratch = new float[SAMPLE_CAPACITY];
        private readonly StringBuilder _builder = new StringBuilder(512);

        /// <summary>Pre-allocated, so composing the sheet does not allocate a list every quarter second.</summary>
        private readonly Finding[] _findings = new Finding[MAX_FINDINGS];

        private int _sampleCount;
        private int _sampleCursor;
        private float _refreshCountdown;

        private float _allocPerSecond;

        private Button _menuChip;
        private bool _menuArmed;
        private bool _exitArmed;
        private IVisualElementScheduledItem _menuDisarm;

        /// <summary>
        /// Every other screen in this scene, topmost panel first: the order Android
        /// Back is offered in. Handed over by Systems_StatusHudBootstrap.
        /// </summary>
        private Systems_ScreenView[] _screens = new Systems_ScreenView[0];

        /// <summary>The DEBUG sheet's field overlay, in a game scene of a debug build; null otherwise.</summary>
        private Systems_PhysicsDebugView _physicsView;
        private Button _physicsChip;

        private int _errorCount;
        private int _warningCount;
        private string _firstError = string.Empty;

        private Label _fps;
        private Button _debugButton;

        /// <summary>
        /// Footer tag shown in every build while trained brains exist but are refused
        /// (a contract revision mismatch), so a game quietly running the heuristic is
        /// visible without opening the DEBUG sheet. See RefreshBrainWarning.
        /// </summary>
        private Label _brainWarning;

        // The RL readout (TAB / the bottom-left chip, every build): FPS, episode
        // reward, inference, curriculum stage, penalties and the training-speed
        // benchmark. See BuildRlBlock.
        private Label _rlText;
        private Button _benchmarkButton;
        private Label _benchmarkResult;
        private Systems_SimBenchmark _benchmark;
        private Systems_TickTimer _tickTimer;
        private Label _demoCaption;
        private VisualElement _sheet;
        private Label _sheetFindings;
        private Label _sheetRaw;
        private bool _sheetOpen;

        /// <summary>Worst p99 seen across the whole session, for the telemetry file.</summary>
        private float _worstFrameMs;

        private bool _telemetryWritten;

        // Instruments. Structs wrapping a native handle: started in OnEnable,
        // disposed in OnDisable, and an invalid one reads as "no reading" rather
        // than throwing, which is what a renamed counter in a later Unity will be.
        private ProfilerRecorder _setPassCalls;
        private ProfilerRecorder _standardDraws;
        private ProfilerRecorder _instancedDraws;
        private ProfilerRecorder _batcherDraws;
        private ProfilerRecorder _agentStep;
        private ProfilerRecorder _physicsStep;

        /// <summary>Every presentation view's per-frame work. See Systems_PresentationProfiler.</summary>
        private ProfilerRecorder _presentation;

        /// <summary>
        /// The last fit audit of the screen's text, run while the sheet is open
        /// and read by both the findings and the readings under them.
        /// </summary>
        private Systems_UiFitAudit.Result _fit;

        /// <summary>
        /// Managed bytes allocated in each frame, summed into <see cref="_gcBytesInWindow"/>
        /// and read out as a rate every REFRESH_INTERVAL.
        /// </summary>
        private ProfilerRecorder _gcAllocated;

        /// <summary>The heap at the last refresh, for when the counter above is not available.</summary>
        private long _lastMonoHeap;
        private long _gcBytesInWindow;
        private float _gcWindowSeconds;

        /// <summary>
        /// One diagnosed problem. Severity is the sort key and nothing else — the
        /// numbers are arbitrary, their ORDER is the claim being made. A struct in a
        /// pre-allocated array rather than a class in a list, because this is
        /// composed four times a second while the sheet is open.
        /// </summary>
        private struct Finding
        {
            public int Severity;
            public string Text;
        }

        /// <summary>
        /// Whether this build may show the DEBUG chip and the sheet behind it.
        ///
        /// THE GATE WAS DOCUMENTED IN TWO PLACES AND IMPLEMENTED IN NEITHER.
        /// CLAUDE.md calls the development APK "the only artifact whose DEBUG sheet
        /// appears", and Editor_BuildAndroid says this sheet "is gated on
        /// Debug.isDebugBuild, which is exactly right — a retail install has no
        /// business quoting heap sizes at a player". Both were describing
        /// the old Systems_PerformanceOverlayView, which did carry the check. When this
        /// class superseded that one the check did not come with it, so the signed
        /// Play bundle would have shipped a DEBUG button one tap from the device
        /// model, the heap size and the first logged error.
        ///
        /// Only the chip and the sheet are gated. The frame rate, the version and
        /// the session telemetry file are what a bug report from a retail install
        /// needs, and none of them is an instrument panel.
        ///
        /// Debug.isDebugBuild rather than #if DEVELOPMENT_BUILD, for the reason
        /// the class this replaced gives: Unity 6.6 deprecates the symbol.
        /// </summary>
        private static bool DiagnosticsAllowed => Debug.isDebugBuild;

        /// <summary>
        /// The WebGL page draws the title (upper-left) and the version (lower-right)
        /// outside the canvas (Assets/WebGLTemplates/PoFootball), so the canvas must
        /// not draw them a second time.
        /// </summary>
        private static bool PageDrawsChrome => Application.platform == RuntimePlatform.WebGLPlayer;

        /// <summary>
        /// Scrimmage plays before the sheet will judge the football. Single games
        /// are noisy enough at the final whistle (CLAUDE.md); a verdict off a
        /// dozen plays would be a finding about one long pass.
        /// </summary>
        private const int MIN_PLAYS_FOR_REALISM = 30;

        /// <summary>Drives before touchdowns-per-drive means anything.</summary>
        private const int MIN_DRIVES_FOR_REALISM = 8;

        // The bands Tools/promote_brain.py --check-realism accepts, so the sheet
        // and the promotion gate cannot disagree about what football is.
        private const float YARDS_PER_PLAY_MIN = 4.5f;
        private const float YARDS_PER_PLAY_MAX = 6.5f;
        private const float TOUCHDOWNS_PER_DRIVE_MIN = 0.15f;
        private const float TOUCHDOWNS_PER_DRIVE_MAX = 0.40f;

        /// <summary>
        /// Speed-clamp hits per player per live tick above which the solver is
        /// blowing contacts apart. The promotion gate's own threshold.
        /// </summary>
        private const float SPEED_CLAMP_RATE_LIMIT = 0.001f;

        /// <summary>Live ticks before the clamp rate is a rate rather than one pileup.</summary>
        private const int MIN_TICKS_FOR_CLAMP_RATE = 500;

        /// <summary>
        /// What the simulation reports about itself. Null on the menu, which has no
        /// simulation: the sheet then carries the frame and device findings alone.
        /// </summary>
        private Systems_SimHealthModel _health;
        internal Systems_SimHealthModel Health => _health;

        /// <summary>
        /// Called by <see cref="Systems_StatusHudBootstrap"/> in a scene with a game
        /// scope, and not at all otherwise — every use of the model is null-checked.
        /// </summary>
        [Inject]
        public void Construct(Systems_SimHealthModel health)
        {
            _health = health;
        }

        protected override void Awake()
        {
            base.Awake();

            if (TryGetComponent(out UIDocument document))
            {
                document.sortingOrder = PANEL_SORT_ORDER;
            }
        }

        private void OnEnable()
        {
            // The single most useful thing a debug sheet can say is "something threw".
            // Nothing else in this project was watching for that on a device.
            Application.logMessageReceived += OnLogMessage;
            StartInstruments();
        }

        private void OnDisable()
        {
            Application.logMessageReceived -= OnLogMessage;

            // Telemetry first: it reads the instruments it is about to lose.
            WriteTelemetry();
            StopInstruments();
        }

        // --- Layout ------------------------------------------------------------

        protected override void BuildUi()
        {
            VisualElement layer = Systems_UiTheme.Layer();
            Root.Add(layer);

            layer.Add(BuildTopBar());
            layer.Add(BuildBottomBar());

            // Every build: a release build's sheet carries the RL readout alone.
            _sheet = BuildDebugSheet();
            layer.Add(_sheet);

            ApplySheetVisibility();

            _demoCaption = Systems_UiTheme.Text(
                string.Empty, Systems_UiTheme.TEXT_BODY, Systems_UiTheme.TextPrimary,
                FontStyle.Bold, Systems_UiTheme.Typeface.Display);
            _demoCaption.name = "DemoCaption";
            _demoCaption.style.position = Position.Absolute;
            _demoCaption.style.left = 0;
            _demoCaption.style.right = 0;
            _demoCaption.style.bottom = Systems_UiTheme.STATUS_FOOTER_HEIGHT + Systems_UiTheme.SPACE_M;
            _demoCaption.style.unityTextAlign = TextAnchor.MiddleCenter;
            _demoCaption.style.backgroundColor = Systems_UiTheme.SurfaceScrim;
            Systems_UiTheme.SetPadding(_demoCaption, Systems_UiTheme.SPACE_S, Systems_UiTheme.SPACE_M);
            _demoCaption.pickingMode = PickingMode.Ignore;
            _demoCaption.style.display = DisplayStyle.None;
            layer.Add(_demoCaption);

            // Last child so it paints over the whole screen and bars when opened.
            _settingsSheet = BuildSettingsSheet();
            Root.Add(_settingsSheet.Root);

            Refresh();
        }

        private VisualElement BuildTopBar()
        {
            VisualElement bar = new VisualElement();
            bar.style.position = Position.Absolute;
            bar.style.left = 0;
            bar.style.right = 0;
            bar.style.top = 0;
            bar.style.height = Systems_UiTheme.STATUS_BAR_HEIGHT;
            bar.style.flexDirection = FlexDirection.Row;
            bar.style.alignItems = Align.Center;
            bar.style.justifyContent = Justify.SpaceBetween;
            bar.style.backgroundColor = Systems_UiTheme.SurfaceOverField;
            Systems_UiTheme.SetPadding(
                bar, Systems_UiTheme.SPACE_XS, Systems_UiTheme.SPACE_M);
            Systems_UiTheme.ApplyElevation(bar);

            // TOP-LEFT. The wordmark rather than the scene name: this is what a
            // screenshot in a bug report needs to identify, and "SCN_GAME" means
            // nothing to whoever is holding the phone.
            Label title = Systems_UiTheme.Text(
                "POFOOTBALL", Systems_UiTheme.TEXT_BODY, Systems_UiTheme.Accent,
                FontStyle.Bold, Systems_UiTheme.Typeface.Display);
            title.style.letterSpacing = 2f;

            // In a browser the page already shows the title, outside the canvas.
            if (PageDrawsChrome)
            {
                bar.Add(Systems_UiTheme.Filler());
            }
            else
            {
                bar.Add(title);
            }

            // TOP-RIGHT. Settings gear + MENU chip grouped cleanly.
            VisualElement rightGroup = Systems_UiTheme.Row();
            rightGroup.style.alignItems = Align.Center;

            _settingsGearButton = BuildSettingsGearButton();
            _settingsGearButton.style.marginRight = Systems_UiTheme.SPACE_S;
            rightGroup.Add(_settingsGearButton);

            _menuChip = BuildChip(MENU_LABEL, OnMenuPressed);
            _menuChip.SetEnabled(!IsOnMenu);
            _menuChip.AddToClassList(Systems_UiTheme.REACH_EXEMPT_CLASS);
            rightGroup.Add(_menuChip);
            bar.Add(rightGroup);

            // TOP-CENTRE, AND ABSOLUTE RATHER THAN A THIRD FLEX CHILD. A child
            // between two others is centred only while those two happen to be the
            // same width, and "POFOOTBALL" is nothing like the width of MENU.
            // Spanning the bar and centring the text inside it puts the number in
            // the actual centre of the screen on every device.
            _fps = Systems_UiTheme.Text(
                "-- FPS", Systems_UiTheme.TEXT_CAPTION, Systems_UiTheme.TextMuted,
                FontStyle.Bold, Systems_UiTheme.Typeface.Body);
            _fps.style.position = Position.Absolute;
            _fps.style.left = 0;
            _fps.style.right = 0;
            _fps.style.unityTextAlign = TextAnchor.MiddleCenter;
            _fps.pickingMode = PickingMode.Ignore;
            if (!DiagnosticsAllowed)
            {
                _fps.style.display = DisplayStyle.None;
            }
            bar.Add(_fps);

            return bar;
        }

        private VisualElement BuildBottomBar()
        {
            VisualElement bar = new VisualElement();
            bar.style.position = Position.Absolute;
            bar.style.left = 0;
            bar.style.right = 0;
            bar.style.bottom = 0;
            bar.style.height = Systems_UiTheme.STATUS_FOOTER_HEIGHT;
            bar.style.flexDirection = FlexDirection.Row;
            bar.style.alignItems = Align.Center;
            bar.style.justifyContent = Justify.SpaceBetween;
            bar.style.backgroundColor = Systems_UiTheme.SurfaceOverField;
            Systems_UiTheme.SetPadding(
                bar, Systems_UiTheme.SPACE_XS, Systems_UiTheme.SPACE_M);

            // BOTTOM-LEFT. DEBUG chip in development/Editor builds; a clean spacer in
            // release builds so player-facing chrome stays free of telemetry/benchmark clutter
            // (TAB on desktop still toggles the RL readout on demand).
            if (DiagnosticsAllowed)
            {
                _debugButton = BuildChip("DEBUG", OnDebugPressed);
                bar.Add(_debugButton);
            }
            else
            {
                bar.Add(Systems_UiTheme.Filler());
            }

            // BOTTOM-CENTRE. Hidden unless the brains were refused; see RefreshBrainWarning.
            _brainWarning = Systems_UiTheme.Text(
                "SCRIPTED AI · TRAINED BRAINS IGNORED", Systems_UiTheme.TEXT_CAPTION,
                Systems_UiTheme.Negative, FontStyle.Bold,
                Systems_UiTheme.Typeface.Body);
            _brainWarning.pickingMode = PickingMode.Ignore;
            _brainWarning.style.display = DisplayStyle.None;
            bar.Add(_brainWarning);

            // BOTTOM-RIGHT. Always reflects Application.version with no hardcoded fallback.
            Label version = Systems_UiTheme.Text(
                "v" + Application.version, Systems_UiTheme.TEXT_CAPTION,
                Systems_UiTheme.TextMuted, FontStyle.Normal,
                Systems_UiTheme.Typeface.Body);
            version.pickingMode = PickingMode.Ignore;

            // In a browser the page already shows the version, outside the canvas.
            if (!PageDrawsChrome)
            {
                bar.Add(version);
            }

            return bar;
        }

        /// <summary>
        /// A small pressable. Not one of Systems_UiTheme's action sizers: those size
        /// a 78%-wide primary action, and these are chrome that must not eat the
        /// corners of a portrait screen. Still comfortably over a 48 dp touch
        /// target once the 1080-wide panel is scaled onto a handset.
        /// </summary>
        private static Button BuildChip(string label, Action onClick)
        {
            Button chip = Systems_UiTheme.Button(
                label, Systems_UiTheme.SurfaceRaised, onClick);
            chip.style.color = Systems_UiTheme.TextPrimary;
            chip.style.fontSize = Systems_UiTheme.TEXT_CAPTION;
            chip.style.minHeight = Systems_UiTheme.STATUS_CHIP_HEIGHT;
            chip.style.minWidth = 150;
            Systems_UiTheme.SetPadding(
                chip, Systems_UiTheme.SPACE_XS, Systems_UiTheme.SPACE_M);
            return chip;
        }

    }
}
