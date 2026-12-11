using System;
using System.Collections;
using System.Collections.Generic;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using Elympics.Communication.Models;
using Elympics.Cysharp.Threading.Tasks;
using Elympics.GameEngine.Libraries.WebRtc;
using MatchTcpLibrary.TransportLayer.Interfaces;
using NUnit.Framework;
using Plugins.Elympics.Runtime.Communication.HalfRemote;
using UnityConnectors.HalfRemote;
using UnityConnectors.HalfRemote.Ntp;
using UnityEngine;
using UnityEngine.Networking;
using UnityEngine.TestTools;
using WebRtcWrapper;

namespace Elympics.Tests.UnityConnectors.HalfRemote
{
    [TestFixture]
    public class HalfRemoteGameEngineServerTests
    {
        private const string UserId = "p0";

        // Stopping the native context while libwebrtc's threads still wind down a closed connection crashed Unity in CI.
        [UnityTearDown]
        public IEnumerator WaitForWebRtcThreadsToDrain() => UniTask.ToCoroutine(() => UniTask.Delay(500, DelayType.Realtime));

        // With ELYMPICS_LAZY_WEBRTC_CONTEXT, stops the native context now instead of on quit, where it crashed Unity in CI.
        [OneTimeTearDown]
        public void DisposeWebRtcContext() => EditorWebRtcContext.Dispose();

        [TestCase("127.0.0.1", ExpectedResult = "http://127.0.0.1:9200/")]
        [TestCase("192.168.1.5", ExpectedResult = "http://192.168.1.5:9200/")]
        [TestCase("0.0.0.0", ExpectedResult = "http://*:9200/")]
        public string SignalingServerListensOnTheConfiguredAddress(string address) =>
            SimpleHttpSignalingServer.FormatPrefix(new IPEndPoint(IPAddress.Parse(address), 9200));

        [UnityTest]
        public IEnumerator WebRtcTest() => UniTask.ToCoroutine(async () =>
        {
            const int webPort = 7895;

            var httpClient = new SimpleHttpSignalingClient(new Uri($"http://{IPAddress.Loopback}:{webPort}/v2/doSignaling/{Guid.Empty}"));
            var webRtcClient = WebRtcFactory.CreateClient(WebRtcConfig.Default);

            var reliableChannel = webRtcClient.CreateDataChannel(INetworkClient.ReliableLabel, true);
            var unreliableChannel = webRtcClient.CreateDataChannel(INetworkClient.UnreliableLabel, false);

            async UniTask<HalfRemoteMatchClient> ConnectWebRtc()
            {
                var offer = await webRtcClient.CreateOffer(false);
                if (string.IsNullOrEmpty(offer))
                    throw new ArgumentException("Offer is empty");

                Debug.Log(offer);
                var answer = await httpClient.PostOfferAsync(new OfferWithCandidates
                {
                    offer = offer,
                    candidates = Array.Empty<string>(),
                });
                Debug.Log(answer);

                await webRtcClient.OnAnswer(answer.answer);

                return new HalfRemoteMatchClient(UserId, reliableChannel, unreliableChannel);
            }

            void CloseWebSocket() => webRtcClient.Close();

            try
            {
                await ConnectionTest(ConnectWebRtc, CloseWebSocket, new IPEndPoint(IPAddress.Loopback, webPort));
            }
            finally
            {
                webRtcClient.Dispose();
            }
        });

        private async UniTask ConnectionTest(Func<UniTask<HalfRemoteMatchClient>> clientConnect, Action clientClose, IPEndPoint webListenEndpoint, CancellationToken ct = default)
        {
            // Arrange
            var playerConnected = false;
            var reliableServerDataReceived = 0;
            var unreliableServerDataReceived = 0;
            var reliableClientDataReceived = 0;
            var unreliableClientDataReceived = 0;
            var matchEnded = false;

            // SERVER
            var gameEngine = new GameEngineStub();
            gameEngine.PlayerConnected += userId =>
            {
                playerConnected = true;
                Debug.Log($"Server player connected {userId}");
            };
            gameEngine.InGameDataFromPlayerReliableReceived += (data, userId) =>
            {
                reliableServerDataReceived++;
                Debug.Log($"Reliable server data from player {userId}, {data.Length}");
            };
            gameEngine.InGameDataFromPlayerUnreliableReceived += (data, userId) =>
            {
                unreliableServerDataReceived++;
                Debug.Log($"Unreliable server data from player {userId}, {data.Length}");
            };

            var connector = new HalfRemoteGameEngineProtoConnector(gameEngine, webListenEndpoint, () => { });
            var signalingServerCts = new CancellationTokenSource();
            var signalingServer = new SimpleHttpSignalingServer(connector, webListenEndpoint);
            signalingServer.RunAsync(signalingServerCts.Token).Forget();

            connector.ReliableClientConnected += (clientId) => Debug.Log($"Reliable client connected {clientId}");
            connector.ReliableClientReceivingError += (clientId, error) => Debug.Log($"Reliable client error {clientId} - {error}");
            connector.ReliableClientReceivingEnded += (clientId) => Debug.Log($"Reliable client ended {clientId}");
            connector.UnreliableClientConnected += (clientId) => Debug.Log($"Unreliable client connected {clientId}");
            connector.UnreliableClientReceivingError += (clientId, error) => Debug.Log($"Unreliable client error {clientId} - {error}");
            connector.UnreliableClientReceivingEnded += (clientId) => Debug.Log($"Unreliable client ended {clientId}");
            connector.ListeningError += ((string source, string error) x) => Debug.Log($"{x.source} Listening error - {x.error}");
            connector.ListeningEnded += (source) => Debug.Log($"{source} Listening ended");
            connector.Listen();

            await UniTask.Delay(1000, DelayType.Realtime, cancellationToken: ct);

            // CLIENT
            var client = await clientConnect.Invoke();

            await UniTask.Delay(1000, DelayType.Realtime, cancellationToken: ct);
            client.InGameDataForPlayerOnReliableChannelGenerated += (data, userId) =>
            {
                reliableClientDataReceived++;
                Debug.Log($"Reliable client data for player {userId}, {data.Length}");
            };
            client.InGameDataForPlayerOnUnreliableChannelGenerated += (data, userId) =>
            {
                unreliableClientDataReceived++;
                Debug.Log($"Unreliable client data for player {userId}, {data.Length}");
            };
            client.MatchEnded += _ => matchEnded = true;

            // Act
            client.PlayerConnected();

            const int unreliableDataNumberToSend = 10;
            const int reliableDataNumberToSend = 5;

            async UniTask SendUnreliableTask()
            {
                for (var i = 0; i < unreliableDataNumberToSend; i++)
                {
                    gameEngine.GenerateInGameDataForPlayerOnUnreliableChannel(new byte[10], UserId);
                    client.SendInputUnreliable(new byte[10]);

                    await UniTask.Delay(10, DelayType.Realtime, cancellationToken: ct);
                }
            }

            async UniTask SendReliableTask()
            {
                for (var i = 0; i < reliableDataNumberToSend; i++)
                {
                    gameEngine.GenerateInGameDataForPlayerOnReliableChannel(new byte[10], UserId);
                    client.SendInputReliable(new byte[10]);

                    await UniTask.Delay(10, DelayType.Realtime, cancellationToken: ct);
                }
            }

            await UniTask.WhenAll(SendUnreliableTask(), SendReliableTask());
            gameEngine.EndGame(null);

            // Closing the client before MatchEnded arrives would drop it.
            var matchEndedDeadline = Time.realtimeSinceStartup + 2f;
            while (!matchEnded && Time.realtimeSinceStartup < matchEndedDeadline)
                await UniTask.Delay(10, DelayType.Realtime, cancellationToken: ct);

            clientClose.Invoke();
            await UniTask.Delay(100, DelayType.Realtime, cancellationToken: ct);
            connector.Dispose();
            signalingServerCts.Cancel();

            await UniTask.Delay(500, DelayType.Realtime, cancellationToken: ct);

            // Assert
            Assert.IsTrue(playerConnected);
            Assert.IsTrue(matchEnded);
            Assert.AreEqual(reliableDataNumberToSend, reliableServerDataReceived);
            Assert.AreEqual(reliableDataNumberToSend, reliableClientDataReceived);
            // Previously, these lines checked if both unreliableClientDataReceived
            //  and unreliableServerDataReceived are equal to unreliableDataNumberToSend.
            // Of course, because the channel is UNRELIABLE it means that such thing should not be asserted.
            // In contrary, here I'm asserting that at least one in ten messages have arrived.
            // This seems to be a chance high enough.
            Assert.That(unreliableClientDataReceived, Is.GreaterThan(0));
            Assert.That(unreliableServerDataReceived, Is.GreaterThan(0));
        }

        [UnityTest]
        public IEnumerator WebMatchConnectClient_JoinsAndLeaves() =>
            UniTask.ToCoroutine(() => RunJoinAndLeave(new IPEndPoint(IPAddress.Loopback, 7900), new Uri("http://127.0.0.1:7900")));

        [UnityTest]
        public IEnumerator WebMatchConnectClient_ReachesServerListeningOnEveryInterface() => UniTask.ToCoroutine(async () =>
        {
            var listenEndPoint = new IPEndPoint(IPAddress.Any, 7901);
            var gameConfig = ScriptableObject.CreateInstance<ElympicsGameConfig>();
            Uri connectUrl;
            try
            {
                connectUrl = HalfRemoteClientSettings.Resolve(new HalfRemoteClientLaunchData(listenEndPoint.ToString()), gameConfig).ServerUrl;
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(gameConfig);
            }

            await RunJoinAndLeave(listenEndPoint, connectUrl);
        });

        private static async UniTask RunJoinAndLeave(IPEndPoint webEndPoint, Uri clientUrl)
        {
            var gameEngine = new GameEngineStub();
            var connectedUserIds = new System.Collections.Concurrent.ConcurrentQueue<string>();
            var disconnectedUserIds = new System.Collections.Concurrent.ConcurrentQueue<string>();
            gameEngine.PlayerConnected += connectedUserIds.Enqueue;
            gameEngine.PlayerDisconnected += disconnectedUserIds.Enqueue;
            var connector = new HalfRemoteGameEngineProtoConnector(gameEngine, webEndPoint, () => { });
            using var signalingServerCts = new CancellationTokenSource();
            var signalingServer = new SimpleHttpSignalingServer(connector, webEndPoint);
            signalingServer.RunAsync(signalingServerCts.Token).Forget();
            connector.Listen();

            var gameConfig = ScriptableObject.CreateInstance<ElympicsGameConfig>();
            var userId = Guid.NewGuid();
            using var clientCts = new CancellationTokenSource();
            var adapter = new HalfRemoteMatchClientAdapter(gameConfig);
            var client = new HalfRemoteMatchConnectClient(adapter, gameConfig, clientUrl, userId, default);
            try
            {
                // Joining sends PlayerConnectedMsg right away, so the data channels must already be open.
                await client.ConnectAndJoinAsPlayerAsync(clientCts.Token);
                await WaitUntilOrTimeout(() => !connectedUserIds.IsEmpty);
                try
                {
                    await client.ConnectAndJoinAsPlayerAsync(clientCts.Token);
                    Assert.Fail("A second connect must throw while connected.");
                }
                catch (InvalidOperationException)
                {
                }
                client.Disconnect();
                await WaitUntilOrTimeout(() => !disconnectedUserIds.IsEmpty);
            }
            finally
            {
                clientCts.Cancel();
                adapter.Dispose();
                connector.Dispose();
                signalingServerCts.Cancel();
                signalingServer.Dispose();
                UnityEngine.Object.DestroyImmediate(gameConfig);
            }

            CollectionAssert.AreEqual(new[] { userId.ToString() }, connectedUserIds);
            CollectionAssert.AreEqual(new[] { userId.ToString() }, disconnectedUserIds);
        }

        [UnityTest]
        public IEnumerator WebRtcClientClosedWithoutLeaving_IsReportedAsDisconnected() => UniTask.ToCoroutine(async () =>
        {
            using var player = await ConnectWebRtcPlayer(7896);
            var disconnectedUserIds = new System.Collections.Concurrent.ConcurrentQueue<string>();
            player.GameEngine.PlayerDisconnected += disconnectedUserIds.Enqueue;

            player.Close();
            await WaitUntilOrTimeout(() => !disconnectedUserIds.IsEmpty, 300);

            CollectionAssert.AreEqual(new[] { UserId }, disconnectedUserIds);
        });

        [UnityTest]
        public IEnumerator WebRtcClientLeavingBeforeClosing_IsReportedOnce() => UniTask.ToCoroutine(async () =>
        {
            using var player = await ConnectWebRtcPlayer(7897);
            var disconnected = 0;
            player.GameEngine.PlayerDisconnected += _ => disconnected++;

            player.Client.PlayerDisconnected();
            await WaitUntilOrTimeout(() => disconnected > 0);
            player.Close();
            await player.WaitUntilServerNoticesCloseAsync();

            Assert.AreEqual(1, disconnected);
        });

        [UnityTest]
        public IEnumerator WebRtcClientClosedAfterPlayerRejoined_IsNotReportedAsDisconnected() => UniTask.ToCoroutine(async () =>
        {
            using var player = await ConnectWebRtcPlayer(7899);
            var connections = 0;
            player.GameEngine.PlayerConnected += _ => connections++;
            var disconnected = 0;
            player.GameEngine.PlayerDisconnected += _ => disconnected++;

            var newClient = await player.ConnectAnotherClientAsync();
            newClient.PlayerConnected();
            await WaitUntilOrTimeout(() => connections > 0);
            player.Close();
            await player.WaitUntilServerNoticesCloseAsync();

            Assert.AreEqual(1, connections);
            Assert.AreEqual(0, disconnected);
        });

        [UnityTest]
        public IEnumerator WebRtcClientClosedAfterGameEnded_IsNotReportedAsDisconnected() => UniTask.ToCoroutine(async () =>
        {
            using var player = await ConnectWebRtcPlayer(7898);
            var disconnected = 0;
            player.GameEngine.PlayerDisconnected += _ => disconnected++;

            player.GameEngine.EndGame(null);
            player.Close();
            // The server stops listening when the game ends, so it never reports the close.
            await UniTask.Delay(500, DelayType.Realtime);

            Assert.AreEqual(0, disconnected);
        });

        [UnityTest]
        public IEnumerator MalformedOffer_DoesNotStopTheSignalingServer() => UniTask.ToCoroutine(async () =>
        {
            using var player = new WebRtcPlayer(7902);
            var connected = false;
            player.GameEngine.PlayerConnected += _ => connected = true;
            await player.StartAsync();

            LogAssert.Expect(LogType.Exception, new Regex(nameof(ArgumentException)));
            using (var request = new UnityWebRequest($"http://{IPAddress.Loopback}:7902/v2/doSignaling/{Guid.Empty}", UnityWebRequest.kHttpVerbPOST)
            {
                uploadHandler = new UploadHandlerRaw(Encoding.ASCII.GetBytes("not an offer")),
                downloadHandler = new DownloadHandlerBuffer(),
                timeout = 5,
            })
            {
                var operation = request.SendWebRequest();
                await UniTask.WaitUntil(() => operation.isDone);
                Assert.AreEqual(UnityWebRequest.Result.ProtocolError, request.result);
                Assert.AreEqual(500, request.responseCode);
            }

            player.Client = await player.ConnectAnotherClientAsync();
            player.Client.PlayerConnected();
            await WaitUntilOrTimeout(() => connected);
            Assert.IsTrue(connected);
        });

        private static async UniTask<WebRtcPlayer> ConnectWebRtcPlayer(int webPort)
        {
            var player = new WebRtcPlayer(webPort);
            try
            {
                var connected = false;
                player.GameEngine.PlayerConnected += _ => connected = true;
                await player.StartAsync();

                player.Client = await player.ConnectAnotherClientAsync();
                player.Client.PlayerConnected();
                await WaitUntilOrTimeout(() => connected);
                Assert.IsTrue(connected);
                return player;
            }
            catch
            {
                player.Dispose();
                throw;
            }
        }

        private sealed class WebRtcPlayer : IDisposable
        {
            public GameEngineStub GameEngine { get; } = new();
            public HalfRemoteMatchClient Client { get; set; } = null!;

            private readonly IPEndPoint _endPoint;
            private readonly HalfRemoteGameEngineProtoConnector _connector;
            private readonly CancellationTokenSource _signalingServerCts = new();
            private readonly SimpleHttpSignalingServer _signalingServer;
            private readonly List<IWebRtcClient> _clients = new();
            private int _endedClients;

            public WebRtcPlayer(int webPort)
            {
                _endPoint = new IPEndPoint(IPAddress.Loopback, webPort);
                _connector = new HalfRemoteGameEngineProtoConnector(GameEngine, _endPoint, () => { });
                _signalingServer = new SimpleHttpSignalingServer(_connector, _endPoint);
                _connector.ReliableClientReceivingEnded += _ => Interlocked.Increment(ref _endedClients);
            }

            public async UniTask StartAsync()
            {
                _signalingServer.RunAsync(_signalingServerCts.Token).Forget();
                _connector.Listen();
                await UniTask.Delay(500, DelayType.Realtime);
            }

            public async UniTask<HalfRemoteMatchClient> ConnectAnotherClientAsync()
            {
                var httpClient = new SimpleHttpSignalingClient(new Uri($"http://{IPAddress.Loopback}:{_endPoint.Port}/v2/doSignaling/{Guid.Empty}"));
                var webRtcClient = WebRtcFactory.CreateClient(WebRtcConfig.Default);
                _clients.Add(webRtcClient);
                var reliableChannel = webRtcClient.CreateDataChannel(INetworkClient.ReliableLabel, true);
                var unreliableChannel = webRtcClient.CreateDataChannel(INetworkClient.UnreliableLabel, false);

                var offer = await webRtcClient.CreateOffer(false);
                var answer = await httpClient.PostOfferAsync(new OfferWithCandidates
                {
                    offer = offer,
                    candidates = Array.Empty<string>(),
                });
                await webRtcClient.OnAnswer(answer.answer);

                // PlayerConnected is lost until the data channels are open.
                await WaitUntilOrTimeout(() => reliableChannel.IsConnected && unreliableChannel.IsConnected);
                Assert.IsTrue(reliableChannel.IsConnected && unreliableChannel.IsConnected, "The data channels didn't open.");
                var client = new HalfRemoteMatchClient(UserId, reliableChannel, unreliableChannel);
                await WaitUntilServerReceivesAsync(client);
                return client;
            }

            // The client's channels can open before the server binds its message handler, which drops what arrives in between.
            private static async UniTask WaitUntilServerReceivesAsync(HalfRemoteMatchClient client)
            {
                var answered = false;
                void OnNtpReceived(NtpData _) => answered = true;
                client.NtpReceived += OnNtpReceived;
                try
                {
                    for (var i = 0; i < 50 && !answered; i++)
                    {
                        client.SendNtp();
                        await UniTask.Delay(100, DelayType.Realtime);
                    }
                }
                finally
                {
                    client.NtpReceived -= OnNtpReceived;
                }
                Assert.IsTrue(answered, "The server didn't answer an NTP request.");
            }

            public async UniTask WaitUntilServerNoticesCloseAsync()
            {
                await WaitUntilOrTimeout(() => Volatile.Read(ref _endedClients) > 0, 300);
                Assert.Greater(Volatile.Read(ref _endedClients), 0, "The server didn't notice the closed client.");
                // The disconnect decision follows the event on the same thread.
                await UniTask.Delay(100, DelayType.Realtime);
            }

            public void Close()
            {
                if (_clients.Count > 0)
                    _clients[0].Close();
            }

            public void Dispose()
            {
                // Dispose, not just Close: it stops the client's GetStats() poll before the fixture's teardown frees the context.
                foreach (var client in _clients)
                    client.Dispose();
                _connector.Dispose();
                _signalingServerCts.Cancel();
                _signalingServer.Dispose();
                _signalingServerCts.Dispose();
            }
        }

        private static async UniTask WaitUntilOrTimeout(Func<bool> condition, int attempts = 50)
        {
            for (var i = 0; i < attempts && !condition(); i++)
                await UniTask.Delay(100, DelayType.Realtime);
        }
    }
}
