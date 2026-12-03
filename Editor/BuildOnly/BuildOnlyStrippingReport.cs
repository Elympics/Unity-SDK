#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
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
                    + "\nPlease report this to Elympics.");
            if (scan.StrippedSide == null || scan.StrippedTypes.Count + scan.StrippedMembers.Count + scan.Warnings.Count > 0)
                Debug.Log(LogPrefix + text);
        }

        private static BuildOnlyBuildScan? RunScan(BuildReport report)
        {
            string? managedDirectory = null;
            var assemblyNames = new List<string>();
            foreach (var file in report.GetFiles())
            {
                if (file.role != CommonRoles.managedLibrary || !file.path.EndsWith(".dll", StringComparison.OrdinalIgnoreCase))
                    continue;
                var name = Path.GetFileNameWithoutExtension(file.path);
                if (managedDirectory == null || name == BuildOnlyBuildScan.RuntimeAssemblyName)
                    managedDirectory = Path.GetDirectoryName(file.path);
                assemblyNames.Add(name);
            }
            return managedDirectory == null ? null : BuildOnlyBuildScan.Run(managedDirectory, assemblyNames);
        }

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
