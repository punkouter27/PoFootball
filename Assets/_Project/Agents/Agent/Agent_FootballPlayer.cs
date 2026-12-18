using PoFootball.Models;
using PoFootball.Rewards;
using PoFootball.Sensors;
using PoFootball.Systems;
using Unity.MLAgents;
using Unity.MLAgents.Actuators;
using Unity.MLAgents.Policies;
using Unity.MLAgents.Sensors;
using UnityEngine;
using VContainer;

namespace PoFootball.Agents
{
    /// <summary>
    /// One player. Every player in the game is this component — role, brain,
    /// team id and body dynamics are all derived from a single serialized formation
    /// slot index, so the scene carries one number per player instead of five
    /// fields that can disagree with each other.
    ///
    /// There are no per-position subclasses. The three brain groups differ only by
    /// which policy they are bound to and which action space they carry, both of
    /// which are data. If a position ever needs genuinely different code, that is
    /// the point to introduce one.
    ///
    /// Not constructed by VContainer — Unity instantiates it from the scene, and
    /// Systems_GameLifetimeScope injects it through a build callback.
    /// </summary>
    [RequireComponent(typeof(Rigidbody2D))]
    [RequireComponent(typeof(BehaviorParameters))]
    [RequireComponent(typeof(DecisionRequester))]
    [DisallowMultipleComponent]
    public sealed partial class Agent_FootballPlayer
        : Agent, Systems_IPlayerHandle, Systems_ITrainingHandle
    {
        /// <summary>
        /// Physics tick the heuristic quarterback releases on. Late enough that the
        /// routes have separated, comfortably inside
        /// Systems_SimConstants.THROW_WINDOW_TICKS. Twenty ticks after the call
        /// latches, as it was when the latch was at 40: a fixed 60 would release
        /// on the latch tick itself once DROPBACK_TICKS passed it (revision 18).
        /// </summary>
        private const int THROW_AT_TICK = Systems_SimConstants.DROPBACK_TICKS + 20;

        /// <summary>
        /// Drive command at or beyond which a tick counts as saturated in the
        /// Control/DriveSaturation series. ML-Agents hands over clamp(x, -3, 3) / 3,
        /// so this is a policy whose mean has reached the rail, not noise.
        /// </summary>
        private const float DRIVE_SATURATION_THRESHOLD = 0.95f;

        [Tooltip("Index into Systems_Formation. Determines role, brain, team and start position.")]
        [SerializeField] private int _formationSlotIndex;

        private Transform _transform;
        private Rigidbody2D _rigidbody;
        private SpriteRenderer _spriteRenderer;
        private Color _teamColor = Color.white;

        // Role and side are read on nearly every physics tick by the reward
        // geometry below, and resolving them means indexing the formation table and
        // switching on the result. Cached once rather than recomputed 22 times per
        // tick per agent (.claude/rules/performance.md).
        private Systems_PlayerRole _role;
        private Systems_TeamSide _side;

        private float _driveForce;
        private float _steerTorque;
        private float _fatigue;

        /// <summary>
        /// Who this body is this play (revision 14), and the top speed that makes
        /// it. Set by ApplyTraits with the two derived forces above and the mass,
        /// so the four can never disagree.
        /// </summary>
        private Systems_PlayerTraits _traits;
        private float _topSpeed;

        /// <summary>
        /// Normal impulse resolved against this body since AccumulateFatigue last
        /// ran, in newton-seconds. Written by the collision callbacks, which fire
        /// after the solver step, and spent on the following tick.
        /// </summary>
        private float _contactImpulse;

        // --- CONTROL-EFFORT TELEMETRY (flushed in EndEpisodeNow) ---------------
        //
        // Nothing in this simulation measured how hard a policy was working to get
        // the yards it got. The reward has no actuator-cost term, fatigue is a
        // physics penalty rather than a recorded quantity, and Play/NetYards is
        // identical for a back who runs a clean line and one who saws the wheel
        // back and forth at 50 Hz to hold the same line. Both are worth telling
        // apart: the second is the signature of a policy exploiting the integrator
        // rather than learning to run.
        //
        // Load is read from APPLIED FORCE, never from the action vector, for
        // exactly the reason AccumulateFatigue is (CLAUDE.md section 2) — a player
        // braced against a block is a near-zero action at near-maximum force.
        //
        // Running sums of dimensionless per-tick quantities, divided once at the
        // whistle. Six adds and a compare per tick, zero allocation
        // (.claude/rules/performance.md).
        private float _effortSum;
        private float _steerJerkSum;
        private float _speedSum;
        private float _previousSteerCommand;
        private int _effortTicks;

        /// <summary>
        /// Mean change in the velocity COMMAND from one decision to the next
        /// (revision 17). SteerJerk now measures the controller's output, which is
        /// smooth by construction; this is what the policy itself asked for, and
        /// chatter there is the thing worth seeing.
        /// </summary>
        private float _commandJerkSum;
        private int _commandDecisions;
        private Vector2 _previousCommand;
        private int _speedClampHits;

        // Mean size of the drive command and how often it sits at the rail, PER
        // ROLE. Control/Effort above cannot tell a lineman leaning on a block from
        // a receiver who never opens the throttle: it started football_base12 at
        // 0.525, which is exactly what the sampling noise alone produces, and ended
        // seven million steps later at 0.65 with SpeedUtilization at 0.15. Whether
        // that is twenty-two players not running or ten linemen held up is a
        // question only a per-role series can answer.
        private float _driveCommandSum;
        private int _driveSaturatedTicks;
        private string _driveStatKey;
        private string _driveSaturationStatKey;

        // --- REWARD LEDGER (flushed in EndEpisodeNow, beside the effort KPIs) ---
        //
        // What each term actually PAID this play, per brain. The trainer reports
        // one cumulative reward, which is zero-sum across the two sides and says
        // nothing about which term earned it — so a shaping term that grew to
        // outweigh the result it shapes (the defense paid 5M steps for standing
        // off in base22) was invisible until a replay. Reward/<brain>/ShapingShare
        // is the role term's share of everything paid, the number
        // Tools/watch_hacks.py warns on. Keys built once in Awake.
        private float _progressRewardSum;
        private float _roleRewardSum;
        private float _callRewardSum;
        private float _terminalRewardSum;
        private string _ledgerProgressKey;
        private string _ledgerRoleKey;
        private string _ledgerCallKey;
        private string _ledgerTerminalKey;
        private string _ledgerShapingShareKey;
        private Reward_Penalty.LedgerKeys _ledgerPenaltyKeys;
        private Reward_Penalty.Terms _penaltyPlay;
        private System.Action<string, float> _statSink;
        private bool _inferenceChecked;

        // The control penalties (Reward_Penalty): weights from the
        // PoFootballRewardPenalties asset, a per-play sum for the ledger, and
        // lifetime totals per term that the tests read.
        private Reward_Penalty.Weights _penaltyWeights = Reward_Penalty.Weights.Defaults;
        private float _penaltyRewardSum;
        private float _penaltyEffortTotal;
        private float _penaltySpinTotal;
        private float _penaltyJitterTotal;
        private float _penaltySlideTotal;
        private bool _isCarrier;
        private float _previousBallY;
        private float _previousBallDistance;

        /// <summary>
        /// Last tick's Reward_Role.InterceptPotential, defenders only. Re-seeded
        /// with the other two baselines and moved every tick whether or not the
        /// term was paid, so nothing earned across a pass's flight or a change of
        /// possession is paid on the far side of it.
        /// </summary>
        private float _previousInterceptPotential;
        private int _lastSeenEpisode = -1;

        // The TAB overlay's episode reward: the cumulative reward when this play
        // began, and the last play reported (Systems_SimHealthModel).
        private float _rewardAtPlayStart;
        private int _rewardReportedEpisode = -1;
        /// <summary>
        /// Index of the play-call branch in the quarterback's discrete action space.
        /// Branch 1 is the throw trigger; see Agent_ActionContract.For.
        /// </summary>
        private const int PLAY_CALL_BRANCH = 0;

        /// <summary>The other branch: hold the ball, or release it.</summary>
        private const int THROW_BRANCH = 1;

        /// <summary>Index on the throw branch that means "release".</summary>
        private const int THROW_RELEASE = 1;

        /// <summary>
        /// Every other brain's one discrete branch: pitch the ball (revision 14).
        /// Index 1 on it means "pitch now".
        /// </summary>
        private const int LATERAL_BRANCH = 0;

        private const int LATERAL_PITCH = 1;

        // --- Heuristic play-call thresholds ----------------------------------
        //
        // These shape ChooseCall only. They are NOT part of the action contract and
        // no promoted brain is fitted against them — a trained quarterback learns
        // its own thresholds from the down-and-distance observations. They exist so
        // that the heuristic, which is what runs whenever no brain matches the
        // current contract revision, exercises the whole playbook.


        /// <summary>
        /// Ticks of jitter either side of the scripted release. Small — it varies
        /// how a play unfolds without moving the throw outside the window
        /// OnActionReceived enforces.
        /// </summary>
        private const int THROW_RELEASE_JITTER_TICKS = 6;

        /// <summary>
        /// Fraction of the best receiver's SQUARED separation a receiver must have
        /// to count as a live read. See PickFromReads.
        /// </summary>
        private const float ACCEPTABLE_READ_SHARE = 0.5f;

        /// <summary>
        /// Longest lead a pursuing defender will solve for, in seconds. See
        /// InterceptOf — it bounds the intercept point when the carrier is faster.
        /// </summary>
        private const float MAX_PURSUIT_LEAD_SECONDS = 1.5f;

        /// <summary>
        /// Metres from a ZONE spot at which a defender starts easing off the throttle
        /// rather than driving at it flat out.
        ///
        /// A zone is a place to STAND, and Steer had no notion of arriving anywhere —
        /// it drove at whatever TargetPoint returned under full force regardless of
        /// how close it already was. For a target that runs away from you that is
        /// correct and you want to hit it at speed. For a fixed point it means the
        /// body overshoots, turns around, overshoots the other way, and oscillates
        /// about the spot it is supposed to be sitting on.
        ///
        /// THIS IS WHY RAISING LINEBACKER AND SAFETY TOP SPEEDS MADE THE GAME WORSE.
        /// That change is recorded in Systems_RoleTable: 8.0 -> 8.5 and 8.7 -> 9.2
        /// doubled the plays that ended TimeExpired, because a faster body aimed at
        /// a fixed point overshoots it harder. The speeds were the wrong lever; this
        /// is the thing that was actually broken.
        /// </summary>
        private const float ZONE_SETTLE_RADIUS = 3.5f;

        private bool _hasQuarterbackActions;

        /// <summary>
        /// The body's facing when this decision's observations were written: the
        /// frame its velocity command is in, held for the ticks it is repeated.
        /// </summary>
        private Vector2 _commandFrameUp = Vector2.up;

        /// <summary>The live command in world m/s, for presentation; zero outside a live play.</summary>
        private Vector2 _commandedVelocity;

        /// <summary>A decision arrived and its first tick has not been applied yet.</summary>
        private bool _isFreshCommand;

        /// <summary>
        /// Whether this is the one defender whose call branch is read. The other
        /// ten carry the branch because they share the brain, pinned to "no call".
        /// </summary>
        private bool _isDefenseCaptain;

        /// <summary>
        /// The defensive coordinator, which the middle linebacker's player creates
        /// and nobody else has. Null on every other player. Revision 16.
        /// </summary>
        internal Agent_DefensiveCoordinator Coordinator { get; private set; }
        private bool _isBlocker;

        /// <summary>
        /// Fullback or halfback — the two roles that line up in the quarterback's
        /// retreat lane and have to vacate it on a dropback.
        /// </summary>
        private bool _isBack;
        private bool _isReceiver;

        /// <summary>Reused every tick so building observations allocates nothing.</summary>
        private readonly float[] _observationBuffer =
            new float[Sensor_FootballState.OBSERVATION_SIZE];

        // Rolling play-call history behind the repetition penalty. Quarterback
        // only; every other agent allocates two small arrays it never touches,
        // which is cheaper than branching on role to avoid it.
        /// <summary>
        /// Metres of arrival damping for the CURRENT target, or 0 for a target that
        /// should be driven at flat out. Set by TargetPoint each decision, read by
        /// Steer. A field rather than a parameter because TargetPoint already
        /// returns the one value Steer takes and the branch that knows which kind of
        /// target it is are several frames deep in DefensiveTarget.
        /// </summary>
        private float _settleRadius;

        /// <summary>The scripted quarterback's call for this snap; see PlannedCall.</summary>
        private Systems_PlayCall _plannedCall;

        /// <summary>The play <see cref="_plannedCall"/> was drawn for.</summary>
        private int _plannedCallEpisode = -1;

        /// <summary>
        /// Where the quarterback reports what it was choosing between, for the
        /// broadcast's call sheet. The no-op binding in training.
        /// </summary>
        private Systems_ICallSheetSink _callSheet;

        /// <summary>The play the call sheet was last reported for.</summary>
        private int _callSheetEpisode = -1;

        private readonly float[] _callChances = new float[Systems_CallSheet.CALL_SLOTS];

        /// <summary>The play-call mask, rewritten every decision; see WriteDiscreteActionMask.</summary>
        private readonly bool[] _callMask = new bool[Agent_ActionLegality.CALL_BRANCH_SIZE];

        private readonly int[] _callCounts =
            new int[Sensor_FootballState.PLAY_CALL_BRANCH_SIZE];

        private readonly Systems_PlayCall[] _callWindow =
            new Systems_PlayCall[Systems_SimConstants.CALL_HISTORY_PLAYS];

        private int _callWindowCursor;
        private int _callWindowFilled;

        private Systems_PlayModel _play;
        private Systems_BallModel _ball;
        private Systems_BallSystem _ballSystem;
        private Systems_FieldModel _field;
        private Systems_PlayerRegistry _registry;
        private Systems_Referee _referee;

        /// <summary>
        /// The officials, told about every collision with an opponent. Null-checked
        /// for the reason <see cref="_intentSink"/> is.
        /// </summary>
        private Systems_PenaltySystem _penalties;

        /// <summary>
        /// Systems_BallModel.PossessionEpoch as of the last dense-reward tick. When it
        /// moves the ball has changed sides, been kicked or come loose, and the
        /// yardage baseline is reset rather than paid across the gap.
        /// </summary>
        private int _lastPossessionEpoch = -1;

        /// <summary>
        /// Training or Game. Read once, in Awake, for exactly one decision — see
        /// <see cref="ConfigureTrainerLink"/>. Defaults to Training, so an agent
        /// dropped into a scene with no lifetime scope behaves as it always has.
        /// </summary>
        private Systems_SimMode _simMode = Systems_SimMode.Training;

        /// <summary>
        /// Where the action vector is reported for the intent overlay to draw.
        /// Never null once Construct has run — the scope binds
        /// Systems_NullIntentSink when nothing is watching — but it stays
        /// null-checked because an agent dropped into a scene with no lifetime
        /// scope gets no Construct at all, which is a case Awake already supports.
        /// </summary>
        private Systems_IIntentSink _intentSink;

        /// <summary>
        /// Where a collision the referee does not rule on is reported, for
        /// presentation. Null-checked for the reason <see cref="_intentSink"/> is.
        /// </summary>
        private Systems_IContactSink _contactSink;

        /// <summary>
        /// Where this player says whether it got a brain and when the speed clamp
        /// fires, for the DEBUG sheet. Null-checked for the reason
        /// <see cref="_intentSink"/> is.
        /// </summary>
        private Systems_SimHealthModel _health;

        public int Id => _formationSlotIndex;

        public Systems_PlayerRole Role => _role;

        public Systems_TeamSide Side => _side;

        public Vector2 Position => _rigidbody == null ? Vector2.zero : _rigidbody.position;

        public Vector2 Velocity => _rigidbody == null ? Vector2.zero : _rigidbody.linearVelocity;

        public Vector2 Facing => _transform == null ? Vector2.up : (Vector2)_transform.up;

        public float Fatigue => _fatigue;

        /// <summary>See Systems_IPlayerHandle.Traits: the athlete in this body this snap.</summary>
        public Systems_PlayerTraits Traits => _traits;

        /// <summary>See Systems_IPlayerHandle.SetFatigue. Called by the director between snaps only.</summary>
        public void SetFatigue(float fatigue)
        {
            _fatigue = Mathf.Clamp01(fatigue);
        }

        public bool IsCarrier => _isCarrier;

        /// <summary>See Systems_IPlayerHandle.CommandedVelocity. Written each live tick in OnActionReceived.</summary>
        public Vector2 CommandedVelocity => _commandedVelocity;

        private Systems_FormationSelection _formations;

        /// <summary>
        /// The QB challenge's human (Systems_HumanControlModel): asked every
        /// decision whether he is steering this player. Disabled in every other
        /// game, and null for an agent with no lifetime scope.
        /// </summary>
        private Systems_HumanControlModel _humanControl;

        // --- A designed play's route (Systems_PlayDesign, QB challenge) --------
        //
        // Where this player lined up at the snap, and whether he has finished the
        // first leg of his route. Per play; see Systems_RouteBook.
        private int _routeEpisode = -1;
        private Vector2 _routeStart;
        private bool _routeLegComplete;

        /// <summary>
        /// How much farther than HANDOFF_RADIUS a back may be when the human clicks
        /// him for the handoff to count: the designated back then closes the rest,
        /// as on any handoff (TargetPoint's mesh branch). Five, not one: a phone
        /// player taps the back the moment the ball is snapped, while an I-form
        /// tailback is still six metres deep, and a one-metre reach turned that
        /// tap into a pitch caught behind the line instead of the handoff he asked for.
        /// </summary>
        private const float HUMAN_HANDOFF_REACH_METRES = 5f;

        /// <summary>
        /// Flight ticks before a scripted defender breaks for where the human's pass
        /// to a spot comes down (0.3 s, a defensive back's read of the throw).
        /// Until then he chases its line, as on any other pass.
        /// </summary>
        private const int DEFENDER_READ_TICKS = 15;

        /// <summary>Null for an agent with no lifetime scope, who is role-average.</summary>
        private Systems_Roster _roster;

        /// <summary>The sky this snap: a wet field takes some grip out of the drive force. Null without a scope.</summary>
        private Systems_FieldConditions _conditions;

        /// <summary>The two teams' characters: the scripted head coach's calls. Null without a scope.</summary>
        private Systems_MatchProfiles _profiles;

        /// <summary>
        /// The formations on the field this play, with a fallback for an agent that
        /// never got a Construct.
        ///
        /// CacheRole is documented as idempotent precisely because an agent dropped
        /// into a scene with no lifetime scope has to keep working, and the two
        /// places that read alignment — a linebacker's zone anchor and a cover
        /// defender's assignment — are on the per-decision path where a null
        /// reference would be a hard crash rather than a degraded heuristic. A
        /// lazily created selection answers with the base I-formation against a 4-3,
        /// which is exactly what those two call sites read before formations
        /// existed.
        /// </summary>
        private Systems_FormationSelection Formations =>
            _formations ??= new Systems_FormationSelection();

        /// <summary>
        /// Called by Systems_GameLifetimeScope's build callback, which runs from the
        /// scope's Awake at execution order -5000 — before this component's Awake.
        /// Nothing here may touch cached Unity references.
        /// </summary>
        [Inject]
        public void Construct(
            Systems_PlayModel play,
            Systems_BallModel ball,
            Systems_BallSystem ballSystem,
            Systems_FieldModel field,
            Systems_PlayerRegistry registry,
            Systems_Referee referee,
            Systems_SimMode simMode,
            Systems_IIntentSink intentSink,
            Systems_IContactSink contactSink,
            Systems_FormationSelection formations,
            Systems_Roster roster,
            Systems_SimHealthModel health,
            Systems_PenaltySystem penalties,
            Systems_ICallSheetSink callSheet,
            Systems_HumanControlModel humanControl,
            Systems_FieldConditions conditions,
            Systems_MatchProfiles profiles)
        {
            _profiles = profiles;
            _conditions = conditions;
            _humanControl = humanControl;
            _callSheet = callSheet;
            _health = health;
            _roster = roster;
            _penalties = penalties;
            _play = play;
            _ball = ball;
            _ballSystem = ballSystem;
            _field = field;
            _registry = registry;
            _referee = referee;
            _simMode = simMode;
            _intentSink = intentSink;
            _contactSink = contactSink;
            _formations = formations;

            // Before Register, not after: the registry hands this instance to the
            // rest of the graph, and Role and Side are cached fields now rather
            // than live lookups. A reader between here and Awake would otherwise
            // see the enum's default value, which is a real role (Quarterback) and
            // so fails silently rather than loudly.
            CacheRole();
            registry.Register(_formationSlotIndex, this);
        }

        /// <summary>
        /// Idempotent. Called from Construct and again from Awake, because an agent
        /// dropped into a scene with no lifetime scope never gets a Construct.
        /// </summary>
        private void CacheRole()
        {
            _role = Systems_Formation.RoleFor(_formationSlotIndex);
            _side = Systems_RoleTable.SideOf(_role);
        }

        protected override void Awake()
        {
            // Configure the brain BEFORE Agent.Awake rather than after.
            //
            // Every one of the 22 BehaviorParameters in the scene serializes the
            // component default — zero continuous actions and one discrete branch
            // of size one — and this component replaces that at runtime from the
            // formation slot. Doing it before the base call means the actuator
            // manager, the policy and the BrainParameters sent over the wire to
            // Python are all built from one spec, instead of relying on the exact
            // point in Agent's initialisation at which each of them reads it.
            //
            // Ordering was NOT the cause of the `ArgumentException: length` flood
            // seen while bringing football_base04 up. That came from running this
            // scene with no trainer attached: all 22 agents had BehaviorType
            // Default with a stale Football_v01 .onnx assigned, so ML-Agents fell
            // back to inference against a 25-observation, 2-continuous-action brain
            // and the shapes could not line up. With a trainer connected the policy
            // is remote and the assigned model is ignored, which is why training
            // ran clean either way.
            //
            // That flood cannot recur: ConfigureBrain below now assigns the model
            // from Agent_BrainRegistry unconditionally, overwriting whatever the
            // scene serialized, and Football_v01 has been deleted outright.
            CacheRole();
            _hasQuarterbackActions =
                Systems_RoleTable.HasQuarterbackActions(Systems_RoleTable.BrainOf(_role));
            _isDefenseCaptain =
                _formationSlotIndex == Systems_FormationBook.DEFENSIVE_CAPTAIN_SLOT_INDEX;

            // Before base.Awake, which is where Agent registers the communicator.
            ConfigureTrainerLink();
            ConfigureBrain();

            // Agent.Awake registers the RPC communicator. Hiding it instead of
            // overriding leaves that registration to the Academy alone, which
            // happens to work but is not what ML-Agents intends.
            base.Awake();

            _transform = transform;
            _rigidbody = GetComponent<Rigidbody2D>();

            _driveStatKey = "Control/Drive/" + _role;
            _driveSaturationStatKey = "Control/DriveSaturation/" + _role;

            // Per BRAIN, not per role: every environment stat reaches every
            // behavior's event file, so the brain has to be in the key.
            string ledgerPrefix = "Reward/"
                + Systems_RoleTable.BehaviorNameOf(Systems_RoleTable.BrainOf(_role)) + "/";
            _ledgerProgressKey = ledgerPrefix + "Progress";
            _ledgerRoleKey = ledgerPrefix + "Role";
            _ledgerCallKey = ledgerPrefix + "Call";
            _ledgerTerminalKey = ledgerPrefix + "Terminal";
            _ledgerShapingShareKey = ledgerPrefix + "ShapingShare";
            _ledgerPenaltyKeys = new Reward_Penalty.LedgerKeys(ledgerPrefix);
            _statSink = (key, value) => Academy.Instance.StatsRecorder.Add(key, value);

            Reward_PenaltyWeights penaltyAsset =
                Resources.Load<Reward_PenaltyWeights>(Reward_PenaltyWeights.RESOURCE_PATH);
            _penaltyWeights = penaltyAsset != null
                ? penaltyAsset.ToWeights()
                : Reward_Penalty.Weights.Defaults;
            _isBlocker = Reward_Role.IsBlocker(_role);
            _isReceiver = Reward_Role.IsReceiver(_role);
            _isBack = _role == Systems_PlayerRole.Fullback
                || _role == Systems_PlayerRole.RunningBack;

            // Team tint is authored in the scene; cache it so the carrier
            // highlight can be reverted to exactly what it was.
            _spriteRenderer = GetComponent<SpriteRenderer>();
            if (_spriteRenderer != null)
            {
                _teamColor = _spriteRenderer.color;
            }

            // Field geometry is pure configuration with no mutable state, so a
            // local instance is equivalent to the injected singleton. Having one
            // guarantees CollectObservations always emits a full vector, even if
            // this agent was dropped into a scene with no lifetime scope.
            if (_field == null)
            {
                _field = new Systems_FieldModel();
            }

            ConfigureBody();
        }

        /// <summary>
        /// The middle linebacker's player builds the defensive coordinator — once,
        /// after every Awake and every injection, so the Academy is already set up
        /// for this mode and the play model is in hand. Revision 16.
        /// </summary>
        private void Start()
        {
            if (_isDefenseCaptain && Coordinator == null && _play != null)
            {
                Coordinator = Agent_DefensiveCoordinator.Create(
                    transform, _play, Formations, _callSheet);
            }
        }

        /// <summary>
        /// Dynamics are set from code rather than serialized in the scene. A scene
        /// edit that quietly changed mass or damping would mean every existing
        /// .onnx is evaluated against different dynamics than it was fitted
        /// against (CLAUDE.md section 2).
        /// </summary>
        private void ConfigureBody()
        {
            // Top-down view: the field is the XY plane, so there is no gravity to
            // fall under. CLAUDE.md's -9.81 applies to side-on articulated bodies.
            _rigidbody.gravityScale = 0f;

            // Mass is per role now. It was a flat 100 kg for everyone through
            // base03, which meant a 92 kg corner and a 140 kg guard carried
            // identical momentum into a collision and the pileup was decided
            // purely by who happened to be moving faster.
            //
            // And per player since revision 14. Role-average here; the director's
            // first ResetTo applies this player's own traits before any snap.
            ApplyTraits(default);
            _rigidbody.linearDamping = Systems_RoleTable.LinearDampingOf(_role);
            _rigidbody.angularDamping = Systems_SimConstants.ANGULAR_DAMPING;
            _rigidbody.collisionDetectionMode = CollisionDetectionMode2D.Continuous;
            _rigidbody.interpolation = RigidbodyInterpolation2D.None;
            _rigidbody.sleepMode = RigidbodySleepMode2D.NeverSleep;

            // The scene ships these bodies with FreezeRotation set. Steering is
            // applied as torque, so leaving that constraint on would silently
            // discard half of every action the policy takes.
            _rigidbody.constraints = RigidbodyConstraints2D.None;
        }

        /// <summary>
        /// Mass, top speed and the two forces derived from them, for one athlete.
        /// The only writer of any of the four.
        /// </summary>
        private void ApplyTraits(Systems_PlayerTraits traits)
        {
            _traits = traits;
            _topSpeed = Systems_RoleTable.TopSpeedOf(_role, traits);
            _driveForce = Systems_RoleTable.DriveForceOf(_role, traits)
                * (_conditions == null ? 1f : _conditions.TractionScale);
            _steerTorque = Systems_RoleTable.SteerTorqueOf(_role, traits);
            _rigidbody.mass = Systems_RoleTable.MassOf(_role, traits);
        }

        /// <summary>
        /// Decides whether ML-Agents may go looking for a trainer at all.
        ///
        /// WHY: the Academy opens a gRPC connection to port 5004 the first time any
        /// Agent initialises, and when nothing is listening it blocks until the
        /// connect times out. Measured on this project that is about 4.3 seconds —
        /// 4.3 seconds of frozen, empty field after a player taps PLAY, on every
        /// single launch of a shipped game that has no trainer and never will. The
        /// only trace of it is an informational log about performing inference
        /// instead, which reads as routine.
        ///
        /// Set from the scene's own mode rather than probed, and set in BOTH
        /// directions rather than only switched off. A one-way switch would survive
        /// "Enter Play Mode without domain reload" and silently prevent the next
        /// training run in the same editor session from ever reaching mlagents-learn
        /// — a far worse bug than the one being fixed. Writing it every time makes
        /// the last scene loaded authoritative.
        ///
        /// Must run before base.Awake: the flag has no effect once the Academy has
        /// initialised, and Agent.Awake is what initialises it.
        /// </summary>
        private void ConfigureTrainerLink()
        {
            CommunicatorFactory.Enabled = _simMode != Systems_SimMode.Game;
        }

        private void ConfigureBrain()
        {
            Systems_BrainGroup group = Systems_RoleTable.BrainOf(_role);

            BehaviorParameters behaviorParameters = GetComponent<BehaviorParameters>();
            behaviorParameters.BehaviorName = Systems_RoleTable.BehaviorNameOf(group);
            behaviorParameters.TeamId = (int)_side;
            behaviorParameters.BrainParameters.VectorObservationSize =
                Sensor_FootballState.OBSERVATION_SIZE;
            behaviorParameters.BrainParameters.NumStackedVectorObservations = 1;

            // Only the quarterback's brain carries the play call, the throw trigger
            // and the aim vector. Every other brain is two continuous outputs, so
            // no policy spends capacity learning to ignore dimensions it can never
            // use — which is what the four backs and receivers sharing the
            // quarterback's action space were doing through base03.
            //
            // Branch 0 is PLAY_CALL_BRANCH_SIZE wide, not PLAY_CALL_SLOTS: index 0
            // is "no call yet" and maps to Systems_PlayCall.None.
            //
            // Built by Agent_ActionContract rather than inline, so the promotion
            // gate and the contract tests read the shape from the same place the
            // scene does.
            behaviorParameters.BrainParameters.ActionSpec = Agent_ActionContract.For(group);

            // The model is assigned here for the same reason the name and the
            // action spec are: so that nothing in a scene file can contradict the
            // contract. It used to be the one field left to hand-wiring, and the
            // result was a quarterback bound to a two-continuous-action brain
            // throwing ArgumentException out of ActuatorManager on every tick.
            //
            // A null model is a valid, supported outcome — ML-Agents runs
            // Heuristic instead, which is a playable game. See Agent_BrainTable.
            behaviorParameters.Model = Agent_BrainRegistry.ModelFor(group);

            if (_health != null)
            {
                _health.ReportBrain(
                    behaviorParameters.Model != null, Agent_BrainRegistry.RefusalReason());
            }

            // The rays, for the same reason as everything above: the scene used to
            // author them and the promotion gate used to read them back out of the
            // scene file. See Sensor_RayContract. Called from Awake, so before the
            // Agent builds its sensors in OnEnable — RaysPerDirection is fixed then.
            RayPerceptionSensorComponent2D[] rays =
                GetComponentsInChildren<RayPerceptionSensorComponent2D>(true);

            for (int rayIndex = 0; rayIndex < rays.Length; rayIndex++)
            {
                Sensor_RayContract.Apply(rays[rayIndex]);
            }

            // On its own layer, so the rays and the collision matrix can name the
            // players rather than "everything". Set here rather than trusted from
            // the scene for the same reason as the rays.
            int playerLayer = LayerMask.NameToLayer(Sensor_RayContract.PLAYER_LAYER);

            if (playerLayer >= 0)
            {
                gameObject.layer = playerLayer;
            }

            DecisionRequester decisionRequester = GetComponent<DecisionRequester>();
            decisionRequester.DecisionPeriod = Systems_SimConstants.DECISION_PERIOD;
            decisionRequester.TakeActionsBetweenDecisions = true;
        }

        /// <summary>
        /// Deliberately empty. Systems_EpisodeDirector repositions all 22 players
        /// together after ending every episode, so 22 independent OnEpisodeBegin
        /// calls cannot half-reset the formation in an arbitrary order.
        /// </summary>
        public override void OnEpisodeBegin()
        {
        }

        public override void CollectObservations(VectorSensor sensor)
        {
            // The frame the velocity command of this decision is read in: the
            // body's, as the observations below are written (revision 17).
            _commandFrameUp = Facing;
            _isFreshCommand = true;

            Vector2 position = Position;
            bool hasPlay = _play != null;
            bool hasBall = _ball != null;

            Sensor_FootballState.Write(
                _observationBuffer,
                _field,
                _role,
                _traits,
                position,
                Velocity,
                _rigidbody == null ? 0f : _rigidbody.rotation,
                _rigidbody == null ? 0f : _rigidbody.angularVelocity,
                _fatigue,
                _isCarrier,
                hasBall ? _ball.Position : position,
                hasBall ? _ball.Velocity : Vector2.zero,
                hasBall ? _ball.State : Systems_BallState.Held,
                hasPlay ? _play.Call : Systems_PlayCall.None,
                hasPlay ? _play.LineOfScrimmageY : 0f,
                hasPlay ? _play.Down : 1,
                hasPlay ? _play.YardsToGo : Systems_GameRules.YARDS_TO_GAIN,
                hasPlay ? _play.PhysicsTick : 0,
                hasBall && _ball.IsKicked ? _ball.Height : 0f,
                PossessionRelativeToMe(),
                hasPlay ? _play.Kind : Systems_PlayKind.Scrimmage,
                hasPlay && _play.Phase == Systems_PlayPhase.PreSnap);

            for (int i = 0; i < _observationBuffer.Length; i++)
            {
                if (!float.IsFinite(_observationBuffer[i]))
                {
                    _observationBuffer[i] = 0f;
                    _health?.CountNanInf();
                }
            }

            sensor.AddObservation(_observationBuffer);
        }

        /// <summary>Appends zero-initialized trailing observation inputs without reordering existing indices.</summary>
        public static void AppendZeroInitObservations(VectorSensor sensor, float[] baseObs, int zeroTailCount)
        {
            if (baseObs != null)
            {
                sensor.AddObservation(baseObs);
            }

            for (int i = 0; i < zeroTailCount; i++)
            {
                sensor.AddObservation(0f);
            }
        }

        /// <summary>
        /// +1 when my side has the ball in its hands, -1 when the other side does, 0
        /// when it is in the air or on the ground.
        /// </summary>
        private float PossessionRelativeToMe()
        {
            if (_ball == null || !_ball.IsHeld)
            {
                return 0f;
            }

            return _ball.PossessingSide == _side ? 1f : -1f;
        }

        /// <summary>
        /// Makes the kicking calls illegal everywhere they would be absurd, which is
        /// how the quarterback learns WHEN to use them rather than only that they
        /// exist.
        ///
        /// Masking rather than reward shaping, for two reasons. A punt on first down
        /// is not a bad decision to be discouraged, it is not a decision at all, and
        /// a policy should never spend exploration on it. And a field goal from
        /// eighty yards is not a choice with a poor expected value — it cannot
        /// happen, so letting the network propose it only teaches it to associate the
        /// action with a penalty it would never have collected on a real field.
        ///
        /// Only the quarterback has this branch; every other brain is continuous-only
        /// and never reaches here.
        ///
        /// REVISION 10 MASKS EVERY DECISION THAT CANNOT MATTER, NOT ONLY THE KICKS.
        ///
        /// The call branch is read on exactly one decision per play — the one whose
        /// actions reach DROPBACK_TICKS — and ignored on every other. Leaving it free
        /// everywhere meant ~119 of a play's 120 call samples were noise that PPO
        /// still credited with the play's advantage. Outside the latch window it is
        /// now pinned to None, so those samples have probability 1 and carry no
        /// gradient; inside it None is masked, so the call cannot be deferred past
        /// the dropback by choosing "nothing yet". None stays the decode of a zeroed
        /// buffer either way — a mask changes what is sampled, not what is stored.
        ///
        /// The throw trigger is enabled only when HandleQuarterback would honour it,
        /// through the same predicate (CanReleasePass), so a policy no longer spends
        /// exploration on throws that are silently refused.
        /// </summary>
        public override void WriteDiscreteActionMask(IDiscreteActionMask actionMask)
        {
            if (_play == null)
            {
                return;
            }

            if (!_hasQuarterbackActions)
            {
                // Revision 14: everybody but the quarterback can pitch, and only
                // while carrying with somebody to pitch to.
                actionMask.SetActionEnabled(LATERAL_BRANCH, LATERAL_PITCH, CanLateral());

                return;
            }

            // Revision 17: the one authority both this mask and the handlers read,
            // where Agent_ActionLegalityTests can hold them to each other.
            Agent_ActionLegality.WriteCallMask(_play, _callMask);

            for (int callIndex = 0; callIndex < _callMask.Length; callIndex++)
            {
                actionMask.SetActionEnabled(PLAY_CALL_BRANCH, callIndex, _callMask[callIndex]);
            }

            actionMask.SetActionEnabled(
                THROW_BRANCH, THROW_RELEASE, CanReleasePass() || CanLateral());
        }

        /// <summary>See <see cref="Agent_ActionLegality.CanLateral"/>.</summary>
        private bool CanLateral()
        {
            return Agent_ActionLegality.CanLateral(_play, _ball, _ballSystem, this);
        }

        /// <summary>See <see cref="Agent_ActionLegality.CanReleasePass"/>.</summary>
        private bool CanReleasePass()
        {
            return Agent_ActionLegality.CanReleasePass(_play, _ball, this);
        }

        private bool IsInFieldGoalRange()
        {
            return Agent_ActionLegality.IsInFieldGoalRange(_play);
        }

        public override void OnActionReceived(ActionBuffers actions)
        {
            if (!_inferenceChecked)
            {
                _inferenceChecked = true;
                Agent_InferenceLog.OnFirstAction(GetComponent<BehaviorParameters>());
            }

            if (_play == null)
            {
                return;
            }

            _commandedVelocity = Vector2.zero;

            // BEFORE THE SNAP NOTHING MOVES (revision 14) — the bodies are set, and
            // the only decision anybody can make is the quarterback's kick-or-go. The
            // front is the coordinator's (Agent_DefensiveCoordinator).
            // See Systems_SimConstants.PRESNAP_TICKS for why the bodies are frozen
            // rather than driven.
            if (_play.Phase == Systems_PlayPhase.PreSnap)
            {
                if (_hasQuarterbackActions)
                {
                    HandlePreSnapCall(actions);
                    ReportCallSheet();
                }


                return;
            }

            if (_play.Phase != Systems_PlayPhase.Live)
            {
                return;
            }

            // THE HUMAN OVERRIDES WHATEVER DECIDED THIS STEP. His commands used to be
            // written only from Heuristic, which ML-Agents never calls for an agent
            // that has a model, so once a brain was promoted the QB challenge's
            // quarterback played himself: taps were ignored and a double tap's pass
            // sat queued all play. Written here, every step, the same buffer is
            // judged by the same handlers below whether a brain or the script
            // filled it.
            if (IsHumanControlled())
            {
                OverrideWithHuman(actions);
            }

            ActionSegment<float> continuous = actions.ContinuousActions;

            float cx = continuous[0];
            float cy = continuous[1];
            if (!float.IsFinite(cx)) { cx = 0f; _health?.CountNanInf(); }
            if (!float.IsFinite(cy)) { cy = 0f; _health?.CountNanInf(); }

            // REVISION 17: A VELOCITY, NOT A THROTTLE AND A TORQUE. Forward and
            // leftward in the frame the observations were written in, resolved into
            // the same drive and torque as ever. See Agent_VelocityController.
            Vector2 command = new Vector2(
                Mathf.Clamp(cx, -1f, 1f), Mathf.Clamp(cy, -1f, 1f));

            Agent_VelocityController.Resolve(
                command, _commandFrameUp, Facing, Velocity, _topSpeed,
                out float drive, out float steer);

            // Read before AccumulateCommandJerk moves the baseline: the action
            // jitter penalty is charged once per decision, on its first tick.
            float commandStep = _isFreshCommand ? (command - _previousCommand).magnitude : 0f;

            AccumulateCommandJerk(command);
            _commandedVelocity = CommandInWorld(command);

            float fatigueScale = 1f - (_fatigue * Systems_SimConstants.FATIGUE_MAX_PENALTY);
            float driveForce = drive * _driveForce * fatigueScale;
            float turnGripScale = _simMode == Systems_SimMode.Game
                ? Systems_BiomechanicsModel.SteerAuthorityScale(
                    _role, _traits, Velocity.magnitude,
                    _conditions == null ? 1f : _conditions.TractionScale)
                : 1f;
            float steerTorque = steer * _steerTorque * fatigueScale * turnGripScale;

            _rigidbody.AddForce(_transform.up * driveForce);
            _rigidbody.AddTorque(steerTorque);

            if (_hasQuarterbackActions)
            {
                HandleQuarterback(actions);
            }
            else
            {
                HandlePitch(actions);
            }

            ReportIntent(actions, drive, steer);

            AccumulateFatigue(driveForce, steerTorque);
            AccumulateControlEffort(driveForce, steerTorque, steer, drive);
            ChargeControlPenalties(driveForce, steerTorque, commandStep);
            ClampSpeed();
            AwardDenseRewards();
        }

        /// <summary>
        /// Hands the action vector to presentation, unchanged.
        ///
        /// AFTER HandleQuarterback, NOT BEFORE, so an overlay drawn from this sees
        /// the same latched play call the rest of the frame will. The values
        /// reported are the CLAMPED drive and steer that were actually applied to
        /// the rigidbody rather than the raw buffer, because an arrow drawn from a
        /// policy's unclamped 3.4 would be three times longer than the force it
        /// produced.
        ///
        /// The throw flag is the policy's REQUEST, not the throw. Since revision 10
        /// the mask (CanReleasePass) stops a trained brain asking for an illegal
        /// one at decision time, so a lit flag that produced no throw now means the
        /// situation changed between decisions — the ball came loose or the
        /// quarterback crossed the line on a repeated action — which is still worth
        /// being able to see. Under Heuristic the mask does not apply at all.
        ///
        /// Costs one struct copy per player per decision. The array store behind
        /// the interface is the whole implementation in a game and an empty method
        /// in training (Systems_NullIntentSink).
        /// </summary>
        private void ReportIntent(ActionBuffers actions, float drive, float steer)
        {
            if (_intentSink == null)
            {
                return;
            }

            Vector2 aim = Vector2.zero;
            bool throwArmed = false;

            if (_hasQuarterbackActions)
            {
                ActionSegment<float> continuous = actions.ContinuousActions;
                aim = new Vector2(continuous[2], continuous[3]);
                throwArmed = actions.DiscreteActions[THROW_BRANCH] == THROW_RELEASE;
            }

            _intentSink.Write(
                _formationSlotIndex,
                new Systems_PlayerIntent(
                    drive,
                    steer,
                    _transform.up,
                    aim,
                    _hasQuarterbackActions,
                    throwArmed,
                    _play.PhysicsTick));
        }

        /// <summary>
        /// What the quarterback is choosing between this snap, for the broadcast's
        /// call sheet: once a play, after the kick window has closed so a kick is
        /// already off the table, and only on a snap with a live call.
        ///
        /// The scripted quarterback's chances are Agent_PlayCaller's own, worked
        /// out exactly from the same inputs ChooseCall hands it — including
        /// IsDeepShotPlay, so a deep-shot snap shows the deep pass. A trained
        /// quarterback's are not sampled: its observation is the full 50-float
        /// state plus two ray sensors, which a second worker would have to rebuild
        /// by hand, so the sheet shows its call once it latches and says so.
        /// </summary>
        private void ReportCallSheet()
        {
            if (_callSheet == null
                || !_callSheet.Available
                || _callSheetEpisode == _play.EpisodeIndex
                || _play.PreSnapTick < Systems_SimConstants.KICK_CALL_WINDOW_TICKS
                || !_play.Kind.HasLiveCall())
            {
                return;
            }

            _callSheetEpisode = _play.EpisodeIndex;

            // The QB challenge: the human picked it, and the script's odds would be
            // a forecast of a call nobody is making.
            if (_humanControl != null && _humanControl.HumanOnOffense)
            {
                _callSheet.ReportOffense(_play.EpisodeIndex, null, Systems_CallSource.Human);
                return;
            }

            BehaviorParameters behaviorParameters = GetComponent<BehaviorParameters>();
            bool scripted = behaviorParameters == null
                || behaviorParameters.Model == null
                || behaviorParameters.IsInHeuristicMode();

            if (!scripted)
            {
                _callSheet.ReportOffense(_play.EpisodeIndex, null, Systems_CallSource.Policy);
                return;
            }

            Agent_PlayCaller.Chances(
                _play.Down,
                _play.YardsToGo,
                Systems_FieldModel.YardsToAttackingGoal(Position.y),
                IsDeepShotPlay(),
                _callChances);

            _callSheet.ReportOffense(_play.EpisodeIndex, _callChances, Systems_CallSource.Scripted);
        }

        /// <summary>
        /// The kick-or-go call, before the snap, on fourth down. Anything but a kick
        /// is refused by Systems_PlayModel.LatchCall in this window.
        ///
        /// NOT ON A HUMAN DOWN. There the kick is a card he picks
        /// (Systems_QbChallengeSystem.ApplyPick). Heuristic already stayed quiet,
        /// but a promoted Quarterback brain does not run Heuristic, and its
        /// pre-snap PUNT latched before he had chosen: every other card in his
        /// hand then did nothing when tapped.
        /// </summary>
        private void HandlePreSnapCall(ActionBuffers actions)
        {
            if (!_play.CanCallKick || IsHumanDown())
            {
                return;
            }

            _play.LatchCall((Systems_PlayCall)actions.DiscreteActions[PLAY_CALL_BRANCH]);

            if (_play.CallIsLatched)
            {
                ChargeCallRepetition(_play.Call);
            }
        }

        /// <summary>A carrier who asks to pitch it, and can, does.</summary>
        private void HandlePitch(ActionBuffers actions)
        {
            if (actions.DiscreteActions[LATERAL_BRANCH] != LATERAL_PITCH || !CanLateral())
            {
                return;
            }

            _ballSystem.TryLateral(this, Vector2.zero);
        }

        /// <summary>
        /// The quarterback commits to a call on its first decision after the snap
        /// and then executes it. The call is latched by the model, so anything sent
        /// on later steps is ignored.
        /// </summary>
        private void HandleQuarterback(ActionBuffers actions)
        {
            ActionSegment<int> discrete = actions.DiscreteActions;

            // Index 0 of the branch means "no call yet" and casts to
            // Systems_PlayCall.None, which LatchCall rejects. That is the entire
            // guard, and it holds regardless of timing.
            //
            // What it replaces: the branch was four wide, the agent added one to
            // the index, and so a ZERO — which is what ML-Agents stores between
            // EndEpisode and the next decision — decoded to a deliberate
            // KeepQuarterback. The old defence was to wait DECISION_PERIOD physics
            // ticks before latching, which assumes the Academy's step counter lines
            // up with an episode boundary the director chose independently. In
            // football_base03 the quarterback latched Keep on 8 of 8 instrumented
            // plays and possession never changed hands once.
            // The dropback. Nothing is committed until the quarterback has had
            // DROPBACK_TICKS to retreat and read the rush — before that, whatever
            // the policy emits on branch 0 is ignored, exactly as index 0 is.
            // Committing on the first decision step meant choosing off the pre-snap
            // alignment alone; see Systems_SimConstants.DROPBACK_TICKS.
            // A human quarterback commits the moment he acts — the handoff, the
            // throw, the pitch, crossing the line — not at the dropback: there is no
            // dropback to wait for when a person is reading the field.
            if (!_play.CallIsLatched
                && (_play.PhysicsTick >= Systems_SimConstants.DROPBACK_TICKS || IsHumanControlled()))
            {
                _play.LatchCall((Systems_PlayCall)discrete[0]);

                // Priced the moment the call is committed, not at the whistle, so
                // the penalty lands on the decision that earned it rather than
                // being smeared across whatever the play then did.
                if (_play.CallIsLatched)
                {
                    ChargeCallRepetition(_play.Call);
                }
            }

            // Still checked here although the mask already enforces it: the mask is
            // written once per decision and the action is repeated for the ticks in
            // between, so the ball can change hands or the quarterback cross the line
            // after the mask was computed.
            //
            // The line-of-scrimmage clause went unnoticed for a long time because the
            // scripted quarterback holds the pocket (IsHoldingThePocket) and never
            // crosses the line while the throw window is open; a trained policy is
            // under no such habit and would find it.
            if (discrete[THROW_BRANCH] != THROW_RELEASE)
            {
                return;
            }

            ActionSegment<float> continuous = actions.ContinuousActions;
            Vector2 aim = new Vector2(continuous[2], continuous[3]);

            if (CanReleasePass())
            {
                _ballSystem.Throw(this, aim, Mathf.Clamp01(aim.magnitude));
                return;
            }

            // NO PASS ON — A PITCH, IF THERE IS A MAN TO PITCH TO (revision 14). The
            // option, a fake punt, a scramble that runs out of room.
            //
            // Along the aim, or to the nearest trailing man if nobody is along it
            // (revision 17): the mask enabled this release on CanLateral, which
            // looks for the nearest, so the release has to be able to find him.
            if (CanLateral())
            {
                Agent_ActionLegality.TryPitch(_ballSystem, this, aim);
            }
        }

        /// <summary>
        /// One tick of the control-effort KPIs. Every term is dimensionless and
        /// already in a bounded range, so the episode mean is directly comparable
        /// between a lineman and a receiver despite their very different forces.
        ///
        /// <paramref name="steerCommand"/> is the CLAMPED steer action rather than
        /// the torque, because jerk is a property of what the policy asked for. A
        /// policy alternating -1, +1, -1 every tick scores 2.0 here while its mean
        /// torque is ~0 — which is the whole point, and the reason mean effort
        /// alone cannot see chatter.
        /// </summary>
        private void AccumulateControlEffort(
            float driveForce, float steerTorque, float steerCommand, float driveCommand)
        {
            _effortSum += (Mathf.Abs(driveForce) / _driveForce)
                + (Mathf.Abs(steerTorque) / _steerTorque);

            _steerJerkSum += Mathf.Abs(steerCommand - _previousSteerCommand);
            _previousSteerCommand = steerCommand;

            _speedSum += Mathf.Clamp01(
                _rigidbody.linearVelocity.magnitude / _topSpeed);

            float driveSize = Mathf.Abs(driveCommand);
            _driveCommandSum += driveSize;

            if (driveSize >= DRIVE_SATURATION_THRESHOLD)
            {
                _driveSaturatedTicks++;
            }

            _effortTicks++;
        }

        /// <summary>
        /// Once per decision, on its first applied tick: how far the command moved
        /// from the previous decision's. A play's first decision is measured from
        /// standing, which is honest — starting to run IS a change of command.
        /// </summary>
        private void AccumulateCommandJerk(Vector2 command)
        {
            if (!_isFreshCommand)
            {
                return;
            }

            _isFreshCommand = false;
            _commandJerkSum += (command - _previousCommand).magnitude;
            _previousCommand = command;
            _commandDecisions++;
        }

        /// <summary>
        /// Writes the control-effort KPIs for the play that just ended, then clears
        /// them for the next one.
        ///
        /// Guarded on the communicator, not on a scene check: these series exist to
        /// be read in TensorBoard, and a played game has no trainer to report to.
        /// That is the same reason Agent_Telemetry is placed only in
        /// SCN_TRAIN_FOOTBALL — but this code lives on all 22 players in every
        /// scene, so it needs the guard rather than the placement.
        /// </summary>
        private void FlushControlEffort()
        {
            if (_effortTicks <= 0)
            {
                return;
            }

            if (Academy.IsInitialized && Academy.Instance.IsCommunicatorOn)
            {
                StatsRecorder stats = Academy.Instance.StatsRecorder;
                float ticks = _effortTicks;

                // Mean applied load per tick, in units of this role's own maximum.
                // 0 is coasting, 2 is full drive and full steer simultaneously.
                stats.Add("Control/Effort", _effortSum / ticks);

                // Mean tick-to-tick change in the steer command. Smooth steering is
                // near 0; full-scale chatter approaches 2.
                stats.Add("Control/SteerJerk", _steerJerkSum / ticks);

                // Mean change in the velocity command between decisions, 0 to 2.8.
                if (_commandDecisions > 0)
                {
                    stats.Add("Control/CommandJerk", _commandJerkSum / _commandDecisions);
                }

                // Mean speed as a fraction of this role's top speed. The closest
                // thing here to velocity tracking: it says whether players are
                // actually running or milling about.
                stats.Add("Control/SpeedUtilization", _speedSum / ticks);

                // How often the pileup-explosion guard fired. Should be ~0; a
                // nonzero value means the solver is blowing contacts apart and the
                // dynamics are not the ones any policy was fitted against.
                stats.Add("Control/SpeedClampRate", _speedClampHits / ticks);

                stats.Add("Control/Fatigue", _fatigue);

                // Per role: mean |drive| in [0, 1], and the share of ticks it was
                // at the rail. Keys are built once in Awake.
                stats.Add(_driveStatKey, _driveCommandSum / ticks);
                stats.Add(_driveSaturationStatKey, _driveSaturatedTicks / ticks);
            }

            _effortSum = 0f;
            _steerJerkSum = 0f;
            _speedSum = 0f;
            _previousSteerCommand = 0f;
            _effortTicks = 0;
            _commandJerkSum = 0f;
            _commandDecisions = 0;
            _previousCommand = Vector2.zero;
            _speedClampHits = 0;
            _driveCommandSum = 0f;
            _driveSaturatedTicks = 0;
        }

        /// <summary>
        /// Load comes from APPLIED FORCE, never from the action vector. A player
        /// braced against a block is a near-zero action at near-maximum force, and
        /// reading the action would score that as resting (CLAUDE.md section 2).
        ///
        /// Each term is divided by this role's own maximum, so load is
        /// dimensionless and lands in [0, 3]. The previous form summed newtons and
        /// newton-metres directly, which is not a quantity, and the constants it
        /// was scaled by could not accumulate against the recovery rate at all —
        /// fatigue was pinned at zero for the whole of base01 through base03.
        /// </summary>
        private void AccumulateFatigue(float driveForce, float steerTorque)
        {
            // The third term is what the first two could never see. They are the
            // action times a constant, so a lineman held in a block he is not
            // driving into contributed nothing — the bracing case the summary
            // above is about. The impulse is what the solver resolved against this
            // body over the last step; over the step length it is a force, and
            // over this role's own drive force it is the same unit as the others.
            float contactLoad = Mathf.Min(
                _contactImpulse / (Time.fixedDeltaTime * _driveForce),
                Systems_SimConstants.FATIGUE_CONTACT_LOAD_MAX);

            _contactImpulse = 0f;

            float driveLoad = Mathf.Abs(driveForce) / _driveForce;
            float steerLoad = Mathf.Abs(steerTorque) / _steerTorque;
            float load = driveLoad + steerLoad + contactLoad;

            // Read by the DEBUG sheet only, to check the claim above at run time:
            // that the contact term is actually carrying load. Nothing reads it
            // back into the simulation.
            if (_health != null)
            {
                _health.RecordLoad(driveLoad, steerLoad, contactLoad);
            }

            _fatigue += load
                * Systems_SimConstants.FATIGUE_GAIN_PER_UNIT_LOAD
                * Time.fixedDeltaTime;
            _fatigue -= Systems_SimConstants.FATIGUE_RECOVERY_PER_SECOND * Time.fixedDeltaTime;
            _fatigue = Mathf.Clamp01(_fatigue);
        }

        /// <summary>
        /// What this body was paid over one play, for the TAB overlay: once per
        /// play, whichever of EndEpisodeNow (training) or the next play's first
        /// tick (a played game) gets there first.
        /// </summary>
        private void ReportPlayReward(int episode)
        {
            if (_health == null || episode == _rewardReportedEpisode)
            {
                return;
            }

            float total = GetCumulativeReward();
            _health.RecordEpisodeReward(episode, total - _rewardAtPlayStart);
            _rewardAtPlayStart = total;
            _rewardReportedEpisode = episode;
        }

        /// <summary>The spin a penalty is measured against: one full turn a second, in radians.</summary>
        private const float PENALTY_SPIN_SCALE = 2f * Mathf.PI;

        /// <summary>A term's input is capped here, so one solver blow-up cannot dominate a play.</summary>
        private const float PENALTY_INPUT_CAP = 2f;

        /// <summary>Lifetime sum of each control penalty this body has been charged.</summary>
        internal Reward_Penalty.Terms PenaltyTotals => new Reward_Penalty.Terms(
            _penaltyEffortTotal, _penaltySpinTotal, _penaltyJitterTotal, _penaltySlideTotal);

        /// <summary>
        /// The four control penalties (Reward_Penalty): torque, spin, action jitter
        /// and sliding across the facing, charged every live tick with the weights
        /// in the PoFootballRewardPenalties asset (jitter on a decision's first tick).
        /// </summary>
        private void ChargeControlPenalties(float driveForce, float steerTorque, float commandStep)
        {
            float driveLoad = Mathf.Min(Mathf.Abs(driveForce) / _driveForce, PENALTY_INPUT_CAP);
            float steerLoad = Mathf.Min(Mathf.Abs(steerTorque) / _steerTorque, PENALTY_INPUT_CAP);
            float spin = Mathf.Min(
                Mathf.Abs(_rigidbody.angularVelocity) * Mathf.Deg2Rad / PENALTY_SPIN_SCALE,
                PENALTY_INPUT_CAP);
            Vector2 velocity = _rigidbody.linearVelocity;
            Vector2 facing = _transform.up;
            float across = Mathf.Abs((velocity.x * facing.y) - (velocity.y * facing.x));
            float slip = Mathf.Min(across / Mathf.Max(_topSpeed, 0.01f), PENALTY_INPUT_CAP);

            Reward_Penalty.Terms terms = Reward_Penalty.PerTick(
                in _penaltyWeights, driveLoad, steerLoad, spin, commandStep, slip);

            float total = terms.Total;
            AddReward(total);
            _penaltyRewardSum += total;
            _penaltyPlay = _penaltyPlay.Plus(in terms);
            _penaltyEffortTotal += terms.Effort;
            _penaltySpinTotal += terms.AngularVelocity;
            _penaltyJitterTotal += terms.ActionJitter;
            _penaltySlideTotal += terms.Slide;

            if (_health != null)
            {
                _health.RecordPenalties(terms.Effort, terms.AngularVelocity, terms.ActionJitter, terms.Slide);
            }
        }

        /// <summary>
        /// Pileup-explosion guard (acceptance criterion #13). Sits above the
        /// fastest role's terminal velocity, so it only ever fires on a collision
        /// the solver has blown apart — it is not what limits running speed. That
        /// is LINEAR_DAMPING against the role's derived drive force.
        /// </summary>
        private void ClampSpeed()
        {
            Vector2 velocity = _rigidbody.linearVelocity;
            float maxSpeed = Systems_SimConstants.MAX_BODY_SPEED;

            if (velocity.sqrMagnitude > maxSpeed * maxSpeed)
            {
                _rigidbody.linearVelocity = velocity.normalized * maxSpeed;
                _speedClampHits++;

                if (_health != null)
                {
                    _health.CountSpeedClamp();
                }
            }
        }

        /// <summary>
        /// Every dense term, paid per physics tick: the shared yardage signal and
        /// this player's own role-shaped term.
        ///
        /// Both baselines are seeded on the first tick of a new episode rather than
        /// paid out, so neither the jump from the previous play's dead-ball spot to
        /// this play's snap nor the re-formation of all 22 bodies is scored as
        /// progress or pursuit.
        /// </summary>
        private void AwardDenseRewards()
        {
            float ballY = _play.BallY;
            Vector2 ballPosition = _ball == null ? Position : _ball.Position;
            float ballDistance = Vector2.Distance(Position, ballPosition);
            float interceptPotential = _side == Systems_TeamSide.Defense
                ? CurrentInterceptPotential(ballPosition)
                : 0f;

            int epoch = _ball == null ? 0 : _ball.PossessionEpoch;

            // A new play, or the ball changed sides, was kicked or came loose since
            // the last tick: re-baseline, pay nothing across the gap. See
            // Reward_Progress.CountsAsProgress.
            // A played game never ends an episode (the boundary is a no-op there),
            // so the play just finished is reported when the next one starts.
            if (_lastSeenEpisode >= 0 && _lastSeenEpisode != _play.EpisodeIndex)
            {
                ReportPlayReward(_lastSeenEpisode);
            }

            if (_lastSeenEpisode != _play.EpisodeIndex || epoch != _lastPossessionEpoch)
            {
                _lastSeenEpisode = _play.EpisodeIndex;
                _lastPossessionEpoch = epoch;
                _previousBallY = ballY;
                _previousBallDistance = ballDistance;
                _previousInterceptPotential = interceptPotential;
                return;
            }

            // A pass in flight is not progress yet: the baseline stays at the
            // release point and the catch pays the whole distance at once (see
            // Reward_Progress.CountsAsProgress). The time cost still runs.
            bool countsAsProgress = Reward_Progress.CountsAsProgress(
                _ball == null ? Systems_BallState.Held : _ball.State);

            // Nor the dropback: behind the line, before the throw, the baseline
            // stays at the snap. See Reward_Progress.HoldsBaselineInBackfield.
            bool holdsBaseline = Reward_Progress.HoldsBaselineInBackfield(
                _play.Kind == Systems_PlayKind.Scrimmage,
                _play.PossessionChanged,
                _play.ForwardPassThrown,
                _play.PhysicsTick,
                ballY,
                _play.LineOfScrimmageY);

            float yardsDelta = 0f;

            if (countsAsProgress && !holdsBaseline)
            {
                yardsDelta = (ballY - _previousBallY) / Systems_FieldModel.YARD;
                _previousBallY = ballY;
            }

            float progressReward = Reward_Progress.PerTick(_side, yardsDelta);
            float roleReward = RoleReward(ballPosition, ballDistance, interceptPotential, countsAsProgress);

            AddReward(progressReward);
            AddReward(roleReward);
            _progressRewardSum += progressReward;
            _roleRewardSum += roleReward;

            _previousBallDistance = ballDistance;
            _previousInterceptPotential = interceptPotential;
        }

        /// <summary>
        /// This defender's Reward_Role.InterceptPotential against the ball: the
        /// carrier's body and velocity while it is held (the ball model reports
        /// zero velocity while Held), the ball's own while it is loose. At this
        /// player's trait-adjusted top speed — the speed InterceptOf steers the
        /// scripted defender at — so the reward and the heuristic agree on what a
        /// good angle is.
        /// </summary>
        private float CurrentInterceptPotential(Vector2 ballPosition)
        {
            Systems_IPlayerHandle carrier = CurrentCarrier();

            Vector2 targetPosition = carrier == null ? ballPosition : carrier.Position;
            Vector2 targetVelocity = carrier == null
                ? (_ball == null ? Vector2.zero : _ball.Velocity)
                : carrier.Velocity;

            return Reward_Role.InterceptPotential(
                Reward_Role.InterceptSeconds(Position, _topSpeed, targetPosition, targetVelocity));
        }

        /// <summary>
        /// The part of the reward that is this player's alone. Everything else on
        /// the sheet is identical for all eleven team-mates, so without this a
        /// guard who held his block and a guard who wandered off are the same
        /// gradient (see Reward_Role).
        /// </summary>
        private float RoleReward(
            Vector2 ballPosition, float ballDistance, float interceptPotential, bool ballIsGrounded)
        {
            // SINCE REVISION 14 THE BALL CAN BE EITHER SIDE'S. Pursuit is the job of
            // whichever side does not have it; the offense's blocking and route
            // shaping only mean anything while the offense does, and a defense
            // returning a pick is not rewarded for running at its own man.
            bool heldByOffense = _ball == null
                || !_ball.IsHeld
                || _ball.PossessingSide == Systems_TeamSide.Offense;

            if (_side == Systems_TeamSide.Offense && !heldByOffense)
            {
                return Reward_Role.Pursuit(_previousBallDistance - ballDistance);
            }

            if (_side == Systems_TeamSide.Defense && !heldByOffense)
            {
                return 0f;
            }

            if (_side == Systems_TeamSide.Defense)
            {
                // Not while the ball is in the air. A 25 m/s pass moves away from
                // most of the defense and toward a few of them whatever any of them
                // does, so pursuit measured against it was noise the size of a
                // whole play's honest pursuit, uncorrelated with the action. The
                // caller still moves the baseline, so the catch is not paid either.
                //
                // THE ANGLE, NOT THE DISTANCE (football_base24). Closing distance
                // paid a defender for running at the ball's current spot — pure
                // pursuit, which arrives where the carrier was and catches nobody
                // at equal speed. The fall in time-to-intercept pays for the cut
                // that meets him. See Reward_Role.InterceptPotential.
                return ballIsGrounded
                    ? Reward_Role.InterceptShaping(_previousInterceptPotential, interceptPotential)
                    : 0f;
            }

            if (_isBlocker)
            {
                Systems_IPlayerHandle rusher = NearestOpponent();
                return rusher == null
                    ? 0f
                    : Reward_Role.Block(Position, rusher.Position, ballPosition);
            }

            if (_isReceiver && !_isCarrier)
            {
                Systems_IPlayerHandle defender = NearestOpponent();
                // Paid only at the depth the call asked for (revision 14), which
                // is the whole of what makes Pass and PassDeep different plays.
                return defender == null
                    ? 0f
                    : Reward_Role.Separation(Vector2.Distance(Position, defender.Position))
                        * Reward_Role.OnRoute(
                            _play.Call,
                            (Position.y - _play.LineOfScrimmageY) / Systems_FieldModel.YARD);
            }

            return 0f;
        }

        /// <summary>
        /// Nearest player on the other side. A linear scan of the fixed-capacity
        /// registry — 21 comparisons, no allocation, no physics query. A
        /// Physics2D.OverlapCircle would be the obvious alternative and is worse
        /// here: it allocates unless given a preallocated buffer, and it reads
        /// collider positions from the previous solver step rather than the
        /// rigidbody positions the rest of the reward geometry uses.
        /// </summary>
        private Systems_IPlayerHandle NearestOpponent()
        {
            if (_registry == null)
            {
                return null;
            }

            Vector2 position = Position;
            Systems_IPlayerHandle best = null;
            float bestSquared = float.MaxValue;

            for (int slotIndex = 0; slotIndex < Systems_PlayerRegistry.CAPACITY; slotIndex++)
            {
                Systems_IPlayerHandle candidate = _registry.Get(slotIndex);
                if (candidate == null || candidate.Side == _side)
                {
                    continue;
                }

                float squared = (candidate.Position - position).sqrMagnitude;
                if (squared < bestSquared)
                {
                    bestSquared = squared;
                    best = candidate;
                }
            }

            return best;
        }

        /// <summary>
        /// Adds this collision's resolved normal impulse to the running total
        /// AccumulateFatigue spends on the next tick. Every contact counts, a
        /// team-mate's and the boundary's included: being leaned on is load
        /// whoever is doing the leaning.
        /// </summary>
        private void AccumulateContactImpulse(Collision2D collision)
        {
            int contactCount = collision.contactCount;

            for (int contactIndex = 0; contactIndex < contactCount; contactIndex++)
            {
                _contactImpulse += Mathf.Abs(collision.GetContact(contactIndex).normalImpulse);
            }
        }

        private void OnCollisionEnter2D(Collision2D collision)
        {
            AccumulateContactImpulse(collision);

            if (!collision.gameObject.TryGetComponent(out Agent_FootballPlayer other))
            {
                return;
            }

            if (other.Side == _side)
            {
                return;
            }

            ReportContactToOfficials(other, collision, true);

            if (!_isCarrier)
            {
                ReportOffBallContact(other, collision);
                return;
            }

            if (_referee == null)
            {
                return;
            }

            _referee.ReportContactWithCarrier(other.Id, collision.relativeVelocity.magnitude);
        }

        /// <summary>
        /// A collision between two opponents neither of whom has the ball, handed
        /// to presentation. Nothing in the simulation reads it — no reward, no
        /// rule, no observation — so it is not part of the action contract and a
        /// brain cannot tell whether it is being reported.
        ///
        /// ONE REPORT PER PAIR. Both bodies get this callback for the same
        /// collision, so the lower id speaks for the two of them.
        ///
        /// THE CARRIER'S CONTACTS ARE NOT REPORTED, from either side. Those belong
        /// to the referee, and the one that brings him down is already published
        /// as Systems_TackleMessage — reporting it here as well would draw and
        /// sound the same hit twice.
        ///
        /// ONLY WHILE THE PLAY IS LIVE. The reset between plays teleports
        /// twenty-two bodies into a formation, and a pair that lands overlapping
        /// is separated by the solver with an impulse that no block produced.
        /// </summary>
        private void ReportOffBallContact(Agent_FootballPlayer other, Collision2D collision)
        {
            if (_contactSink == null || other._isCarrier
                || _formationSlotIndex > other._formationSlotIndex)
            {
                return;
            }

            if (_play == null || _play.Phase != Systems_PlayPhase.Live
                || collision.contactCount == 0)
            {
                return;
            }

            ContactPoint2D contact = collision.GetContact(0);

            _contactSink.Report(contact.point, contact.normal, contact.normalImpulse);
        }

        /// <summary>
        /// Fires every physics tick the carrier stays in contact. Feeds the
        /// wrap-up tackle rule, which is the only way a defender chasing from
        /// behind can end a play — a pursuit at matched speed has almost no
        /// relative velocity for OnCollisionEnter2D to measure.
        /// </summary>
        private void OnCollisionStay2D(Collision2D collision)
        {
            AccumulateContactImpulse(collision);

            if (!collision.gameObject.TryGetComponent(out Agent_FootballPlayer other))
            {
                return;
            }

            if (other.Side == _side)
            {
                return;
            }

            ReportContactToOfficials(other, collision, false);

            if (!_isCarrier || _referee == null)
            {
                return;
            }

            float relativeSpeed = collision.relativeVelocity.magnitude;

            _referee.ReportSustainedContact(other.Id, relativeSpeed);

            // The same contact, handed to presentation so the wrap-up can be
            // heard. After the referee and reading nothing back from it, so the
            // rule above sees exactly what it saw before this line existed; in
            // training the sink is the null object.
            if (_contactSink != null && collision.contactCount > 0)
            {
                _contactSink.ReportGrind(collision.GetContact(0).point, relativeSpeed);
            }
        }

        /// <summary>
        /// Every contact with an opponent, to the officials. ONE REPORT PER PAIR:
        /// both bodies get the callback, so the lower slot speaks for both. Revision
        /// 14 — before it nobody was watching.
        /// </summary>
        private void ReportContactToOfficials(
            Agent_FootballPlayer other, Collision2D collision, bool isNewContact)
        {
            if (_penalties == null || _formationSlotIndex > other._formationSlotIndex)
            {
                return;
            }

            _penalties.ReportContact(
                _formationSlotIndex, other._formationSlotIndex,
                collision.relativeVelocity.magnitude, isNewContact);
        }

        public void RestBetweenPlays()
        {
            _fatigue *= Systems_SimConstants.FATIGUE_CARRIED_BETWEEN_PLAYS;

            // Whatever the solver resolved against this body after the whistle,
            // and whatever the re-formation is about to resolve, is not exertion.
            _contactImpulse = 0f;
        }

        public void ResetTo(Vector2 position)
        {
            // Every play, because training redraws the roster every play; in a
            // game this writes the same values back.
            ApplyTraits(_roster == null ? default : _roster.TraitsOf(_formationSlotIndex));

            float rotation = _side == Systems_TeamSide.Offense ? 0f : 180f;

            _transform.SetPositionAndRotation(
                new Vector3(position.x, position.y, 0f),
                Quaternion.Euler(0f, 0f, rotation));

            _rigidbody.position = position;
            _rigidbody.rotation = rotation;
            _rigidbody.linearVelocity = Vector2.zero;
            _rigidbody.angularVelocity = 0f;
            _commandedVelocity = Vector2.zero;
        }

        /// <summary>
        /// The command as the velocity it asks for in world space: the decision's
        /// frame, |command| capped at 1, times top speed, zero inside the deadzone
        /// — Agent_VelocityController.Resolve's reading of it, before the backpedal
        /// cap. Presentation only.
        /// </summary>
        private Vector2 CommandInWorld(Vector2 command)
        {
            float length = command.magnitude;

            if (length < Systems_SimConstants.VELOCITY_COMMAND_DEADZONE)
            {
                return Vector2.zero;
            }

            Vector2 frameLeft = new Vector2(-_commandFrameUp.y, _commandFrameUp.x);
            Vector2 direction = ((_commandFrameUp * command.x) + (frameLeft * command.y)) / length;
            return direction * (Mathf.Min(length, 1f) * _topSpeed);
        }

        public void Freeze()
        {
            _commandedVelocity = Vector2.zero;
            _rigidbody.linearVelocity = Vector2.zero;
            _rigidbody.angularVelocity = 0f;
        }

        public void Nudge(Vector2 velocity)
        {
            _rigidbody.linearVelocity = velocity;
        }

        public void ApplyTerminalReward(in Systems_PlayResult result)
        {
            float terminalReward = Reward_Terminal.For(_side, in result);

            AddReward(terminalReward);
            _terminalRewardSum += terminalReward;
        }

        public void EndEpisodeNow()
        {
            // The fouler's own bill, before the episode closes (Reward_Terminal.OwnFouls).
            if (_play != null)
            {
                float ownFouls = Reward_Terminal.OwnFouls(_play, Id, _side);

                if (ownFouls != 0f)
                {
                    AddReward(ownFouls);
                    _terminalRewardSum += ownFouls;
                }
            }

            // BEFORE EndEpisode, not after. EndEpisode is what closes the trajectory
            // the trainer attributes these steps to, and a stat written after it
            // lands in the next play's window.
            FlushControlEffort();
            FlushRewardLedger();

            // The TAB overlay's episode reward: what this body was paid this play.
            if (_play != null)
            {
                ReportPlayReward(_play.EpisodeIndex);
            }

            EndEpisode();
            _rewardAtPlayStart = 0f;
        }

        /// <summary>
        /// Writes what each reward term paid this play, then clears the sums.
        /// Guarded on the communicator for the reason FlushControlEffort is.
        /// </summary>
        private void FlushRewardLedger()
        {
            if (Academy.IsInitialized && Academy.Instance.IsCommunicatorOn)
            {
                StatsRecorder stats = Academy.Instance.StatsRecorder;

                stats.Add(_ledgerProgressKey, _progressRewardSum);
                stats.Add(_ledgerRoleKey, _roleRewardSum);
                stats.Add(_ledgerCallKey, _callRewardSum);
                stats.Add(_ledgerTerminalKey, _terminalRewardSum);
                Reward_Penalty.Log(in _ledgerPenaltyKeys, in _penaltyPlay, _statSink);

                float paid = Mathf.Abs(_progressRewardSum) + Mathf.Abs(_roleRewardSum)
                    + Mathf.Abs(_callRewardSum) + Mathf.Abs(_terminalRewardSum);

                if (paid > 0f)
                {
                    stats.Add(_ledgerShapingShareKey, Mathf.Abs(_roleRewardSum) / paid);
                }
            }

            _progressRewardSum = 0f;
            _roleRewardSum = 0f;
            _callRewardSum = 0f;
            _terminalRewardSum = 0f;
            _penaltyRewardSum = 0f;
            _penaltyPlay = default;
        }

        /// <summary>
        /// Possession moves between the quarterback, the backs and any receiver who
        /// makes a catch, so the ball carrier is highlighted white — at the scale
        /// this renders at, a colour swap is the only thing readable.
        ///
        /// Presentation living on the agent rather than in PoFootball.Views is a
        /// deliberate compromise: SetCarrier is already the exact hook where
        /// possession changes, and a separate view would need its own copy of the
        /// formation slot index to know which player it belongs to. SpriteRenderer
        /// .color is per-instance and does not clone the material, so batching is
        /// unaffected (.claude/rules/performance.md).
        /// </summary>
        public void SetCarrier(bool isCarrier)
        {
            _isCarrier = isCarrier;

            if (_spriteRenderer != null)
            {
                _spriteRenderer.color = isCarrier ? Color.white : _teamColor;
            }
        }

        /// <summary>
        /// Rebinds the base colour cached in Awake. Called when possession changes,
        /// so the offense unit wears the colour of the team that actually has the
        /// ball rather than a fixed "offense is blue".
        ///
        /// The carrier check is the whole subtlety: repainting a carrier would erase
        /// the white highlight mid-play. Storing it and letting SetCarrier(false)
        /// apply it later keeps the two writers in one order.
        /// </summary>
        public void SetTeamColor(Color color)
        {
            _teamColor = color;

            if (_spriteRenderer != null && !_isCarrier)
            {
                _spriteRenderer.color = color;
            }
        }

    }
}
