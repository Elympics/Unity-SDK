using System;
using System.Reflection;
using System.Threading;
using Elympics.Communication.Models.Public;
using Elympics.Cysharp.Threading.Tasks;
using Elympics.Replication;
using MatchTcpClients.Synchronizer;
using MessagePack;
using NUnit.Framework;
using UnityEngine;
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
        private ElympicsClient _client;
        private FakeMatchClient _matchClient;

        [SetUp]
        public void SetUp()
        {
            ElympicsWorld.Current = new ElympicsWorld(MaxPlayers);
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
        public void TearDown() => Object.DestroyImmediate(_clientObject);

        [Test]
        public void ReadyIsNotSentUntilMarkReadyIsCalled()
        {
            _client.SendReadyIfPending(Tick);

            Assert.That(_matchClient.SendReadyCalls, Is.EqualTo(0));
        }

        [Test]
        public void ReadyIsSentOnceAfterMarkReadyWithTheGivenTick()
        {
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

        [Test]
        public void StartIsPredictedWhenThisPlayerIsTheLastOneNotReady()
        {
            SetServerWorldState(startDelay: 3);
            _client.MarkReady();

            _client.SendReadyIfPending(Tick);

            Assert.That(_client.GameStartTick, Is.EqualTo(Tick + 3));
        }

        [Test]
        public void ClientWithoutReconciliationDoesNotPredictAndSendsNoTick()
        {
            typeof(ElympicsGameConfig).GetField("reconciliationFrequency", BindingFlags.Instance | BindingFlags.NonPublic)!
                .SetValue(_client.Config, ElympicsGameConfig.ReconciliationFrequencyEnum.Never);
            SetServerWorldState(startDelay: 3);
            _client.MarkReady();

            _client.SendReadyIfPending(Tick);

            Assert.That(_matchClient.SendReadyCalls, Is.EqualTo(1));
            Assert.That(_matchClient.LastReadyTick, Is.Null);
            Assert.That(_client.GameStartTick, Is.Null);
        }

        [Test]
        public void StartIsNotPredictedWithoutTheDelayInTheSnapshot()
        {
            _client.MarkReady();

            _client.SendReadyIfPending(Tick);

            Assert.That(_client.GameStartTick, Is.Null);
        }

        [Test]
        public void ServerStartTickOverridesThePrediction()
        {
            SetServerWorldState(startDelay: 3);
            _client.MarkReady();
            _client.SendReadyIfPending(Tick);

            SetServerWorldState(startDelay: null, startTick: Tick + 5);

            Assert.That(_client.GameStartTick, Is.EqualTo(Tick + 5));
        }

        [Test]
        public void ReconnectClearsThePredictionAndTheResendPredictsFromItsSnapshot()
        {
            SetServerWorldState(startDelay: 3);
            _client.MarkReady();
            _client.SendReadyIfPending(Tick);

            ResetClientForReconnect();
            Assert.That(_client.GameStartTick, Is.Null);

            SetServerWorldState(startDelay: 3);
            _client.SendReadyIfPending(Tick + 20);

            Assert.That(_matchClient.SendReadyCalls, Is.EqualTo(2));
            Assert.That(_client.GameStartTick, Is.EqualTo(Tick + 23));
        }

        [Test]
        public void ResendAfterReconnectDoesNotPredictWithoutTheDelayInItsSnapshot()
        {
            SetServerWorldState(startDelay: 3);
            _client.MarkReady();
            _client.SendReadyIfPending(Tick);

            ResetClientForReconnect();
            _client.SendReadyIfPending(Tick + 20);

            Assert.That(_matchClient.SendReadyCalls, Is.EqualTo(2));
            Assert.That(_client.GameStartTick, Is.Null);
        }

        [Test]
        public void GameStartUtcIsServerOnly() => _ = Assert.Throws<SupportedOnlyByServerException>(() => _ = _client.GameStartUtc);

        private void ResetClientForReconnect() =>
            _ = typeof(ElympicsClient).GetMethod("ResetForReconnect", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(_client, null);

        private void SetServerWorldState(long? startDelay, long? startTick = null)
        {
            var state = (ElympicsSnapshot)typeof(ElympicsClient).GetField("_serverWorldState", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(_client);
            state.LastReadyStartDelayTicks = startDelay;
            state.GameStartTick = startTick;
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
#pragma warning restore CS0067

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
