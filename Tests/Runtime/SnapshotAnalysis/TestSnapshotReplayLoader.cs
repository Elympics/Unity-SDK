#nullable enable

using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text.RegularExpressions;
using System.Threading;
using Elympics.Cysharp.Threading.Tasks;
using Elympics.Replication;
using Elympics.SnapshotAnalysis;
using Elympics.SnapshotAnalysis.Serialization;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace Elympics.Tests.SnapshotAnalysis
{
    [Category("SnapshotReplay")]
    public class TestSnapshotReplayLoader
    {
        private const string GameVersion = "7";

        private ElympicsGameConfig _config = null!;
        private string _directory = null!;

        [SetUp]
        public void SetUp()
        {
            _config = ScriptableObject.CreateInstance<ElympicsGameConfig>();
            _config.GameVersion = GameVersion;
            _directory = Path.Combine(Path.GetTempPath(), "ElympicsReplayTests-" + Guid.NewGuid().ToString("N"));
            _ = Directory.CreateDirectory(_directory);
        }

        [TearDown]
        public void TearDown()
        {
            UnityEngine.Object.DestroyImmediate(_config);
            Directory.Delete(_directory, true);
        }

        private static async UniTask<byte[]> GetReplayBytesAsync(string gameVersion)
        {
            var serializer = new LatestMessagePackSerializer();
            using var stream = new MemoryStream();
            await serializer.SerializeVersionToStream(stream, SerializationUtil.LatestVersion);
            await serializer.SerializeToStream(stream, new SnapshotSaverInitData("test", "game", "id", gameVersion, 1, "sdk", 0.03f, default, null, new List<InitialMatchPlayerDataGuid>()));
            await ReplayPackageChecksum.WritePackageAsync(serializer, stream, new SnapshotSerializationPackage { End = new ReplayEndRecord { PackageCount = 1 } });
            return stream.ToArray();
        }

        private async UniTask<string> WriteReplay(string gameVersion, string name = "match")
        {
            var path = Path.Combine(_directory, name + EditorSnapshotAnalysisCollector.DefaultFileExtension);
            File.WriteAllBytes(path, await GetReplayBytesAsync(gameVersion));
            return path;
        }

        private UniTask<SnapshotReplayLoader.Result> Load(string path) =>
            SnapshotReplayLoader.LoadAsync(new SnapshotReplayLaunchData(path), _config, CancellationToken.None);

        [UnityTest]
        public IEnumerator LocalReplayIsLoaded() => UniTask.ToCoroutine(async () =>
        {
            var path = await WriteReplay(GameVersion);

            var result = await Load(path);

            Assert.That(result.Failure, Is.Null, result.Failure?.ToString());
            Assert.That(result.Retriever!.Replay.InitData.GameVersion, Is.EqualTo(GameVersion));
        });

        [UnityTest]
        public IEnumerator LocalReplayWithoutExtensionAndByDirectoryIsLoaded() => UniTask.ToCoroutine(async () =>
        {
            var path = await WriteReplay(GameVersion);

            Assert.That((await Load(path[..^EditorSnapshotAnalysisCollector.DefaultFileExtension.Length])).Failure, Is.Null);
            Assert.That((await Load(_directory + Path.DirectorySeparatorChar)).Failure, Is.Null);
        });

        [UnityTest]
        public IEnumerator MissingLocalReplayIsInvalidPayload() => UniTask.ToCoroutine(async () =>
        {
            var result = await Load(Path.Combine(_directory, "missing"));
            Assert.That(result.Failure!.Code, Is.EqualTo(ElympicsLaunchErrorCode.InvalidPayload));
        });

        [UnityTest]
        public IEnumerator ReplayOfOtherGameVersionIsInvalidPayload() => UniTask.ToCoroutine(async () =>
        {
            var result = await Load(await WriteReplay("other"));

            Assert.That(result.Failure!.Code, Is.EqualTo(ElympicsLaunchErrorCode.InvalidPayload));
            Assert.That(result.Failure.message, Does.Contain("version"));
        });

        [UnityTest]
        public IEnumerator GzippedLocalReplayFailsWithAClearReason() => UniTask.ToCoroutine(async () =>
        {
            var path = Path.Combine(_directory, "zipped" + EditorSnapshotAnalysisCollector.DefaultFileExtension);
            await using (var file = File.Create(path))
            await using (var zip = new System.IO.Compression.GZipStream(file, System.IO.Compression.CompressionLevel.Fastest))
            {
                var bytes = await GetReplayBytesAsync(GameVersion);
                zip.Write(bytes, 0, bytes.Length);
            }

            var result = await Load(path);

            Assert.That(result.Failure!.Code, Is.EqualTo(ElympicsLaunchErrorCode.InvalidPayload));
            Assert.That(result.Failure.message, Is.EqualTo(SnapshotReplayLoader.GzippedMessage));
        });

        #region URL

        private sealed class OneShotServer : IDisposable
        {
            private readonly HttpListener _listener = new();
            public string Url { get; }

            public OneShotServer(int status, byte[] body)
            {
                var port = GetFreePort();
                // 127.0.0.1, not localhost: the web request may resolve localhost to ::1, where the listener is not bound.
                Url = $"http://127.0.0.1:{port}/replay{EditorSnapshotAnalysisCollector.DefaultFileExtension}";
                _listener.Prefixes.Add($"http://127.0.0.1:{port}/");
                _listener.Start();
                ServeAsync(status, body).Forget();
            }

            private async UniTaskVoid ServeAsync(int status, byte[] body)
            {
                try
                {
                    var context = await _listener.GetContextAsync().AsUniTask();
                    context.Response.StatusCode = status;
                    await context.Response.OutputStream.WriteAsync(body, 0, body.Length).AsUniTask();
                    context.Response.Close();
                }
                catch (Exception e) when (e is ObjectDisposedException or HttpListenerException or InvalidOperationException)
                {
                    // The listener was closed before a request arrived or while it was answered.
                }
            }

            private static int GetFreePort()
            {
                var socket = new TcpListener(IPAddress.Loopback, 0);
                socket.Start();
                var port = ((IPEndPoint)socket.LocalEndpoint).Port;
                socket.Stop();
                return port;
            }

            public void Dispose() => _listener.Close();
        }

        [UnityTest]
        [UnityPlatform(RuntimePlatform.WindowsEditor, RuntimePlatform.OSXEditor, RuntimePlatform.LinuxEditor)]
        public IEnumerator ReplayFromUrlIsLoaded() => UniTask.ToCoroutine(async () =>
        {
            using var server = new OneShotServer(200, await GetReplayBytesAsync(GameVersion));

            var result = await Load(server.Url);

            Assert.That(result.Failure, Is.Null, result.Failure?.ToString());
            Assert.That(result.Retriever!.Replay.InitData.GameVersion, Is.EqualTo(GameVersion));
        });

        [UnityTest]
        [UnityPlatform(RuntimePlatform.WindowsEditor, RuntimePlatform.OSXEditor, RuntimePlatform.LinuxEditor)]
        public IEnumerator BlobUrlOutsideWebGlSaysItLoadsOnlyInWebGl() => UniTask.ToCoroutine(async () =>
        {
            var failure = (await Load("blob:http://127.0.0.1/00000000-0000-0000-0000-000000000000")).Failure!;

            Assert.That(failure.Code, Is.EqualTo(ElympicsLaunchErrorCode.ConnectionFailed));
            Assert.That(failure.message, Does.Contain("blob: URLs load only in WebGL builds"));
        });

        [UnityTest]
        [UnityPlatform(RuntimePlatform.WindowsEditor, RuntimePlatform.OSXEditor, RuntimePlatform.LinuxEditor)]
        public IEnumerator ReplayUrlWithErrorStatusIsConnectionFailed() => UniTask.ToCoroutine(async () =>
        {
            using var server = new OneShotServer(404, Array.Empty<byte>());
            Assert.That((await Load(server.Url)).Failure!.Code, Is.EqualTo(ElympicsLaunchErrorCode.ConnectionFailed));
        });

        [UnityTest]
        [UnityPlatform(RuntimePlatform.WindowsEditor, RuntimePlatform.OSXEditor, RuntimePlatform.LinuxEditor)]
        public IEnumerator UnreadableReplayFromUrlIsInvalidPayload() => UniTask.ToCoroutine(async () =>
        {
            using var server = new OneShotServer(200, new byte[] { 1, 2, 3 });
            Assert.That((await Load(server.Url)).Failure!.Code, Is.EqualTo(ElympicsLaunchErrorCode.InvalidPayload));
        });

        [UnityTest]
        [UnityPlatform(RuntimePlatform.WindowsEditor, RuntimePlatform.OSXEditor, RuntimePlatform.LinuxEditor)]
        public IEnumerator GzippedReplayFromUrlFailsWithAClearReason() => UniTask.ToCoroutine(async () =>
        {
            using var server = new OneShotServer(200, new byte[] { 0x1F, 0x8B, 8, 0, 0, 0 });

            var result = await SnapshotReplayLoader.LoadAsync(new SnapshotReplayLaunchData(server.Url), _config, CancellationToken.None);

            Assert.That(result.Failure!.message, Is.EqualTo(SnapshotReplayLoader.GzippedMessage));
        });

        [UnityTest]
        [UnityPlatform(RuntimePlatform.WindowsEditor, RuntimePlatform.OSXEditor, RuntimePlatform.LinuxEditor)]
        public IEnumerator EmptyReplayFromUrlIsInvalidPayload() => UniTask.ToCoroutine(async () =>
        {
            using var server = new OneShotServer(200, Array.Empty<byte>());

            var result = await Load(server.Url);

            Assert.That(result.Failure!.Code, Is.EqualTo(ElympicsLaunchErrorCode.InvalidPayload));
            Assert.That(result.Failure.message, Is.EqualTo(SnapshotReplayLoader.EmptyMessage));
        });

        #endregion

        #region FailedToStart through GameSceneManager

        private static void ExpectLog(LogType type, string pattern) => LogAssert.Expect(type, new Regex(pattern));

        private async UniTask<List<string>> RunLaunchAsync(string mode, string? replayPath, Func<ElympicsGameConfig?> loadGameConfig, bool wireScene = false, IElympicsMatchLifecycleSink? launcherTracker = null)
        {
            var reasons = new List<string>();
            void RecordFailure(string reason) => reasons.Add(reason);
            var gameObject = new GameObject(nameof(RunLaunchAsync));
            GameObject? serverObject = null;
            ReplayController.FailedToStart += RecordFailure;
            try
            {
                var manager = gameObject.AddComponent<GameSceneManager>();
                if (wireScene)
                    serverObject = WireScene(manager, gameObject);
                await manager.RunFromLaunchModeAsync(mode, replayPath, null, null, loadGameConfig, (_, _) => { }, launcherTracker);
            }
            finally
            {
                ReplayController.FailedToStart -= RecordFailure;
                ElympicsWorld.Current = null!;
                UnityEngine.Object.DestroyImmediate(gameObject);
                if (serverObject != null)
                    UnityEngine.Object.DestroyImmediate(serverObject);
            }
            return reasons;
        }

        private static GameObject WireScene(GameSceneManager manager, GameObject gameObject)
        {
            const System.Reflection.BindingFlags flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
            var behavioursManager = gameObject.AddComponent<ElympicsBehavioursManager>();
            behavioursManager.factory = gameObject.AddComponent<ElympicsFactory>();
            var client = gameObject.AddComponent<ElympicsClient>();
            var serverObject = new GameObject(nameof(WireScene) + "Server", typeof(ElympicsServer));
            var server = serverObject.GetComponent<ElympicsServer>();
            ReplayClientTests.ClearLinkedLogic(server);
            typeof(GameSceneManager).GetField("elympicsBehavioursManager", flags)!.SetValue(manager, behavioursManager);
            typeof(GameSceneManager).GetField("elympicsClient", flags)!.SetValue(manager, client);
            typeof(GameSceneManager).GetField("elympicsServer", flags)!.SetValue(manager, server);
            return serverObject;
        }

        [UnityTest]
        public IEnumerator ReplayLaunchWithoutGameConfigRaisesFailedToStart() => UniTask.ToCoroutine(async () =>
        {
            ExpectLog(LogType.Error, "The match could not start: UnknownGame");
            var reasons = await RunLaunchAsync(LaunchDataFromParameters.SnapshotReplay, null, () => null);

            Assert.That(reasons, Is.EqualTo(new[] { "Game config not found." }));
        });

        [UnityTest]
        [UnityPlatform(RuntimePlatform.WindowsEditor, RuntimePlatform.OSXEditor, RuntimePlatform.LinuxEditor)]
        public IEnumerator ReplayLaunchOfAMissingFileRaisesFailedToStart() => UniTask.ToCoroutine(async () =>
        {
            var missing = Path.Combine(_directory, "missing");
            ExpectLog(LogType.Error, "The match could not start: InvalidPayload");
            var reasons = await RunLaunchAsync(LaunchDataFromParameters.SnapshotReplay, missing, () => _config);

            Assert.That(reasons, Has.Count.EqualTo(1));
            Assert.That(reasons[0], Does.Contain(missing));
        });

        [UnityTest]
        [UnityPlatform(RuntimePlatform.WindowsEditor, RuntimePlatform.OSXEditor, RuntimePlatform.LinuxEditor)]
        public IEnumerator ReplayLaunchWithAFailedDownloadRaisesFailedToStart() => UniTask.ToCoroutine(async () =>
        {
            using var server = new OneShotServer(404, Array.Empty<byte>());

            ExpectLog(LogType.Error, "The match could not start: ConnectionFailed");
            var reasons = await RunLaunchAsync(LaunchDataFromParameters.SnapshotReplay, server.Url, () => _config);

            Assert.That(reasons, Has.Count.EqualTo(1));
            Assert.That(reasons[0], Does.Contain("Could not download"));
        });

        [UnityTest]
        [UnityPlatform(RuntimePlatform.WindowsEditor, RuntimePlatform.OSXEditor, RuntimePlatform.LinuxEditor)]
        public IEnumerator ReplayLaunchOfAReplayWithoutPlayersRaisesFailedToStart() => UniTask.ToCoroutine(async () =>
        {
#if UNITY_SERVER
            Assert.Ignore("A server build launches ReplayServerInitializer, which does not pick a player.");
#endif
            var path = await WriteReplay(GameVersion);

            ExpectLog(LogType.Exception, "The replay has no players");
            ExpectLog(LogType.Error, "The match could not start: SceneLoadFailed");
            var reasons = await RunLaunchAsync(LaunchDataFromParameters.SnapshotReplay, path, () => _config, wireScene: true);

            Assert.That(reasons, Has.Count.EqualTo(1));
            Assert.That(reasons[0], Does.Contain("Initializing the gameplay scene failed"));
            Assert.That(reasons[0], Does.Contain("no players"));
        });

        [UnityTest]
        public IEnumerator ReplayLaunchWhereLoadingTheGameConfigThrowsRaisesFailedToStart() => UniTask.ToCoroutine(async () =>
        {
            ExpectLog(LogType.Exception, "InvalidOperationException: config");
            ExpectLog(LogType.Error, "The match could not start: InternalError");
            var reasons = await RunLaunchAsync(LaunchDataFromParameters.SnapshotReplay, null, () => throw new InvalidOperationException("config"));

            Assert.That(reasons, Has.Count.EqualTo(1));
            Assert.That(reasons[0], Does.Contain(nameof(InvalidOperationException)));
            Assert.That(reasons[0], Does.Contain("config"));
        });

        [UnityTest]
        public IEnumerator ThrowingSinkOnAFailedLaunchRaisesFailedToStartOnce() => UniTask.ToCoroutine(async () =>
        {
            ExpectLog(LogType.Exception, "InvalidOperationException: sink");
            var reasons = await RunLaunchAsync(LaunchDataFromParameters.SnapshotReplay, null, () => null, launcherTracker: new ThrowingSink());

            Assert.That(reasons, Is.EqualTo(new[] { "Game config not found." }));
        });

        [UnityTest]
        [UnityPlatform(RuntimePlatform.WindowsEditor, RuntimePlatform.OSXEditor, RuntimePlatform.LinuxEditor)]
        public IEnumerator ThrowingSinkOnAFailedSceneInitializationRaisesFailedToStartOnce() => UniTask.ToCoroutine(async () =>
        {
#if UNITY_SERVER
            Assert.Ignore("A server build launches ReplayServerInitializer, which does not pick a player.");
#endif
            var path = await WriteReplay(GameVersion);

            ExpectLog(LogType.Exception, "The replay has no players");
            ExpectLog(LogType.Exception, "InvalidOperationException: sink");
            var reasons = await RunLaunchAsync(LaunchDataFromParameters.SnapshotReplay, path, () => _config, wireScene: true, launcherTracker: new ThrowingSink());

            Assert.That(reasons, Has.Count.EqualTo(1));
            Assert.That(reasons[0], Does.Contain("Initializing the gameplay scene failed"));
        });

        private sealed class ThrowingSink : IElympicsMatchLifecycleSink
        {
            public void SceneInitializationFailed(ElympicsLaunchErrorCode code, string message) => throw new InvalidOperationException("sink");
            public void MatchJoined() { }
            public void JoinFailed(string message) { }
            public void MatchEnded(Guid matchId) { }
            public void Disconnected(bool byServer) { }
            public void MatchFailed(string message) { }
        }

        [UnityTest]
        public IEnumerator FailedLaunchOfAnotherModeDoesNotRaiseFailedToStart() => UniTask.ToCoroutine(async () =>
        {
            ExpectLog(LogType.Error, "The match could not start: UnknownGame");
            var reasons = await RunLaunchAsync(LaunchDataFromParameters.SinglePlayer, null, () => null);

            Assert.That(reasons, Is.Empty);
        });

        #endregion
    }
}
