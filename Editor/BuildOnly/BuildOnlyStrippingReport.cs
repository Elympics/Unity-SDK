#nullable enable

using System;
using System.IO;
using System.Linq;
using Elympics.Editor.Weaving.BuildOnly;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;

namespace Elympics.Editor.BuildOnly
{
    /// <summary>
    /// Checks build-only stripping in the woven script assemblies of every player build, fails the build if a marked body ships, and lists what was stripped.
    /// The list goes to the console and to <c>Logs/</c>, never into the build output, where it would map what was hidden.
    /// </summary>
    internal sealed class BuildOnlyStrippingReport : IPostBuildPlayerScriptDLLs
    {
        private const string LogPrefix = "[Elympics Build-Only Stripping] ";

        public int callbackOrder => 0;

        public void OnPostBuildPlayerScriptDLLs(BuildReport report)
        {
            BuildOnlyBuildScan? scan;
            try
            {
                scan = RunScan(report);
            }
            catch (Exception ex)
            {
                Debug.LogException(ex);
                throw new BuildFailedException(LogPrefix + "Elympics couldn't check that build-only code was stripped from this build, so it stopped the build. "
                    + "Please report this to Elympics, with the exception above.");
            }
            if (scan == null)
                return;

            var text = scan.FormatReport();
            WriteLogFile(report, scan, text);
            foreach (var warning in scan.Warnings)
                Debug.LogWarning(LogPrefix + warning);
            if (scan.Failures.Count > 0)
                throw new BuildFailedException(LogPrefix + "Marked code would ship in this " + scan.BuildName + " build:\n" + string.Join("\n", scan.Failures)
                    + "\nIf a member listed here is declared in a precompiled DLL (a managed plugin), move the marked code into source. Otherwise, please report this to Elympics.");
            if (scan.StrippedSide == null || scan.StrippedTypes.Count + scan.StrippedMembers.Count + scan.Warnings.Count > 0)
                Debug.Log(LogPrefix + text);
        }

        private static BuildOnlyBuildScan? RunScan(BuildReport report) =>
            BuildOnlyBuildScan.Run(report.GetFiles()
                .Where(file => file.role == CommonRoles.managedLibrary && file.path.EndsWith(".dll", StringComparison.OrdinalIgnoreCase))
                .Select(file => file.path));

        private static void WriteLogFile(BuildReport report, BuildOnlyBuildScan scan, string text)
        {
            try
            {
                _ = Directory.CreateDirectory("Logs");
                File.WriteAllText(Path.Combine("Logs", $"ElympicsBuildOnlyStripping-{report.summary.platform}-{scan.BuildName}.txt"), text);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Debug.LogWarning(LogPrefix + "Couldn't write the stripping list to Logs/: " + ex.Message);
            }
        }
    }
}
