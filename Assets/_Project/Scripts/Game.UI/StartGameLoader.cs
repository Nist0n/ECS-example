using System.Collections;
using Unity.Entities;
using Unity.Scenes;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Game.UI
{
    /// <summary>
    /// Async game-scene loader for the Start button of the menu scene.
    /// Attach to the Start button and bind <c>Button.OnClick</c> to <see cref="LoadGameScene"/>.
    /// <para>
    /// Scene activation is held back (<c>allowSceneActivation = false</c>) until the scene is
    /// fully loaded <b>and</b> the loading screen has been visible for at least
    /// <see cref="minimumDisplaySeconds"/>. The menu scene (and the loading screen with it) stays
    /// active until activation, so the ECS world of the game scene is not started and no rocks
    /// can spawn while the loading screen is still on screen.
    /// </para>
    /// </summary>
    public class StartGameLoader : MonoBehaviour
    {
        [Tooltip("Scene to load on click. Must be registered in Build Settings (File > Build Profiles > Scene List).")]
        [SerializeField] string targetScene = "Main";

        [Tooltip("The loading screen stays visible for at least this many seconds, even if the scene loads faster.")]
        [Min(0f)]
        [SerializeField] float minimumDisplaySeconds = 2f;

        bool m_Loading;

        /// <summary>Bind to Button.OnClick in the Inspector.</summary>
        public void LoadGameScene()
        {
            if (m_Loading)
                return;

            if (!Application.CanStreamedLevelBeLoaded(targetScene))
            {
                Debug.LogError(
                    $"StartGameLoader: scene '{targetScene}' is not in Build Settings; add it under " +
                    "File > Build Profiles > Scene List.", this);
                return;
            }

            m_Loading = true;

            // The menu scene is replaced by the game scene when it activates.
            // Move the loader to a persistent empty object so the coroutine
            // (loading-screen hold and cleanup) survives the scene unload.
            var holder = new GameObject("GameLoader");
            UnityEngine.Object.DontDestroyOnLoad(holder);
            var loader = holder.AddComponent<StartGameLoader>();
            loader.targetScene = targetScene;
            loader.minimumDisplaySeconds = minimumDisplaySeconds;
            loader.BeginLoad();
        }

        void BeginLoad()
        {
            StartCoroutine(LoadRoutine());
        }

        IEnumerator LoadRoutine()
        {
            LoadingScreen screen = LoadingScreen.Create();
            screen.SetStage("Preparing...");
            screen.SetProgress(0f);

            // Let the loading screen render before the heavy scene load starts.
            yield return null;

            AsyncOperation operation = SceneManager.LoadSceneAsync(targetScene, LoadSceneMode.Single);
            if (operation == null)
            {
                Debug.LogError($"StartGameLoader: failed to start loading scene '{targetScene}'.", this);
                Destroy(screen.gameObject);
                m_Loading = false;
                yield break;
            }

            operation.allowSceneActivation = false;

            float elapsed = 0f;
            float minTime = Mathf.Max(0f, minimumDisplaySeconds);

            while (true)
            {
                elapsed += Time.unscaledDeltaTime;

                // While allowSceneActivation is false Unity holds the load at progress 0.9 and
                // never sets isDone, so "loaded" must be detected from the progress value.
                float rawProgress = Mathf.Clamp01(operation.progress);
                bool loaded = operation.isDone || rawProgress >= 0.9f;

                float shown;
                string stage;
                if (!loaded)
                {
                    // 0..90% tracks real scene loading progress.
                    float loadFraction = Mathf.Clamp01(rawProgress / 0.9f);
                    shown = loadFraction * 0.9f;
                    stage = StageFor(loadFraction);
                }
                else
                {
                    // Loaded: fill the last 10% smoothly until the minimum display time passes,
                    // so the bar always reaches 100% exactly when the game scene activates.
                    float waitFraction = minTime > 0f ? Mathf.Clamp01(elapsed / minTime) : 1f;
                    shown = 0.9f + 0.1f * waitFraction;
                    stage = "Starting...";
                }

                screen.SetProgress(shown);
                screen.SetStage(stage);

                if (loaded && elapsed >= minTime)
                    break;

                yield return null;
            }

            screen.SetProgress(1f);
            screen.SetStage("Ready");
            yield return null;

            // The menu scene (with the loading screen) is replaced by the game scene here; the
            // game world and its rock spawning only start once the new scene is activated.
            operation.allowSceneActivation = true;
            yield return operation;
            yield return null;

            // Load the Field sub-scene (grass, chunks) now that Main is active. Field is a
            // SubScene with AutoLoadScene disabled and bakes only as a SubScene, so it must be
            // streamed through the Entities SceneSystem rather than SceneManager.
            LoadFieldSubScene();

            // The loading screen stays visible for an extra 2 s after the game scene
            // activates, so the player sees the loaded scene before rocks start.
            yield return new WaitForSeconds(2f);
            Destroy(screen.gameObject);
        }

        static void LoadFieldSubScene()
        {
            World world = World.DefaultGameObjectInjectionWorld;
            if (world == null)
            {
                Debug.LogWarning("StartGameLoader: no default ECS world; Field sub-scene cannot be loaded.");
                return;
            }

            SubScene subScene = Object.FindFirstObjectByType<SubScene>(FindObjectsInactive.Include);
            if (subScene == null)
            {
                Debug.LogWarning("StartGameLoader: no SubScene found in the active scene; Field will not be loaded.");
                return;
            }

            // The SubScene registers itself with DisableAutoLoad (AutoLoadScene off). Requesting it
            // here overrides that and starts streaming its baked entities.
            SceneSystem.LoadSceneAsync(world.Unmanaged, subScene.SceneGUID);
        }

        static string StageFor(float loadFraction)
        {
            if (loadFraction < 0.25f)
                return "Loading resources...";
            if (loadFraction < 0.75f)
                return "Loading world...";
            return "Finalizing...";
        }
    }
}
