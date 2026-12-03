using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Threading;
using Elympics.Core.Logger;
using Elympics.Cysharp.Threading.Tasks;
using Elympics.Editor;
using Elympics.Editor.Communication;
using JetBrains.Annotations;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEngine;
using CompressionLevel = System.IO.Compression.CompressionLevel;

namespace Elympics.Editor
{
    internal sealed class ElympicsPackFailedException : ElympicsException
    {
        public ElympicsPackFailedException(string message, Exception innerException)
            : base(message, innerException)
        { }
    }
}

namespace Elympics
{
    /// <summary>Entry points for <c>-executeMethod</c> uploads from batch mode, with a developer account.</summary>
    public static class ElympicsWebIntegration
    {
        private const string PackFileName = "pack.zip";
        private const string DirectoryNameToUpload = "Games";
        private const string EngineSubdirectory = "Engine";

        private static async UniTask LoginAsync(string username, string password, CancellationToken ct = default)
        {
            ElympicsLogger.LogInfo($"Logging in as {username}");
            var userName = await ElympicsEditorApi.LoginAsync(username, password, ct: ct);
            ElympicsLogger.LogInfo($"Logged to ElympicsWeb as {userName}.");
        }

        private static ElympicsGameConfig RequireCurrentGameConfig() =>
            ElympicsConfig.LoadCurrentElympicsGameConfig() ?? throw new ElympicsException("Current game config is null");

        private static async UniTask<BuildReport> BuildPackAndUploadServerAsync(ElympicsGameConfig gameConfig, BuildOptions options, CancellationToken ct)
        {
            var buildReport = BuildTools.BuildServerLinux(options);
            if (buildReport.summary.result != BuildResult.Succeeded)
                return buildReport;

            await PackAndUploadServerAsync(gameConfig, null, ct);
            return buildReport;
        }

        private static async UniTask PackAndUploadServerAsync(ElympicsGameConfig gameConfig, int? timeoutSeconds, CancellationToken ct)
        {
            var enginePath = Pack(gameConfig.GameId, gameConfig.GameVersion, BuildTools.EnginePath, EngineSubdirectory);
            await ElympicsEditorApi.UploadServerAsync(gameConfig.GameId, gameConfig.GameVersion, enginePath, timeoutSeconds, ct);
            ElympicsLogger.LogInfo($"Uploaded game {gameConfig.GameName} with version {gameConfig.GameVersion}.");
        }

        [PublicAPI]
        public static void UploadStreamingAssetsInBatchmode(
            string username,
            string password,
            string gameId,
            string streamingAssetsPath,
            string version,
            StreamingAssetsLayout layout)
        {
            ValidateGameId(gameId);
            LoginAsDeveloper(username, password);
            _ = ElympicsEditorApi.RunBlocking(ct => ElympicsEditorApi.UploadStreamingAssetsAsync(gameId, streamingAssetsPath, version, layout, null, ct: ct));
        }

        [PublicAPI]
        public static void UploadClientBuildInBatchmode(
            string username,
            string password,
            string clientBuildPath,
            string gameId,
            string clientGameVersion,
            string serverGameVersion)
        {
            ValidateGameId(gameId);
            LoginAsDeveloper(username, password);
            _ = ElympicsEditorApi.RunBlocking(ct => ElympicsEditorApi.UploadClientBuildAsync(gameId, clientBuildPath, clientGameVersion, serverGameVersion, null, ct: ct));
            ElympicsLogger.LogInfo("Client build uploaded successfully.");
        }

        [UsedImplicitly]
        public static void BuildAndUploadServerInBatchmode(string username, string password, BuildOptions additionalOptions = BuildOptions.None)
        {
            var result = BuildAndUploadServerInBatchmodeWithBuildReport(username, password, additionalOptions);
            if (result.summary.result != BuildResult.Succeeded)
            {
                foreach (var reportStep in result.steps)
                    foreach (var error in reportStep.messages.Where(m => m.type is LogType.Error or LogType.Exception))
                        Debug.Log($"Found an {error.type} in build step {reportStep.name}:\n {error.content}");

                throw new ElympicsException("Build failed");
            }
        }

        [PublicAPI]
        public static BuildReport BuildAndUploadServerInBatchmodeWithBuildReport(string username, string password, BuildOptions additionalOptions = BuildOptions.None)
        {
            LoginAsDeveloper(username, password);
            var currentGameConfig = RequireCurrentGameConfig();
            return ElympicsEditorApi.RunBlocking(ct => BuildPackAndUploadServerAsync(currentGameConfig, additionalOptions, ct));
        }

        private static void ValidateGameId(string gameId)
        {
            if (!Guid.TryParse(gameId, out _))
                throw new ArgumentException($"Game ID '{gameId}' is not a valid GUID. Pass the ID of an Elympics game.", nameof(gameId));
        }

        private static void LoginAsDeveloper(string username, string password)
        {
            _ = ElympicsConfig.LoadCurrentElympicsGameConfig() ?? throw new ElympicsException("No Elympics game config found. Configure your game before trying to build a server.");
            if (string.IsNullOrEmpty(username))
                throw new ArgumentException("An Elympics developer account username is required for batch-mode uploads.", nameof(username));
            if (string.IsNullOrEmpty(password))
                throw new ArgumentException("An Elympics developer account password is required for batch-mode uploads.", nameof(password));

            ElympicsEditorApi.RunBlocking(ct => LoginAsync(username, password, ct));
        }

        private static string Pack(string gameId, string gameVersion, string buildPath, string targetSubdirectory)
        {
            var destinationDirectoryPath = Path.Combine(DirectoryNameToUpload, gameId, gameVersion, targetSubdirectory);
            var destinationFilePath = Path.Combine(destinationDirectoryPath, PackFileName);
            try
            {
                ElympicsLogger.LogInfo($"Trying to pack {targetSubdirectory}...");
                _ = Directory.CreateDirectory(destinationDirectoryPath);
                if (File.Exists(destinationFilePath))
                    File.Delete(destinationFilePath);
                _ = Directory.CreateDirectory(buildPath);
                CreateZipFromDirectory(buildPath, destinationFilePath);
            }
            catch (Exception e)
            {
                throw new ElympicsPackFailedException($"Packing {targetSubdirectory} into {destinationFilePath} failed: {e.Message}", e);
            }
            return destinationFilePath;
        }

        /// <summary>Like <c>ZipFile.CreateFromDirectory(source, destination, CompressionLevel.Optimal, false)</c>, which needs
        /// the System.IO.Compression.FileSystem facade (missing on CoreCLR and from generated csprojs).</summary>
        internal static void CreateZipFromDirectory(string sourceDirectory, string destinationFile)
        {
            var root = Path.GetFullPath(sourceDirectory).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            using var archive = new ZipArchive(File.Create(destinationFile), ZipArchiveMode.Create);
            foreach (var info in new DirectoryInfo(root).EnumerateFileSystemInfos("*", SearchOption.AllDirectories))
            {
                var name = info.FullName[(root.Length + 1)..].Replace('\\', '/');
                if (info is DirectoryInfo directory)
                {
                    if (!directory.EnumerateFileSystemInfos().Any())
                        _ = archive.CreateEntry(name + "/");
                    continue;
                }

                var entry = archive.CreateEntry(name, CompressionLevel.Optimal);
                entry.LastWriteTime = ClampToZipTimestamp(info.LastWriteTime);
                using var input = ((FileInfo)info).OpenRead();
                using var output = entry.Open();
                input.CopyTo(output);
            }
        }

        private static readonly DateTime MinZipTimestamp = new(1980, 1, 1);
        private static readonly DateTime MaxZipTimestamp = new(2107, 12, 31, 23, 59, 58);

        // Zip entries store DOS dates (1980-2107), and ZipArchiveEntry.LastWriteTime throws outside of that range.
        private static DateTime ClampToZipTimestamp(DateTime time) =>
            time < MinZipTimestamp ? MinZipTimestamp : time > MaxZipTimestamp ? MaxZipTimestamp : time;
    }
}
