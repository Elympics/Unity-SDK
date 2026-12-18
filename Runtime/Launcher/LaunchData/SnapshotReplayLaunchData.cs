#nullable enable

using System;
using Elympics.SnapshotAnalysis.Retrievers;
using JetBrains.Annotations;
using UnityEngine;

namespace Elympics
{
    [PublicAPI]
    public sealed class SnapshotReplayLaunchData : LaunchData
    {
        /// <summary>
        /// An http(s) or blob: URL of a replay file, downloaded before the gameplay scene loads. Otherwise a local replay file,
        /// or a directory ending with a separator, in which case its newest replay file is used. Only URLs work on WebGL.
        /// </summary>
        public string Path { get; }

        /// <summary>The player to replay as: the one with this user ID, else the one with <see cref="Player"/>, else the lowest-numbered human player.</summary>
        public Guid? UserId { get; }

        public int? Player { get; }

        public SnapshotReplayLaunchData(string path) => Path = path ?? string.Empty;

        public SnapshotReplayLaunchData(string path, Guid? userId, int? player)
            : this(path)
        {
            UserId = userId;
            Player = player;
        }

        /// <summary>A replay the caller has already loaded. No path is read; only its game version is checked.</summary>
        internal SnapshotReplayLaunchData(SnapshotAnalysisRetriever preloaded, Guid? userId = null, int? player = null, bool startPaused = false)
        {
            Path = string.Empty;
            Preloaded = preloaded;
            UserId = userId;
            Player = player;
            StartPaused = startPaused;
        }

        internal SnapshotAnalysisRetriever? Preloaded { get; }

        /// <summary>Opens the replay paused at its start instead of playing it at once.</summary>
        internal bool StartPaused { get; }

        internal override string ModeName => "SnapshotReplay";

        internal bool IsUrl => Path.StartsWith(BlobScheme, StringComparison.OrdinalIgnoreCase)
            || (Uri.TryCreate(Path, UriKind.Absolute, out var uri) && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps));

        internal const string BlobScheme = "blob:";

        internal override bool TryValidate(ElympicsGameConfig gameConfig, ElympicsLaunchPlatform platform, out ElympicsLaunchFailure? failure)
        {
            failure = null;
            if (Preloaded != null)
                return true;
            if (string.IsNullOrWhiteSpace(Path))
                return Fail(ElympicsLaunchErrorCode.InvalidPayload, $"{nameof(Path)} is required.", out failure);
            if (IsUrl)
                return true;
            if (!platform.HasLocalFiles)
                return Fail(ElympicsLaunchErrorCode.UnsupportedMode, $"{nameof(Path)} {ElympicsLaunchPlatform.NoLocalFilesMessage}.", out failure);
            if (!SnapshotReplayLoader.LocalReplayExists(Path, out var message))
                return Fail(ElympicsLaunchErrorCode.InvalidPayload, message, out failure);
            return true;
        }

        private protected override GameSceneInitializer CreateInitializer(GameSceneLaunchContext context)
        {
            var retriever = context.SnapshotRetriever ?? throw new ElympicsException("Snapshot replay launch without a loaded replay.");
#if UNITY_SERVER
            return new ReplayServerInitializer(retriever, ReadReportPathParameter());
#elif UNITY_EDITOR
            if (ReplayControllerHooks.Host?.UseServerView == true)
                return new ReplayServerInitializer(retriever, ReadReportPathParameter());
            return new ReplayClientInitializer(retriever, UserId, Player, () => ReplayControllerHooks.Host?.GetManipulator(), StartPaused);
#else
            return new ReplayClientInitializer(retriever, UserId, Player, null, StartPaused);
#endif
        }

        private static string? ReadReportPathParameter() =>
            ApplicationParameters.IsInitialized || Application.isEditor ? ApplicationParameters.Parameters.ReplayReport.GetValue() : null;
    }
}
