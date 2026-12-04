#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using UnityEditor;
#if !ELYMPICS_DISABLE_BUILD_SCENE_VALIDATION
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;
#endif

namespace Elympics.Editor.Launcher
{
    /// <summary>Missing scenes do not fail the build on their own: <c>LoadSceneAsync</c> returns null at runtime instead.</summary>
    internal static class ElympicsLauncherBuildValidation
    {
        public static List<string> FindProblems(ElympicsConfig config, IReadOnlyCollection<string>? enabledBuildScenes = null)
        {
            enabledBuildScenes ??= GetEnabledBuildScenes();
            var problems = new List<string>();
            var gameplayScenes = config.AvailableGames
                .Where(game => game != null)
                .Select(game => (Game: game, Scene: game.GameplayScene))
                .ToList();

            var bootScene = config.BootScene;
            if (!string.IsNullOrEmpty(bootScene))
            {
                if (!enabledBuildScenes.Contains(bootScene))
                    problems.Add($"Boot scene {bootScene} is not enabled in Build Settings. "
                        + "Add it, or clear ElympicsConfig > Boot scene to boot straight into the gameplay scene and return to an empty scene after matches.");
                foreach (var (game, _) in gameplayScenes.Where(pair => pair.Scene == bootScene))
                    problems.Add($"Boot scene {bootScene} is also the gameplay scene of {game.GameName}. The boot scene must be a separate scene.");
            }

            foreach (var (game, scene) in gameplayScenes)
                if (string.IsNullOrEmpty(scene))
                    problems.Add($"Game {game.GameName} has no gameplay scene.");
                else if (!enabledBuildScenes.Contains(scene))
                    problems.Add($"Gameplay scene {scene} of {game.GameName} is not enabled in Build Settings.");

            return problems;
        }

        public static List<string> FindWarnings(ElympicsConfig config)
        {
            var warnings = new List<string>();
            if (string.IsNullOrEmpty(config.BootScene))
                warnings.Add(ElympicsBootScene.NotSetWarning);
            return warnings;
        }

        /// <returns>Null unless a half-remote client of this build would be refused plain HTTP to <paramref name="serverIp"/>.</returns>
        public static string? FindInsecureHttpWarning(string gameName, string serverIp, InsecureHttpOption option, bool developmentBuild)
        {
            if (option == InsecureHttpOption.AlwaysAllowed || (option == InsecureHttpOption.DevelopmentOnly && developmentBuild))
                return null;
            // A client given 0.0.0.0 connects to 127.0.0.1.
            if (!IPAddress.TryParse(serverIp, out var ip) || IPAddress.IsLoopback(ip) || ip.Equals(IPAddress.Any))
                return null;
            return $"Half-remote clients in this build can't reach {gameName}'s server at {ip}: \"Allow downloads over HTTP\" in Player Settings allows plain HTTP only to localhost. "
                + "Fix: set it to \"Always allowed\" (or \"Allowed in development builds\" and make a development build), "
                + "or set Server IP to 127.0.0.1 if the server runs on the same machine.";
        }

        public static IReadOnlyCollection<string> GetEnabledBuildScenes() =>
            EditorBuildSettings.scenes.Where(scene => scene.enabled).Select(scene => scene.path).ToHashSet();

        /// <returns>The boot scene and the gameplay scenes that exist but aren't enabled in Build Settings, the boot scene first.</returns>
        public static List<string> FindScenesToAdd(ElympicsConfig config, IReadOnlyCollection<string>? enabledBuildScenes = null, Func<string, bool>? sceneExists = null)
        {
            enabledBuildScenes ??= GetEnabledBuildScenes();
            sceneExists ??= static path => AssetDatabase.LoadAssetAtPath<SceneAsset>(path) != null;
            return config.AvailableGames
                .Where(game => game != null)
                .Select(game => game.GameplayScene)
                .Prepend(config.BootScene)
                .Where(scene => !string.IsNullOrEmpty(scene) && !enabledBuildScenes.Contains(scene))
                .Distinct()
                .Where(sceneExists)
                .ToList();
        }

        public static void AddToBuildSettings(string scenePath, bool asFirst) =>
            EditorBuildSettings.scenes = AddScene(EditorBuildSettings.scenes, scenePath, asFirst);

        /// <summary>Enables the scene's entry if there is one, else adds an entry.</summary>
        internal static EditorBuildSettingsScene[] AddScene(EditorBuildSettingsScene[] scenes, string scenePath, bool asFirst)
        {
            var result = scenes.ToList();
            var existing = result.Find(scene => scene.path == scenePath);
            if (existing != null)
                existing.enabled = true;
            else
                result.Insert(asFirst ? 0 : result.Count, new EditorBuildSettingsScene(scenePath, true));
            return result.ToArray();
        }
    }

#if !ELYMPICS_DISABLE_BUILD_SCENE_VALIDATION
    /// <summary>Server builds are skipped: they contain a single gameplay scene and never return to boot.</summary>
    internal sealed class ElympicsLauncherBuildPreprocessor : IPreprocessBuildWithReport
    {
        public int callbackOrder => 0;

        public void OnPreprocessBuild(BuildReport report)
        {
            if (IsServerBuild(report))
                return;
            var config = ElympicsConfig.Load();
            if (config == null)
                return;
            config.RefreshBootScene();

            // Build Settings, not the scene list of this particular build: at runtime, LoadSceneAsync resolves paths against the built scene list,
            // and the launcher requirement is stated against Build Settings.
            foreach (var warning in ElympicsLauncherBuildValidation.FindWarnings(config))
                Debug.LogWarning($"Elympics match launcher: {warning}");
            if (config.GetCurrentGameConfig() is { } game
                && ElympicsLauncherBuildValidation.FindInsecureHttpWarning(game.GameName, game.IpForHalfRemoteMode, PlayerSettings.insecureHttpOption,
                    (report.summary.options & BuildOptions.Development) != 0) is { } httpWarning)
                Debug.LogWarning($"Elympics half-remote: {httpWarning}");
            var problems = ElympicsLauncherBuildValidation.FindProblems(config);
            if (problems.Count > 0)
                throw new BuildFailedException("Elympics match launcher configuration is invalid:\n- " + string.Join("\n- ", problems));
        }

        private static bool IsServerBuild(BuildReport report) =>
            report.summary.platformGroup == BuildTargetGroup.Standalone
            && (EditorUserBuildSettings.standaloneBuildSubtarget == StandaloneBuildSubtarget.Server
                || report.summary.GetSubtarget<StandaloneBuildSubtarget>() == StandaloneBuildSubtarget.Server);
    }
#endif
}
