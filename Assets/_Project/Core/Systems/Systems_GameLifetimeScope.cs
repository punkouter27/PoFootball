using MessagePipe;
using PoFootball.Models;
using UnityEngine;
using VContainer;
using VContainer.Unity;

namespace PoFootball.Systems
{
    /// <summary>
    /// Composition root. The only place binding and resolution happen — there is no
    /// GameContext and no service locator (.claude/rules/architecture.md).
    ///
    /// Solves the ML-Agents DI seam: the 22 Agent_FootballPlayer components are
    /// instantiated by Unity from the scene, so VContainer cannot construct them.
    /// A build callback injects every MonoBehaviour that implements
    /// Systems_IPlayerHandle — an interface this assembly owns — which lets the
    /// scope inject agents without PoFootball.Systems ever referencing
    /// PoFootball.Agents. The dependency direction stays intact.
    ///
    /// MODE. The same scene graph serves training and a played game; what differs
    /// is what is in the container. In <see cref="Systems_SimMode.Training"/> the
    /// scoreboard, the chains and the stats are simply never
    /// registered, and the line of scrimmage comes from the same seeded RNG it
    /// always did. Nothing a policy observes changes between the two, which is the
    /// point — a brain trained in one is being evaluated on identical dynamics in
    /// the other.
    /// </summary>
    [DefaultExecutionOrder(-5000)]
    public sealed class Systems_GameLifetimeScope : LifetimeScope
    {
        [Tooltip(
            "Seed for the line-of-scrimmage RNG. Used verbatim in Training. In "
            + "Game it is only the fallback for when Vary Seed Per Game is off.")]
        [SerializeField] private uint _episodeSeed = 1u;

        [Tooltip(
            "Game mode only: draw a fresh seed each session so no two playthroughs "
            + "are identical. Always ignored in Training, where a reproducible spot "
            + "sequence is the point.")]
        [SerializeField] private bool _varySeedPerGame = true;

        [Tooltip(
            "Training: endless random-spot plays for mlagents-learn. "
            + "Game: downs, clock and a scoreboard.")]
        [SerializeField] private Systems_SimMode _simMode = Systems_SimMode.Training;

        [Tooltip(
            "Stadium lights, shadows, post-processing, particles, the broadcast "
            + "camera and the crowd. Off in Training and headless regardless of "
            + "this setting; clear it to profile the simulation on its own.")]
        [SerializeField] private bool _presentationEffects = true;

        protected override void Configure(IContainerBuilder builder)
        {
            Systems_EpisodeSeed.Set(ResolveSeed());

            // Which game this is. Taken in both modes, so a request can never be
            // left lying around for a training scene; honoured only in a played one.
            Systems_GameVariant requestedVariant = Systems_GameVariantRequest.Take();
            Systems_GameVariant variant = _simMode == Systems_SimMode.Game
                ? requestedVariant
                : Systems_GameVariant.Standard;

            builder.RegisterInstance(variant);

            // The human quarterback's pointer, picks and hand. Both modes, because
            // every agent asks it whether it is being steered; outside the QB
            // challenge it is disabled and the answer is always no.
            builder.RegisterInstance(
                new Systems_HumanControlModel(variant == Systems_GameVariant.QbChallenge));

            // Registered in both modes. Every presentation view injects it and
            // switches itself off when it says no, which is why there is exactly
            // one place that decides whether a graphics pass is allowed to cost
            // a training run anything.
            Systems_PresentationBudget presentationBudget =
                new Systems_PresentationBudget(_simMode, _presentationEffects);

            builder.RegisterInstance(presentationBudget);

            // The mode itself, for the one consumer that needs the distinction and
            // cannot get it from the presentation budget: Agent_FootballPlayer turns
            // the ML-Agents trainer link off in Game mode, and "am I decoration" is
            // not the question it is asking. Registering the enum rather than
            // widening Systems_PresentationBudget keeps each of them answering
            // exactly one thing (.claude/rules/architecture.md).
            builder.RegisterInstance(_simMode);

            // Where every player reports the action it just applied, so the intent
            // overlay can draw the decision rather than a guess at it. Bound on the
            // presentation budget rather than on the mode, because "is anyone
            // watching" is exactly the question being asked — a Game-mode session
            // launched with effects cleared for profiling has no more use for it
            // than a trainer does. Both bindings satisfy both interfaces, so
            // neither the agent that writes nor the view that reads carries a
            // branch (see Systems_IIntentSink).
            if (presentationBudget.EffectsEnabled)
            {
                builder.Register<Systems_IntentModel>(Lifetime.Singleton)
                    .As<Systems_IIntentSink, Systems_IIntentSource>();
            }
            else
            {
                builder.Register<Systems_NullIntentSink>(Lifetime.Singleton)
                    .As<Systems_IIntentSink, Systems_IIntentSource>();
            }

            // What the two coordinators were choosing between, for the broadcast's
            // call sheet. The same question as the intent sink and so the same
            // switch — and here it also decides whether a trained brain's policy is
            // sampled at all (Agent_PolicySampler), which a trainer must never pay.
            if (presentationBudget.EffectsEnabled)
            {
                builder.Register<Systems_CallSheet>(Lifetime.Singleton)
                    .As<Systems_ICallSheetSink, Systems_ICallSheetSource>();
            }
            else
            {
                builder.Register<Systems_NullCallSheet>(Lifetime.Singleton)
                    .As<Systems_ICallSheetSink, Systems_ICallSheetSource>();
            }

            // Off-ball collisions, for the puff and the thud. The same question as
            // the intent sink above and so the same switch: a trainer is not
            // listening, and gets the binding that publishes nothing.
            if (presentationBudget.EffectsEnabled)
            {
                builder.Register<Systems_IContactSink, Systems_ContactRelay>(
                    Lifetime.Singleton);
            }
            else
            {
                builder.Register<Systems_IContactSink, Systems_NullContactSink>(
                    Lifetime.Singleton);
            }

            builder.Register<Systems_PlayModel>(Lifetime.Singleton);
            builder.Register<Systems_BallModel>(Lifetime.Singleton);
            builder.Register<Systems_FieldModel>(Lifetime.Singleton);
            builder.Register<Systems_PlayerRegistry>(Lifetime.Singleton);
            builder.Register<Systems_BallSystem>(Lifetime.Singleton);

            // Which formations the two teams line up in this play. Registered in
            // BOTH modes and drawn from its own seeded stream, so a training run and
            // a played game see the same sequence of alignments — the line of
            // scrimmage stays the only thing that differs between them.
            builder.Register<Systems_FormationSelection>(Lifetime.Singleton);

            // The twenty-two athletes. Both modes; it takes the mode registered
            // above and redraws every play only in training. See Systems_Roster.
            builder.Register<Systems_Roster>(Lifetime.Singleton);

            // The sky the next snap is played in (revision 19). Both modes: it
            // changes the dynamics. Who sets it differs — see Systems_IConditionsSource.
            builder.Register<Systems_FieldConditions>(Lifetime.Singleton);

            // What the viewer has asked the broadcast to do, and the system that
            // records it. Both modes, because the camera view is injected in both
            // and switches itself off on the presentation budget; in training
            // nothing ever writes to either.
            builder.Register<Systems_SpectatorModel>(Lifetime.Singleton);
            builder.Register<Systems_SpectatorSystem>(Lifetime.Singleton);

            // What the DEBUG sheet reads to say whether anything on the field is a
            // trained policy and whether the game being played is football. Both
            // modes for the same reason: the agents report into it either way.
            builder.Register<Systems_SimHealthModel>(Lifetime.Singleton);

            MessagePipeOptions messagePipeOptions = builder.RegisterMessagePipe();
            builder.RegisterMessageBroker<Systems_PlaySnappedMessage>(messagePipeOptions);
            builder.RegisterMessageBroker<Systems_PlayEndedMessage>(messagePipeOptions);
            builder.RegisterMessageBroker<Systems_TackleMessage>(messagePipeOptions);
            builder.RegisterMessageBroker<Systems_ScoreMessage>(messagePipeOptions);
            builder.RegisterMessageBroker<Systems_PassThrownMessage>(messagePipeOptions);
            builder.RegisterMessageBroker<Systems_PassCaughtMessage>(messagePipeOptions);
            builder.RegisterMessageBroker<Systems_ContactMessage>(messagePipeOptions);
            builder.RegisterMessageBroker<Systems_GrindMessage>(messagePipeOptions);
            builder.RegisterMessageBroker<Systems_TurfCutMessage>(messagePipeOptions);
            builder.RegisterMessageBroker<Systems_HighlightPlaybackMessage>(messagePipeOptions);
            builder.RegisterMessageBroker<Systems_HighlightsReadyMessage>(messagePipeOptions);
            builder.RegisterMessageBroker<Systems_OpenHighlightsMessage>(messagePipeOptions);

            // Registered in both modes so a view can subscribe without caring which
            // one it is in. In training nothing ever publishes them.
            builder.RegisterMessageBroker<Systems_DownResolvedMessage>(messagePipeOptions);
            builder.RegisterMessageBroker<Systems_GameOverMessage>(messagePipeOptions);

            // The same seeded draw in both modes, unlike the fumble model below: a brain fitted against tackles that never miss would meet
            // different dynamics in a played game. See Systems_ISkillModel.
            builder.Register<Systems_ISkillModel, Systems_SeededSkillModel>(
                Lifetime.Singleton);

            // The officials (revision 14). Both modes, one seeded stream: what gets
            // flagged is a rule of the game, and a brain fitted where holding was
            // never called would meet different football in a played game. In
            // training the flag costs reward; in a game it costs yards.
            builder.Register<Systems_PenaltySystem>(Lifetime.Singleton);

            if (_simMode == Systems_SimMode.Game)
            {
                ConfigureGameLayer(builder, variant);

                // A played game has no episodes and no rewards to assign. The
                // director calls the boundary either way; here it does nothing.
                builder.Register<
                    Systems_ITrainingEpisodeBoundary, Systems_NullEpisodeBoundary>(
                    Lifetime.Singleton);

                // Somebody jumps now and then, and the play clock can run out. Game
                // only — the bodies are frozen before the snap, so no policy can
                // cause either. See Systems_IDisciplineModel.
                builder.Register<Systems_IDisciplineModel, Systems_SeededDisciplineModel>(
                    Lifetime.Singleton);

                // A strip that is a chance rather than a certainty, for the same
                // reason — see Systems_IFumbleModel.
                builder.Register<Systems_IFumbleModel, Systems_ProbabilisticFumbleModel>(
                    Lifetime.Singleton);

                builder.Register<Systems_IConditionsSource, Systems_WeatherConditionsSource>(
                    Lifetime.Singleton);
            }
            else
            {
                builder.Register<Systems_ISpotProvider, Systems_RandomSpotProvider>(
                    Lifetime.Singleton);

                builder.Register<
                    Systems_ITrainingEpisodeBoundary, Systems_TrainingEpisodeBoundary>(
                    Lifetime.Singleton);

                // Nobody jumps before the snap in training: a foul no policy can
                // influence would only be noise in the reward.
                builder.Register<Systems_IDisciplineModel, Systems_NoDisciplineModel>(
                    Lifetime.Singleton);

                // A fumble trigger that is a pure function of the hit, so a policy
                // can learn to avoid it rather than being taxed at random.
                builder.Register<Systems_IFumbleModel, Systems_DeterministicFumbleModel>(
                    Lifetime.Singleton);

                // A new sky every snap, and no teams: two neutral profiles.
                builder.Register<Systems_IConditionsSource, Systems_SeededConditionsSource>(
                    Lifetime.Singleton);
                builder.RegisterInstance(new Systems_MatchProfiles());
            }

            // Registration order is execution order for IStartable and
            // IFixedTickable. The director must tick first so a deferred reset is
            // consumed before the referee evaluates the new play. The game layer is
            // registered above it, so the scoreboard has kicked off before the
            // director asks it where the first snap goes.
            // Only the QB challenge ever holds the snap; it registered its own gate
            // in the game layer above.
            if (variant != Systems_GameVariant.QbChallenge)
            {
                builder.Register<Systems_ISnapGate, Systems_OpenSnapGate>(Lifetime.Singleton);
            }

            builder.RegisterEntryPoint<Systems_EpisodeDirector>().AsSelf();
            builder.RegisterEntryPoint<Systems_Referee>().AsSelf();

            builder.RegisterBuildCallback(InjectSceneBehaviours);
        }

        private static void ConfigureGameLayer(IContainerBuilder builder, Systems_GameVariant variant)
        {
            bool isQbChallenge = variant == Systems_GameVariant.QbChallenge;

            builder.RegisterInstance(new Systems_GameModel(
                isQbChallenge
                    ? Systems_GameLength.QbChallenge
                    : variant == Systems_GameVariant.FullLength
                        ? Systems_GameLength.Full
                        : Systems_GameLength.Standard));
            builder.Register<Systems_BoxScore>(Lifetime.Singleton);

            // The QB challenge's arcade score. Every played game, so the HUD can
            // always inject it; only Systems_QbChallengeSystem ever feeds it.
            builder.Register<Systems_ChallengeScoreModel>(Lifetime.Singleton);

            // The two teams' characters (revision 19): from their names, so the
            // same team is the same team every game, plus a little form on the
            // day from the game's seed. Not in the QB challenge's favour or against
            // it: there both are drawn the same way.
            builder.Register(
                resolver =>
                {
                    Systems_SeasonRecord record = resolver.Resolve<Systems_SeasonPersistence>().Current;
                    return Systems_MatchProfiles.ForGame(
                        record?.CustomHomeName ?? "HOME",
                        record?.CustomAwayName ?? "AWAY",
                        Systems_EpisodeSeed.Value);
                },
                Lifetime.Singleton);

            // ONE registration carrying three roles: the entry point that starts
            // the game and ticks the clock, the spot provider the director pulls
            // from, and itself. It has to be a single chained registration — a
            // separate Register plus RegisterEntryPoint would build two instances,
            // and the director would then be reading a scoreboard that no play ever
            // reached, silently, with a plausible-looking 1st & 10 forever.
            builder.RegisterEntryPoint<Systems_GameFlowSystem>()
                .As<Systems_ISpotProvider>()
                .AsSelf();

            builder.RegisterEntryPoint<Systems_StatsSystem>();

            // The broadcast's win probability, one point per resolved down. An
            // entry point so it is built and subscribed before the opening kickoff
            // even though nothing resolves it by type until the ribbon does.
            builder.Register<Systems_WinProbabilityModel>(Lifetime.Singleton);
            builder.RegisterEntryPoint<Systems_WinProbabilitySystem>();

            // The stadium city and its sky. Drawn by the views; since revision 19
            // also the conditions the game is played in (Systems_WeatherConditionsSource),
            // though still nothing a policy
            // observes (Systems_WeatherSystem). Systems_StadiumRigView and
            // Systems_WeatherView read the model; the view starts the system.
            builder.Register<Systems_WeatherModel>(Lifetime.Singleton);
            builder.Register<Systems_WeatherSystem>(Lifetime.Singleton);

            // Feature suite models & game-layer services (Game mode only; zero training overhead).
            builder.Register<Systems_StadiumThemeModel>(Lifetime.Singleton);
            builder.Register<Systems_WindFieldModel>(Lifetime.Singleton);
            builder.Register<Systems_NextGenStatsModel>(Lifetime.Singleton);
            builder.Register<Systems_CoachAdviceModel>(Lifetime.Singleton);
            builder.Register<Systems_BrainXRayModel>(Lifetime.Singleton);
            builder.Register<Systems_SeasonPersistence>(Lifetime.Singleton);
            builder.Register<Systems_PlaybookJsonCodec>(Lifetime.Singleton);

            // Lightweight AI autonomy memory & multi-play HTN drive planner (#12-#15).
            builder.Register<Systems_PlayTendencyMemory>(Lifetime.Singleton);
            builder.Register<Systems_MatchupConfidenceLedger>(Lifetime.Singleton);
            builder.Register<Systems_SpatialHeatMemory>(Lifetime.Singleton);
            builder.Register<Systems_DriveGoalPlanner>(Lifetime.Singleton);

            // The viewer's playback speed and pause. Game only: a trainer's speed is time_scale in
            // the config, and nothing in training may touch Time.timeScale. The
            // container disposes it on unload, which is what resets the scale.
            builder.Register<Systems_SimSpeedSystem>(Lifetime.Singleton);

            // The QB challenge: the hand, the held snap, the human's clicks. An
            // entry point registered before the director and the referee, so it
            // ticks first and the gate is current for the tick they read it.
            if (isQbChallenge)
            {
                builder.RegisterEntryPoint<Systems_QbChallengeSystem>()
                    .As<Systems_ISnapGate>()
                    .AsSelf();
            }
        }

        /// <summary>
        /// The seed the line-of-scrimmage RNG starts from.
        ///
        /// TRAINING TAKES THE SERIALIZED VALUE, ALWAYS. A run has to be able to
        /// replay its own spot sequence call for call — UNITY_RULES section 2 asks
        /// for deterministic execution, and two runs of the same config that saw
        /// different field positions are not comparable.
        ///
        /// A PLAYED GAME DOES NOT, AND THAT WAS A REAL BUG. Everything downstream
        /// of this seed is deterministic: fixed delta time, seeded spots, and a
        /// heuristic with no randomness in it. With the seed pinned at 1 as well,
        /// every session of SCN_GAME played out identically — two runs produced the
        /// same play tally to the digit and the same score. A game that cannot
        /// surprise anyone twice is not much of a game.
        ///
        /// Time-derived rather than System.Random so there is no second RNG to seed;
        /// zero is folded away because Systems_EpisodeSeed rejects it.
        ///
        /// A VIEWER'S REQUEST OUTRANKS BOTH, IN A PLAYED GAME ONLY. The menu's fixed
        /// seed and the final overlay's REPLAY THIS GAME leave one with
        /// Systems_EpisodeSeed on the way here. It is taken in either mode so it
        /// cannot be left lying around, and ignored in Training, where the
        /// serialized value is the run's identity.
        /// </summary>
        private uint ResolveSeed()
        {
            uint requested = Systems_EpisodeSeed.TakeRequestedGameSeed();

            if (_simMode == Systems_SimMode.Game && requested != 0u)
            {
                return requested;
            }

            if (_simMode != Systems_SimMode.Game || !_varySeedPerGame)
            {
                return _episodeSeed;
            }

            return (uint)System.DateTime.Now.Ticks;
        }

        /// <summary>
        /// Injects every scene MonoBehaviour this assembly is not allowed to name:
        /// the agents, the views, and the training telemetry sink. One scan, two
        /// marker interfaces — Systems_IInjectableView derives from
        /// Systems_IInjectableBehaviour, so views are covered by the second test.
        /// </summary>
        private void InjectSceneBehaviours(IObjectResolver container)
        {
            MonoBehaviour[] behaviours = FindObjectsByType<MonoBehaviour>(
                FindObjectsInactive.Include);

            int injected = 0;

            for (int index = 0; index < behaviours.Length; index++)
            {
                if (behaviours[index] is Systems_IPlayerHandle
                    || behaviours[index] is Systems_IInjectableBehaviour)
                {
                    container.Inject(behaviours[index]);
                    injected++;
                }
            }

            Systems_Log.Info($"[PoFootball] LifetimeScope injected {injected} scene behaviours.");
        }
    }
}
