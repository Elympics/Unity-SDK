using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Threading;
using Elympics.Communication.Models.Public;
using Elympics.Cysharp.Threading.Tasks;
using Elympics.Replication;
using MatchTcpClients.Synchronizer;
using MessagePack;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace Elympics.Tests
{
    [TestFixture]
    [Category("Core")]
    public class ElympicsClientReadyTests
    {
        private const int MaxPlayers = 2;
        private const long Tick = 40;

        private GameObject _clientObject;
        private GameObject _handlerObject;
        private RecordingGameStartHandler _handler;
        private ElympicsClient _client;
        private FakeMatchClient _matchClient;

        [SetUp]
        public void SetUp()
        {
            ElympicsWorld.Current = new ElympicsWorld(MaxPlayers);
            _handlerObject = new GameObject("Handlers", typeof(ElympicsBehaviour));
            _handlerObject.GetComponent<ElympicsBehaviour>().NetworkId = 0;
            _handler = _handlerObject.AddComponent<RecordingGameStartHandler>();
            _clientObject = new GameObject("Elympics Client", typeof(ElympicsClient), typeof(ElympicsBehavioursManager), typeof(ElympicsFactory));
            _client = _clientObject.GetComponent<ElympicsClient>();
            var behavioursManager = _clientObject.GetComponent<ElympicsBehavioursManager>();
            behavioursManager.factory = _clientObject.GetComponent<ElympicsFactory>();
            var config = ScriptableObject.CreateInstance<ElympicsGameConfig>();
            config.maxPlayers = MaxPlayers;
            _matchClient = new FakeMatchClient();
            var playerData = new InitialMatchPlayerDataGuid { Player = ElympicsPlayer.FromIndex(0) };
            _client.InitializeInternal(config, new PendingMatchConnectClient(), _matchClient, playerData, behavioursManager, MaxPlayers);
        }

        [TearDown]
        public void TearDown()
        {
            Object.DestroyImmediate(_clientObject);
            Object.DestroyImmediate(_handlerObject);
        }

        [Test]
        public void ReadyIsNotSentUntilMarkReadyIsCalled()
        {
            _client.SendReadyIfPending(Tick);

            Assert.That(_matchClient.SendReadyCalls, Is.EqualTo(0));
        }

        [UnityTest]
        public IEnumerator ReadyIsSentOnceAfterMarkReadyWithTheGivenTick()
        {
            yield return ReceiveStartDelay(3);
            _client.MarkReady();

            _client.SendReadyIfPending(Tick);
            _client.SendReadyIfPending(Tick + 1);

            Assert.That(_matchClient.SendReadyCalls, Is.EqualTo(1));
            Assert.That(_matchClient.LastReadyTick, Is.EqualTo(Tick));
        }

        [Test]
        public void ReadyMessageKeepsItsTickAndHasNoneFromAnOlderVersion()
        {
            var roundTripped = MessagePackSerializer.Deserialize<IToServer>(MessagePackSerializer.Serialize<IToServer>(new ElympicsReadyMessage { Tick = Tick }));
            // Union key 2 with an empty ElympicsReadyMessage, as SDK versions before the tick send it.
            var fromOlderVersion = MessagePackSerializer.Deserialize<IToServer>(new byte[] { 0x92, 0x02, 0x90 });

            Assert.That(((ElympicsReadyMessage)roundTripped).Tick, Is.EqualTo(Tick));
            Assert.That(((ElympicsReadyMessage)fromOlderVersion).Tick, Is.Null);
        }

        [Test]
        public void ReadyIsSentAgainOnTheNextTickWhenSendingThrows()
        {
            _client.MarkReady();
            _matchClient.ThrowOnNextSendReady = true;

            _ = Assert.Throws<InvalidOperationException>(() => _client.SendReadyIfPending(Tick));
            _client.SendReadyIfPending(Tick);
            _client.SendReadyIfPending(Tick);

            Assert.That(_matchClient.SendReadyCalls, Is.EqualTo(2));
        }

        [UnityTest]
        public IEnumerator StartIsPredictedWhenTheServerSentTheStartDelay()
        {
            yield return ReceiveStartDelay(3);
            _client.MarkReady();

            _client.SendReadyIfPending(Tick);

            Assert.That(_matchClient.LastReadyTick, Is.EqualTo(Tick));
            Assert.That(_client.GameStartTick, Is.EqualTo(Tick + 3));
        }

        [UnityTest]
        public IEnumerator ClientWithoutReconciliationDoesNotPredictAndSendsNoTick()
        {
            typeof(ElympicsGameConfig).GetField("reconciliationFrequency", BindingFlags.Instance | BindingFlags.NonPublic)!
                .SetValue(_client.Config, ElympicsGameConfig.ReconciliationFrequencyEnum.Never);
            yield return ReceiveStartDelay(3);
            _client.MarkReady();

            _client.SendReadyIfPending(Tick);

            Assert.That(_matchClient.SendReadyCalls, Is.EqualTo(1));
            Assert.That(_matchClient.LastReadyTick, Is.Null);
            Assert.That(_client.GameStartTick, Is.Null);
        }

        [Test]
        public void ReadyBeforeTheStartDelayArrivesSendsNoTickAndDoesNotPredict()
        {
            _client.MarkReady();

            _client.SendReadyIfPending(Tick);

            Assert.That(_matchClient.SendReadyCalls, Is.EqualTo(1));
            Assert.That(_matchClient.LastReadyTick, Is.Null);
            Assert.That(_client.GameStartTick, Is.Null);
        }

        [UnityTest]
        public IEnumerator ServerStartTickOverridesThePrediction()
        {
            yield return ReceiveStartDelay(3);
            _client.MarkReady();
            _client.SendReadyIfPending(Tick);

            yield return ReceiveGameStart(Tick + 5);

            Assert.That(_client.GameStartTick, Is.EqualTo(Tick + 5));
        }

        [UnityTest]
        public IEnumerator StartDifferentFromThePredictionCallsOnGameStartMovedOnce()
        {
            yield return ReceiveStartDelay(3);
            _client.MarkReady();
            _client.SendReadyIfPending(Tick);

            yield return ReceiveGameStart(Tick + 5);
            yield return ReceiveGameStart(Tick + 5);

            Assert.That(_handler.Moves, Is.EqualTo(new[] { (Tick + 3, Tick + 5) }));
            Assert.That(_client.GameStartTick, Is.EqualTo(Tick + 5));
        }

        [UnityTest]
        public IEnumerator CallbackRunsInATickOfAStartedClientWhosePredictionIsBlocked()
        {
            typeof(ElympicsClient).GetField("_started", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(_client, true);
            yield return ReceiveStartDelay(3);
            _client.MarkReady();
            _client.SendReadyIfPending(Tick);
            _matchClient.RaiseGameStart(new ElympicsGameStartMessage { StartTick = Tick + 5 });

            var deadline = Time.realtimeSinceStartup + 2f;
            while (_handler.Moves.Count == 0 && Time.realtimeSinceStartup < deadline)
                yield return null;

            Assert.That(_handler.Moves, Is.EqualTo(new[] { (Tick + 3, Tick + 5) }));
        }

        [UnityTest]
        public IEnumerator StartEqualToThePredictionDoesNotCallOnGameStartMoved()
        {
            yield return ReceiveStartDelay(3);
            _client.MarkReady();
            _client.SendReadyIfPending(Tick);

            yield return ReceiveGameStart(Tick + 3);

            Assert.That(_handler.Moves, Is.Empty);
            Assert.That(_client.GameStartTick, Is.EqualTo(Tick + 3));
        }

        [UnityTest]
        public IEnumerator StartWithoutAPredictionDoesNotCallOnGameStartMoved()
        {
            yield return ReceiveGameStart(Tick + 5);

            Assert.That(_handler.Moves, Is.Empty);
        }

        [UnityTest]
        public IEnumerator StartResentAfterReconnectDoesNotCallOnGameStartMovedAgain()
        {
            yield return ReceiveStartDelay(3);
            _client.MarkReady();
            _client.SendReadyIfPending(Tick);
            yield return ReceiveGameStart(Tick + 5);

            ResetClientForReconnect();
            _client.SendReadyIfPending(Tick + 20);
            yield return ReceiveGameStart(Tick + 5);

            Assert.That(_handler.Moves, Has.Count.EqualTo(1));
            Assert.That(_client.GameStartTick, Is.EqualTo(Tick + 5));
        }

        [UnityTest]
        public IEnumerator ReadyResentAfterAReconnectHasNoTickAndDoesNotPredict()
        {
            yield return ReceiveStartDelay(3);
            _client.MarkReady();
            _client.SendReadyIfPending(Tick);

            ResetClientForReconnect();
            Assert.That(_client.GameStartTick, Is.Null);

            _client.SendReadyIfPending(Tick + 20);

            Assert.That(_matchClient.SendReadyCalls, Is.EqualTo(2));
            Assert.That(_matchClient.LastReadyTick, Is.Null);
            Assert.That(_client.GameStartTick, Is.Null);
        }

        [UnityTest]
        public IEnumerator ReconnectBeforeTheReadyIsSentKeepsTheStartDelay()
        {
            yield return ReceiveStartDelay(3);
            _client.MarkReady();

            ResetClientForReconnect();
            _client.SendReadyIfPending(Tick + 20);

            Assert.That(_matchClient.SendReadyCalls, Is.EqualTo(1));
            Assert.That(_matchClient.LastReadyTick, Is.EqualTo(Tick + 20));
            Assert.That(_client.GameStartTick, Is.EqualTo(Tick + 23));
        }

        [UnityTest]
        public IEnumerator ReconnectAfterThePredictedStartKeepsThePredictionAndReportsTheMove()
        {
            yield return ReceiveStartDelay(3);
            _client.MarkReady();
            _client.SendReadyIfPending(Tick);
            SetClientTick(Tick + 3);
            _client.NotifyGameStartedIfReached();

            ResetClientForReconnect();
            SetClientTick(Tick + 4);

            Assert.That(_client.IsGameStarted, Is.True);

            yield return ReceiveGameStart(Tick + 5);

            Assert.That(_handler.Moves, Is.EqualTo(new[] { (Tick + 3, Tick + 5) }));
            Assert.That(_client.GameStartTick, Is.EqualTo(Tick + 5));
        }

        [UnityTest]
        public IEnumerator ReconnectKeepsTheStartTickFromTheServer()
        {
            yield return ReceiveGameStart(Tick + 5);

            ResetClientForReconnect();

            Assert.That(_client.GameStartTick, Is.EqualTo(Tick + 5));
        }

        [Test]
        public void ClientHelloIsSentOnceWithTheRegistryHash()
        {
            _client.SendClientHelloIfPending();
            _client.SendClientHelloIfPending();

            Assert.That(_matchClient.SentClientHellos, Is.EqualTo(new[] { _client.PrefabRegistry.Hash.ToString() }));
        }

        [Test]
        public void MatchingServerHelloLogsNothing()
        {
            _matchClient.ReceiveServerHello(_client.PrefabRegistry.Hash.ToString());

            LogAssert.NoUnexpectedReceived();
        }

        [Test]
        public void MismatchedServerHelloLogsAnError()
        {
            _matchClient.ReceiveServerHello(new Hash128(5, 6, 7, 8).ToString());

            LogAssert.Expect(LogType.Error, new Regex("server's prefab registry .* differs from this client's.*Fix:"));
        }

        [UnityTest]
        public IEnumerator CallbackRaisedBeforeTheFirstSnapshotRunsWithoutATick()
        {
            yield return null;

            Assert.That(_handler.StandaloneClientInits, Is.EqualTo(1));
        }

        [Test]
        public void GameStartUtcIsServerOnly() => _ = Assert.Throws<SupportedOnlyByServerException>(() => _ = _client.GameStartUtc);

        [Test]
        public void StartMessagesKeepTheirValuesThroughIFromServer()
        {
            var gameStart = MessagePackSerializer.Deserialize<IFromServer>(MessagePackSerializer.Serialize<IFromServer>(new ElympicsGameStartMessage { StartTick = 77 }));
            var startDelay = MessagePackSerializer.Deserialize<IFromServer>(MessagePackSerializer.Serialize<IFromServer>(new ElympicsStartDelayMessage { DelayTicks = 9 }));

            Assert.That(((ElympicsGameStartMessage)gameStart).StartTick, Is.EqualTo(77));
            Assert.That(((ElympicsStartDelayMessage)startDelay).DelayTicks, Is.EqualTo(9));
        }

        private void SetClientTick(long tick) =>
            typeof(ElympicsClient).GetField("_tick", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(_client, tick);

        private void ResetClientForReconnect() =>
            _ = typeof(ElympicsClient).GetMethod("ResetForReconnect", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(_client, null);

        /// <summary>Messages are handed to the main thread through UniTask's loop, so they land a frame later.</summary>
        private IEnumerator ReceiveStartDelay(long delayTicks)
        {
            _matchClient.RaiseStartDelay(new ElympicsStartDelayMessage { DelayTicks = delayTicks });
            yield return null;
        }

        /// <remarks>Game callbacks such as <see cref="IGameStartHandler.OnGameStartMoved"/> run at the tick's dispatch point, called here directly.</remarks>
        private IEnumerator ReceiveGameStart(long startTick)
        {
            _matchClient.RaiseGameStart(new ElympicsGameStartMessage { StartTick = startTick });
            yield return null;
            _client.DispatchTickCallbacks();
        }

        private class RecordingGameStartHandler : MonoBehaviour, IGameStartHandler, IClientHandlerGuid
        {
            public List<(long Predicted, long Actual)> Moves { get; } = new();
            public int StandaloneClientInits { get; private set; }
            void IClientHandlerGuid.OnStandaloneClientInit(InitialMatchPlayerDataGuid data) => StandaloneClientInits++;
            public void OnGameStarted(long startTick) { }
            public void OnGameStartMoved(long predictedStartTick, long actualStartTick) => Moves.Add((predictedStartTick, actualStartTick));
        }

        private class FakeMatchClient : IMatchClient
        {
            public int SendReadyCalls { get; private set; }
            public long? LastReadyTick { get; private set; }
            public bool ThrowOnNextSendReady { get; set; }

#pragma warning disable CS0067 // The client only subscribes to these.
            public event Action<TimeSynchronizationData> Synchronized;
            public event Action<ElympicsSnapshot> SnapshotReceived;
            public event Action<ElympicsRpcMessageList> RpcMessageListReceived;
            public event Action<ElympicsGameStartMessage> GameStartReceived;
            public event Action<ElympicsStartDelayMessage> StartDelayReceived;
#pragma warning restore CS0067
            public event Action<ElympicsServerHelloMessage> ServerHelloReceived;

            public List<string> SentClientHellos { get; } = new();

            public void SendClientHello(string prefabRegistryHash) => SentClientHellos.Add(prefabRegistryHash);

            public void ReceiveServerHello(string prefabRegistryHash) =>
                ServerHelloReceived?.Invoke(new ElympicsServerHelloMessage { PrefabRegistryHash = prefabRegistryHash });

            public void RaiseGameStart(ElympicsGameStartMessage message) => GameStartReceived?.Invoke(message);
            public void RaiseStartDelay(ElympicsStartDelayMessage message) => StartDelayReceived?.Invoke(message);

            public void SendReady(long? tick)
            {
                SendReadyCalls++;
                LastReadyTick = tick;
                if (!ThrowOnNextSendReady)
                    return;
                ThrowOnNextSendReady = false;
                throw new InvalidOperationException("Simulated send failure.");
            }

            public void AddInputToSendBuffer(ElympicsInput input) { }
            public void SendRpcMessageList(ElympicsRpcMessageList rpcMessageList, bool reliable) { }
            public void SendBufferInput(long tick) { }
            public void SetLastReceivedSnapshot(long tick) { }
            public void Dispose() { }
        }

        /// <summary>Never finishes connecting, so the client started by <see cref="ElympicsClient.InitializeInternal"/> stays idle.</summary>
        private class PendingMatchConnectClient : IMatchConnectClient
        {
#pragma warning disable CS0067 // The client only subscribes to these.
            public event Action<TimeSynchronizationData> ConnectedWithSynchronizationData;
            public event Action ConnectingFailed;
            public event Action<Guid> AuthenticatedUserMatchWithUserId;
            public event Action<string> AuthenticatedUserMatchFailedWithError;
            public event Action AuthenticatedAsSpectator;
            public event Action<string> AuthenticatedAsSpectatorWithError;
            public event Action<string> MatchJoinedWithError;
            public event Action<MatchInitialData> MatchJoinedWithMatchInitData;
            public event Action<Guid> MatchEndedWithMatchId;
            public event Action DisconnectedByServer;
            public event Action DisconnectedByClient;
#pragma warning restore CS0067

            public UniTask ConnectAndJoinAsPlayerAsync(CancellationToken ct) => UniTask.Never(ct);
            public UniTask ConnectAndJoinAsSpectatorAsync(CancellationToken ct) => UniTask.Never(ct);
            public void Disconnect() { }
            public void Dispose() { }
        }
    }
}
