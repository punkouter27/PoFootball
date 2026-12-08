using System;
using PoFootball.Systems;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace PoFootball.Views
{
    /// <summary>
    /// Puts exactly one <see cref="Systems_StatusHudView"/> into every
    /// player-facing scene, at runtime, with no scene authoring at all.
    ///
    /// WHY NOT JUST DROP THE COMPONENT IN BOTH SCENES. Because that is how the two
    /// screens drifted apart in the first place. Chrome that is authored twice
    /// disagrees with itself the first time someone edits one scene and not the
    /// other, and no compiler and no test catches it — it is caught by a person
    /// looking at two screenshots side by side, which is to say usually not at all.
    /// One spawner means the corners of the HUD have exactly one definition.
    ///
    /// It also keeps the shipping scenes untouched, which matters more here than it
    /// usually would: this repository's own hooks block direct .unity edits on
    /// purpose, and a status bar is not worth a scene migration.
    ///
    /// AfterSceneLoad, and then once per scene load after that, mirroring
    /// <see cref="Systems_DisplayBootstrap"/> — the hook fires once per process, so
    /// the menu-to-game transition needs the event as well.
    ///
    /// TRAINING IS EXCLUDED, and for the same reason the display bootstrap excludes
    /// it: SCN_TRAIN_FOOTBALL runs headless under mlagents-learn at four hundred
    /// steps a second, and a UI panel rebuilding labels four times a second is pure
    /// cost against a run that has no display to show them on.
    /// </summary>
    internal static class Systems_StatusHudBootstrap
    {
        private const string HOST_NAME = "StatusHud";

        /// <summary>
        /// Prefix of every training scene, per UNITY_RULES section 1
        /// (`SCN_TRAIN_&lt;NAME&gt;`). Matched rather than compared against one
        /// literal, so a second training scene is covered the day it is added.
        /// </summary>
        private const string TRAINING_SCENE_PREFIX = "SCN_TRAIN_";

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            // Unsubscribe first. With "Enter Play Mode without domain reload" the
            // statics survive a play session, and a second subscription would put
            // two status HUDs on the screen — one of them stacking its own tap
            // sounds on every button in the game.
            SceneManager.sceneLoaded -= OnSceneLoaded;
            SceneManager.sceneLoaded += OnSceneLoaded;

            Spawn(SceneManager.GetActiveScene());
        }

        private static void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            Spawn(scene);
        }

        /// <summary>
        /// Whether this scene gets a status HUD. Was internal so the old
        /// Systems_PerformanceOverlayView could ask it whether to stand down; that
        /// overlay stood down in every scene this says yes to, and has been deleted.
        /// </summary>
        private static bool WantsStatusHud(Scene scene)
        {
            if (!scene.IsValid())
            {
                return false;
            }

            // Nothing to draw on and nothing to look at it. A batch-mode run is
            // either a training env or a build machine.
            if (Application.isBatchMode)
            {
                return false;
            }

            return !scene.name.StartsWith(
                TRAINING_SCENE_PREFIX, StringComparison.Ordinal);
        }

        internal static bool IsMenuScene(Scene scene)
        {
            return scene.IsValid()
                && string.Equals(
                    scene.name, Systems_SceneRouter.MENU_SCENE, StringComparison.Ordinal);
        }

        private static void Spawn(Scene scene)
        {
            if (!WantsStatusHud(scene) || !scene.isLoaded)
            {
                return;
            }

            SpawnInto(scene);
        }

        /// <summary>
        /// Spawn's body without the batch-mode gate: the PlayMode tests, which run
        /// in batch mode, call it to get the same HUD, attract view and benchmark a
        /// player gets. Returns the existing HUD when the scene already has one.
        /// </summary>
        internal static Systems_StatusHudView SpawnInto(Scene scene)
        {

            // A scene reloaded onto itself, or an additive load, must not end up
            // with two. Cheap: this runs once per scene load, never per frame, and
            // the alternative is trusting that no code path ever loads a scene twice.
            GameObject[] roots = scene.GetRootGameObjects();
            Systems_GameLifetimeScope gameScope = null;

            for (int index = 0; index < roots.Length; index++)
            {
                Systems_StatusHudView existing = roots[index].GetComponent<Systems_StatusHudView>();

                if (existing != null)
                {
                    return existing;
                }

                if (gameScope == null)
                {
                    gameScope = roots[index].GetComponentInChildren<Systems_GameLifetimeScope>();
                }
            }

            var host = new GameObject(HOST_NAME);

            // Objects are created into the ACTIVE scene, which during an additive
            // load is not the scene that just loaded. Moving it explicitly means the
            // HUD is unloaded with the screen it belongs to rather than outliving it.
            SceneManager.MoveGameObjectToScene(host, scene);

            // UIDocument comes with it — Systems_ScreenView requires the component,
            // and AddComponent honours [RequireComponent].
            Systems_StatusHudView statusHud = host.AddComponent<Systems_StatusHudView>();

            // INJECTED HERE, BECAUSE THE SCOPE HAS ALREADY BEEN AND GONE. The game
            // scope injects every scene behaviour from its own Awake, and this HUD
            // does not exist until after the scene has loaded — so the object that
            // creates it is the only one in a position to hand it to the container.
            // Only in a scene that has a game scope: the menu has no simulation to
            // report on, and its HUD simply runs without the sim findings.
            if (gameScope != null && gameScope.Container != null)
            {
                gameScope.Container.Inject(statusHud);

                // The pursuit cones and pocket clock: a spectator view, so every
                // build has it, and built here for the same reason as the HUD —
                // it is runtime-constructed, not authored in SCN_GAME. It gates
                // itself on the presentation budget and its broadcast switch.
                Systems_PursuitView pursuit = host.AddComponent<Systems_PursuitView>();
                gameScope.Container.Inject(pursuit);

                // Runtime-spawned feature suite across all six domains (rendering,
                // compute, cloth/softbody/kinesthetics, granular/BroAudio/acoustics,
                // Sentis Neural Coach & Brain X-Ray). Every view self-gates on
                // Systems_PresentationBudget so headless/training stays free.
                AttachFeatureSuite(host, gameScope.Container);

                // The TAB overlay's inference timer and training-speed benchmark:
                // a game scene's only, since the menu has no simulation.
                Systems_TickTimer tickTimer = host.AddComponent<Systems_TickTimer>();
                host.AddComponent<Systems_TickTimerEnd>().Bind(tickTimer);
                Systems_SimBenchmark benchmark = host.AddComponent<Systems_SimBenchmark>();
                gameScope.Container.Inject(benchmark);
                statusHud.BindBenchmark(benchmark, tickTimer);

                // The DEBUG sheet's PHYSICS view: a debug build's instrument, so
                // a retail build never constructs it, and a game scene's only —
                // the menu has no bodies to outline.
                if (Debug.isDebugBuild)
                {
                    Systems_PhysicsDebugView physics = host.AddComponent<Systems_PhysicsDebugView>();
                    gameScope.Container.Inject(physics);
                    statusHud.BindPhysicsDebug(physics);
                }
            }

            // Android Back is offered to every screen in the scene before the HUD's
            // own way out. Collected once, here, from the same roots — the screens
            // are scene objects and are all present by sceneLoaded.
            statusHud.BindScreens(CollectScreens(roots));

            host.AddComponent<Systems_InputView>().Bind(statusHud);

            // Demo mode after Systems_ShowcaseSettings.IdleSeconds of no input.
            host.AddComponent<Systems_AttractModeView>().Bind(statusHud);

            return statusHud;
        }

        private static void AttachFeatureSuite(GameObject host, VContainer.IObjectResolver container)
        {
            GameObject suite = new GameObject("FeatureSuite");
            suite.transform.SetParent(host.transform, false);

            // Core always-on simulation/audio presentation layers.
            InjectComponent<Systems_ProceduralStadiumView>(suite, container);
            InjectComponent<Systems_WindFluidView>(suite, container);
            // ITS OWN GAMEOBJECT. OnAudioFilterRead filters the AudioSource on the
            // object it sits on, and Unity refuses — an error on every load — when
            // there is more than one: Systems_ReactiveMusicSynth adds its music
            // source to the suite, beside the engine's own carrier.
            GameObject granularHost = new GameObject("GranularAudio");
            granularHost.transform.SetParent(suite.transform, false);
            InjectComponent<Systems_GranularAudioEngine>(granularHost, container);
            InjectComponent<Systems_BroAudioConsole>(suite, container);
            InjectComponent<Systems_SpatialAcousticsView>(suite, container);
            InjectComponent<Systems_AgentAnimalVoiceSynth>(suite, container);
            InjectComponent<Systems_ReactiveMusicSynth>(suite, container);

            // Visual FX layers: only spawned when the active broadcast preset enables FxSuite.
            if (Systems_BroadcastSettings.FxSuite)
            {
                InjectComponent<Systems_StadiumMegaLightsView>(suite, container);
                InjectComponent<Systems_SpectacleVfxView>(suite, container);
                InjectComponent<Systems_TurfWearComputeView>(suite, container);
                InjectComponent<Systems_VerletClothView>(suite, container);
                InjectComponent<Systems_SoftbodyView>(suite, container);
                InjectComponent<Systems_KinestheticsView>(suite, container);
                InjectComponent<Systems_AtmosphericShadersView>(suite, container);
            }

            // Optional broadcast/analytics layers: lazy-gated so Clean/Broadcast modes skip unused runners.
            if (Systems_BroadcastSettings.CoachAdvisor)
            {
                InjectComponent<Systems_CoachAdvisorView>(suite, container);
            }

            if (Systems_BroadcastSettings.Telestrator)
            {
                InjectComponent<Systems_TelestratorView>(suite, container);
            }

            if (Systems_BroadcastSettings.NextGenStats)
            {
                InjectComponent<Systems_NextGenStatsView>(suite, container);
            }

            if (Systems_BroadcastSettings.BrainXRay)
            {
                GameObject xrayHost = new GameObject("BrainXRay");
                xrayHost.transform.SetParent(suite.transform, false);
                InjectComponent<Systems_BrainXRayView>(xrayHost, container);
            }
        }

        private static void InjectComponent<TComponent>(GameObject target, VContainer.IObjectResolver container)
            where TComponent : Component
        {
            TComponent component = target.AddComponent<TComponent>();
            container.Inject(component);
        }

        private static Systems_ScreenView[] CollectScreens(GameObject[] roots)
        {
            var screens = new System.Collections.Generic.List<Systems_ScreenView>();

            for (int index = 0; index < roots.Length; index++)
            {
                screens.AddRange(roots[index].GetComponentsInChildren<Systems_ScreenView>(true));
            }

            return screens.ToArray();
        }
    }
}
