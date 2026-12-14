#nullable enable

using System.Linq;
using Unity.Pipeline.Commands;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEngine;

namespace Elympics.Editor.UnityCli
{
    public static class ElympicsBuildCliCommands
    {
        [CliCommand(ElympicsCliNames.Group, "build_server",
            "Build the active game's Linux dedicated server into serverbuild/Engine (the Linux Dedicated Server module must be installed). "
            + "Takes minutes: run it with --detach, or raise the CLI's --timeout.",
            Tags = new[] { "elympics/build" })]
        public static object BuildServer([CliArg("development", "Make a development build.")] bool development = false) => CliRun.Run(() =>
        {
            RequireReadyToBuild();
            var game = CliGames.RequireActiveGame(CliGames.RequireConfig());
            var report = BuildTools.BuildServerLinux(development ? BuildOptions.Development : BuildOptions.None);
            ThrowIfFailed(report);
            return new
            {
                status = "built",
                result = report.summary.result.ToString(),
                report.summary.outputPath,
                totalSizeBytes = (long)report.summary.totalSize,
                durationSeconds = report.summary.totalTime.TotalSeconds,
                warnings = report.summary.totalWarnings,
                gameId = game.GameId,
                gameVersion = game.GameVersion,
            };
        });

        private static void RequireReadyToBuild()
        {
            CliRun.RequireNotPlaying("Builds can't run in Play mode.");
            CliRun.RequireNoCompileErrors();
        }

        private static void ThrowIfFailed(BuildReport report)
        {
            if (report.summary.result == BuildResult.Succeeded)
                return;
            if (BuildTools.HasMissingModuleError(report))
                throw new ElympicsCliException(ElympicsCliErrors.MissingBuildModule, BuildTools.MissingModuleErrorMessage + ".",
                    "add the modules to this Editor in Unity Hub (Installs > ... > Add modules), restart the Editor, then retry.");
            var errors = report.steps.SelectMany(step => step.messages).Where(message => message.type is LogType.Error or LogType.Exception)
                .Select(message => message.content.Split('\n')[0]).Distinct().Take(5).ToList();
            throw new ElympicsCliException(ElympicsCliErrors.BuildFailed,
                $"The server build {report.summary.result}{(errors.Count > 0 ? ": " + string.Join(" | ", errors) : ".")}",
                "fix the build errors (console get --level error has them all), then retry.");
        }
    }
}
