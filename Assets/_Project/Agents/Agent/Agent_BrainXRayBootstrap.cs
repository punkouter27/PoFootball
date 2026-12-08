using System;
using PoFootball.Systems;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace PoFootball.Agents
{
    /// <summary>
    /// Attaches and injects Agent_BrainXRayProbe into player-facing game scenes at
    /// runtime without requiring scene YAML edits or cross-assembly coupling.
    /// </summary>
    internal static class Agent_BrainXRayBootstrap
    {
        private const string TRAINING_SCENE_PREFIX = "SCN_TRAIN_";

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            SceneManager.sceneLoaded -= OnSceneLoaded;
            SceneManager.sceneLoaded += OnSceneLoaded;
            TryAttach(SceneManager.GetActiveScene());
        }

        private static void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            TryAttach(scene);
        }

        private static void TryAttach(Scene scene)
        {
            if (!scene.IsValid() || !scene.isLoaded || Application.isBatchMode)
            {
                return;
            }

            if (scene.name.StartsWith(TRAINING_SCENE_PREFIX, StringComparison.Ordinal))
            {
                return;
            }

            GameObject[] roots = scene.GetRootGameObjects();
            Systems_GameLifetimeScope gameScope = null;

            for (int index = 0; index < roots.Length; index++)
            {
                if (roots[index].GetComponentInChildren<Agent_BrainXRayProbe>(true) != null)
                {
                    return;
                }

                if (gameScope == null)
                {
                    gameScope = roots[index].GetComponentInChildren<Systems_GameLifetimeScope>();
                }
            }

            if (gameScope == null || gameScope.Container == null)
            {
                return;
            }

            GameObject probeHost = new GameObject("BrainXRayProbe");
            SceneManager.MoveGameObjectToScene(probeHost, scene);
            Agent_BrainXRayProbe probe = probeHost.AddComponent<Agent_BrainXRayProbe>();
            gameScope.Container.Inject(probe);
        }
    }
}
