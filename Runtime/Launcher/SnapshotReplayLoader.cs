#nullable enable

using System;
using System.IO;
using System.Threading;
using Elympics.Cysharp.Threading.Tasks;
using Elympics.SnapshotAnalysis.Retrievers;
using Elympics.SnapshotAnalysis.Serialization;
using UnityEngine.Networking;

namespace Elympics
{
    internal static class SnapshotReplayLoader
    {
        public readonly struct Result
        {
            public SnapshotAnalysisRetriever? Retriever { get; }
            public ElympicsLaunchFailure? Failure { get; }

            private Result(SnapshotAnalysisRetriever? retriever, ElympicsLaunchFailure? failure)
            {
                Retriever = retriever;
                Failure = failure;
            }

            public static Result Loaded(SnapshotAnalysisRetriever retriever) => new(retriever, null);
            public static Result Failed(ElympicsLaunchErrorCode code, string message) => new(null, new ElympicsLaunchFailure(code, message));
        }

        // Local files are unreachable on WebGL, and leaving the local retriever out keeps its code out of WebGL builds.
        public static bool LocalReplayExists(string path, out string error)
        {
#if UNITY_WEBGL && !UNITY_EDITOR
            error = $"The replay path {ElympicsLaunchPlatform.NoLocalFilesMessage}.";
            return false;
#else
            return EditorSnapshotAnalysisRetriever.TryResolvePath(path, out _, out error);
#endif
        }

        /// <summary>
        /// A failed download is <see cref="ElympicsLaunchErrorCode.ConnectionFailed"/>;
        /// an unreadable replay or one of another game version is <see cref="ElympicsLaunchErrorCode.InvalidPayload"/>.
        /// </summary>
        /// <exception cref="OperationCanceledException"><paramref name="ct"/> was cancelled during the download.</exception>
        public static async UniTask<Result> LoadAsync(SnapshotReplayLaunchData data, ElympicsGameConfig gameConfig, CancellationToken ct)
        {
            if (data.Preloaded != null)
                return Check(data.Preloaded, gameConfig);
            SnapshotAnalysisRetriever retriever;
            if (data.IsUrl)
            {
                byte[] bytes;
                try
                {
                    bytes = await DownloadAsync(data.Path, ct);
                }
                catch (Exception e) when (e is not OperationCanceledException)
                {
                    var reason = IsBlobOutsideWebGl(data.Path) ? "blob: URLs load only in WebGL builds" : e.Message;
                    return Result.Failed(ElympicsLaunchErrorCode.ConnectionFailed, $"Could not download replay {data.Path}: {reason}");
                }
                if (bytes == null || bytes.Length == 0)
                    return Result.Failed(ElympicsLaunchErrorCode.InvalidPayload, EmptyMessage);
                if (IsGzipped(bytes))
                    return Result.Failed(ElympicsLaunchErrorCode.InvalidPayload, GzippedMessage);
                try
                {
                    retriever = new InMemorySnapshotAnalysisRetriever(SnapshotDeserializer.DeserializeSnapshots(new MemoryStream(bytes, 0, bytes.Length, false, true)));
                }
                catch (Exception e)
                {
                    return Result.Failed(ElympicsLaunchErrorCode.InvalidPayload, $"Could not read replay {data.Path}: {Describe(e)}");
                }
            }
            else
            {
#if UNITY_WEBGL && !UNITY_EDITOR
                return Result.Failed(ElympicsLaunchErrorCode.UnsupportedMode, $"The replay path {ElympicsLaunchPlatform.NoLocalFilesMessage}.");
#else
                if (EditorSnapshotAnalysisRetriever.TryResolvePath(data.Path, out var resolvedPath, out _) && StartsWithGzipMagic(resolvedPath))
                    return Result.Failed(ElympicsLaunchErrorCode.InvalidPayload, GzippedMessage);
                try
                {
                    retriever = new EditorSnapshotAnalysisRetriever(data.Path);
                }
                catch (Exception e)
                {
                    return Result.Failed(ElympicsLaunchErrorCode.InvalidPayload, $"Could not read replay {data.Path}: {Describe(e)}");
                }
#endif
            }
            return Check(retriever, gameConfig);
        }

        // GZipStream has failed on Unity WebGL with native-library errors, so the host decompresses.
        internal const string GzippedMessage = "The replay file is gzipped; decompress it before loading.";

        internal const string EmptyMessage = "The replay file is empty.";

        private static bool IsBlobOutsideWebGl(string url)
        {
#if UNITY_WEBGL && !UNITY_EDITOR
            return false;
#else
            return url.StartsWith(SnapshotReplayLaunchData.BlobScheme, StringComparison.OrdinalIgnoreCase);
#endif
        }

        private static bool IsGzipped(byte[]? bytes) => bytes is { Length: >= 2 } && bytes[0] == 0x1F && bytes[1] == 0x8B;

#if !(UNITY_WEBGL && !UNITY_EDITOR)
        private static bool StartsWithGzipMagic(string path)
        {
            try
            {
                using var stream = File.OpenRead(path);
                var header = new byte[2];
                return stream.Read(header, 0, 2) == 2 && IsGzipped(header);
            }
            catch (Exception)
            {
                return false;
            }
        }
#endif

        private static Result Check(SnapshotAnalysisRetriever retriever, ElympicsGameConfig gameConfig) =>
            TryCheckVersion(retriever, gameConfig, out var failure) ? Result.Loaded(retriever) : Result.Failed(failure!.Code, failure.message);

        /// <summary>Inner exceptions carry the actual cause of a failed read.</summary>
        private static string Describe(Exception e)
        {
            var message = e.Message;
            for (var inner = e.InnerException; inner != null; inner = inner.InnerException)
                message += $" {inner.GetType().Name}: {inner.Message}";
            return message;
        }

        private static async UniTask<byte[]> DownloadAsync(string url, CancellationToken ct)
        {
            using var request = UnityWebRequest.Get(url);
            // UniTask throws UnityWebRequestException for connection errors and non-2xx responses.
            _ = await request.SendWebRequest().WithCancellation(ct);
            return request.downloadHandler.data;
        }

        internal static bool TryCheckVersion(SnapshotAnalysisRetriever retriever, ElympicsGameConfig gameConfig, out ElympicsLaunchFailure? failure)
        {
            failure = null;
            var replayVersion = retriever.Replay.InitData.GameVersion;
            if (replayVersion == gameConfig.GameVersion)
                return true;
            failure = new ElympicsLaunchFailure(ElympicsLaunchErrorCode.InvalidPayload,
                $"Game version mismatch. The replay was recorded with game version {replayVersion} and the current game version is {gameConfig.GameVersion}. "
                + "Use a matching version of the game to watch this replay.");
            return false;
        }
    }
}
