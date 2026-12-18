#nullable enable

using Elympics.Core.Logger;
using Elympics.Cysharp.Threading.Tasks;
using UnityEngine;
using UnityEngine.SceneManagement;
#if UNITY_EDITOR
using UnityEditor.SceneManagement;
#endif

namespace Elympics
{
    internal static class ElympicsMatchLauncherBootstrap
    {
        private static IElympicsHostBridge? bridge;
        private static BridgePoller? poller;

        /// <summary>
        /// A process that runs one match without a host gets no host bridge and no <c>ready</c> event.
        /// Other server builds (UNITY_SERVER) are driven by a host like any other build.
        /// </summary>
        internal static bool IsPassive => ApplicationParameters.ShouldLoadElympicsOnlineServer || LaunchDataFromParameters.IsSet;

        // Keeps the statics correct with domain reload disabled.
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics() => Shutdown();

#if !UNITY_EDITOR
        /// <summary>A replay host shows its own page, so the Unity logo is skipped for a replay launch. Live games keep it.</summary>
        /// <remarks>A stop before the splash screen starts may be ignored, so it is repeated before the first scene loads.</remarks>
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSplashScreen)]
        private static void StopSplashScreenForReplayBeforeSplashScreen() => StopSplashScreenForReplay(onlyWhileRunning: false);

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void StopSplashScreenForReplayBeforeSceneLoad() => StopSplashScreenForReplay(onlyWhileRunning: true);

        private static void StopSplashScreenForReplay(bool onlyWhileRunning)
        {
            var launchMode = ParameterList.ReadLaunchMode(System.Environment.GetEnvironmentVariables(), System.Environment.GetCommandLineArgs(),
                ElympicsJsApi.GetUrlQuery(), ElympicsJsApi.GetElympicsUrlQuery());
            if (LaunchDataFromParameters.Normalize(launchMode) != LaunchDataFromParameters.SnapshotReplay)
                return;
            if (onlyWhileRunning && UnityEngine.Rendering.SplashScreen.isFinished)
                return;
            UnityEngine.Rendering.SplashScreen.Stop(UnityEngine.Rendering.SplashScreen.StopBehavior.StopImmediate);
        }
#endif

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        internal static void Create()
        {
            if (ElympicsMatchLauncher.Current != null)
                return;

            // ElympicsEndpoints reads these, so initialize them before any scene code runs.
            if (!ApplicationParameters.InitializeParameters())
                ElympicsLogger.LogError("Could not initialize application parameters.");
#if !UNITY_EDITOR && !UNITY_SERVER
            ElympicsLogger.LogInfo($"Elympics endpoints: {ElympicsEndpoints.Describe()}.");
#endif

            ElympicsMatchLauncher.Current = new DefaultElympicsMatchLauncher(new ElympicsSceneLoader(), ElympicsConfig.Load, ElympicsLaunchPlatform.Current, _ => ExitUtility.ExitGame(), Debug.isDebugBuild && !Application.isEditor,
                LaunchDataFromParameters.IsSet);
            Application.quitting -= Shutdown;
            Application.quitting += Shutdown;
        }

        // Reading ElympicsConfig waits for AfterSceneLoad, as Resources are not guaranteed to be loadable at BeforeSceneLoad on every platform.
        // UniTask's player loop runners are also ready only after its own BeforeSceneLoad hook.
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Start()
        {
            var launcher = ElympicsMatchLauncher.Current;
            if (launcher == null || bridge != null)
                return;
            if (IsPassive)
            {
                LoadGameplaySceneForLaunchMode();
                return;
            }
            StartBridge(launcher);
            launcher.EmitReady();
        }

        /// <summary>The launch mode parameter starts a match only in the gameplay scene, but the process may start elsewhere:
        /// a build's first scene can be a boot or lobby scene, and Multiplayer Play Mode gives virtual players the scenes open in the main Editor.</summary>
        private static void LoadGameplaySceneForLaunchMode()
        {
            if (ApplicationParameters.ShouldLoadElympicsOnlineServer || !LaunchDataFromParameters.IsSet)
                return;
            var gameplayScene = ElympicsConfig.LoadCurrentElympicsGameConfig()?.GameplayScene;
            if (!ShouldLoadGameplayScene(gameplayScene, SceneManager.GetActiveScene().path))
                return;
            if (ScriptingSymbols.LaunchModeSceneLoadDisabled)
            {
                ElympicsLogger.LogWarning($"ELYMPICS_DISABLE_LAUNCH_MODE_SCENE_LOAD is defined, so the gameplay scene {gameplayScene} isn't loaded. The match starts once the game loads it.");
                return;
            }
            ElympicsLogger.LogInfo($"Loading the gameplay scene {gameplayScene} for the launch mode parameter.");
#if UNITY_EDITOR
            // Unlike SceneManager, this loads scenes missing from Build Settings.
            _ = EditorSceneManager.LoadSceneAsyncInPlayMode(gameplayScene, new LoadSceneParameters(LoadSceneMode.Single));
#else
            var loader = new ElympicsSceneLoader();
            if (!loader.IsInBuild(gameplayScene!))
            {
                ElympicsLogger.LogError($"The gameplay scene {gameplayScene} isn't in this build, so the launch mode parameter can't start a match. Add it to the build's scene list.");
                // The process is passive (no host bridge), so it would otherwise idle forever.
                Application.Quit(1);
                return;
            }
            loader.LoadSingleAsync(gameplayScene!).Forget();
#endif
        }

        internal static bool ShouldLoadGameplayScene(string? gameplayScene, string activeScene) =>
            !string.IsNullOrEmpty(gameplayScene) && gameplayScene != activeScene;

        private static void StartBridge(ElympicsMatchLauncher launcher)
        {
            var newBridge = ElympicsHostBridgeFactory.Create(ApplicationParameters.Parameters.HostBridge.GetValue(ElympicsHostBridgeFactory.Auto));
            if (newBridge == null)
                return;
            if (!newBridge.TryStart(launcher))
            {
                newBridge.Dispose();
                return;
            }
            bridge = newBridge;
            launcher.HostEventEmitted += newBridge.DispatchEvent;
            poller = new BridgePoller(newBridge);
            PlayerLoopHelper.AddAction(PlayerLoopTiming.Update, poller);
            ElympicsLogger.LogInfo($"Match launcher host bridge: {newBridge.Name}.");
        }

        internal static void Shutdown()
        {
            Application.quitting -= Shutdown;
            poller?.Stop();
            poller = null;
            if (bridge != null)
            {
                if (ElympicsMatchLauncher.Current != null)
                    ElympicsMatchLauncher.Current.HostEventEmitted -= bridge.DispatchEvent;
                bridge.Dispose();
                bridge = null;
            }
            ElympicsMatchLauncher.Current = null;
        }

        /// <summary>UniTask has no removal API for player loop items: the item ends by returning false.</summary>
        private sealed class BridgePoller : IPlayerLoopItem
        {
            private IElympicsHostBridge? _bridge;

            public BridgePoller(IElympicsHostBridge bridge) => _bridge = bridge;

            public void Stop() => _bridge = null;

            public bool MoveNext()
            {
                var current = _bridge;
                if (current == null)
                    return false;
                try
                {
                    current.Poll();
                }
                catch (System.Exception e)
                {
                    ElympicsLogger.LogException(e);
                }
                return true;
            }
        }
    }
}
