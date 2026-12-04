#nullable enable

using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;

namespace Elympics.Editor.Config
{
    /// <summary>A build ignores the Editor preference, so warn when the Editor uses another cluster than the build will. Dedicated server builds are skipped.</summary>
    internal sealed class ElympicsEndpointsBuildWarning : IPreprocessBuildWithReport
    {
        public int callbackOrder => 0;

        public void OnPreprocessBuild(BuildReport report)
        {
            if (IsServerBuild(report))
                return;
            if (CreateWarning() is { } warning)
                Debug.LogWarning(warning);
        }

        /// <returns>The warning for the current preference, or null if it is Production.</returns>
        internal static string? CreateWarning()
        {
            var environment = ElympicsEndpoints.CurrentEnvironment;
            if (environment == ElympicsEnvironment.Production)
                return null;
            return $"This build connects to Production; your Editor uses {environment}. "
                + $"Fix: launch it with --elympics-api={ElympicsEndpoints.Api} --elympics-lobby={ElympicsEndpoints.Lobby} --elympics-gs={ElympicsEndpoints.GameServers} "
                + $"--elympics-platform={ElympicsEndpoints.Platform} or the matching ELYMPICS_* environment variables (WebGL: the elympicsApi, elympicsLobby, elympicsGs and elympicsPlatform URL query parameters, which accept only https *.elympics.ai hosts and, for the platform, *.joyflick.com; see Documentation~/Endpoints.md), "
                + "or switch Preferences → Elympics to Production.";
        }

        private static bool IsServerBuild(BuildReport report) =>
            report.summary.platformGroup == BuildTargetGroup.Standalone
            && (EditorUserBuildSettings.standaloneBuildSubtarget == StandaloneBuildSubtarget.Server
                || report.summary.GetSubtarget<StandaloneBuildSubtarget>() == StandaloneBuildSubtarget.Server);
    }
}
