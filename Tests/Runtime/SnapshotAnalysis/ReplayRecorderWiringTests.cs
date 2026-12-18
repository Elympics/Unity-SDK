using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Elympics.Cysharp.Threading.Tasks;
using Elympics.ElympicsSystems;
using Elympics.Replication;
using Elympics.SnapshotAnalysis;
using Elympics.SnapshotAnalysis.Serialization;
using Elympics.Tests.SnapshotAnalysis.Formats;
using GameEngineCore;
using MessagePack;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace Elympics.Tests.SnapshotAnalysis
{
    public class ReplayRecorderWiringTests
    {
        private const int MaxPlayers = 2;
        private const string PlayerUserId = "00000000-046c-0000-0001-000012345678";

        private ElympicsGameConfig _config;
        private GameObject _serverObject;

        [SetUp]
        public void SetUp()
        {
            _config = ScriptableObject.CreateInstance<ElympicsGameConfig>();
            _config.maxPlayers = MaxPlayers;
            ElympicsWorld.Current = new ElympicsWorld(MaxPlayers);
        }

        [TearDown]
        public void TearDown()
        {
            if (_serverObject != null)
                Object.DestroyImmediate(_serverObject);
            Object.DestroyImmediate(_config);
            ElympicsBehavioursManager.ResetStatics();
            ElympicsWorld.Current = null;
        }

        [Test]
        public void ServerHasNoRecorderWhenTheCollectorRecordsNothing()
        {
            var server = CreateServer(new NullSnapshotAnalysisCollector(), out var adapter);

            Assert.IsNull(server.ReplayRecorder);
            Assert.IsNull(adapter.ReplayRecorder);
        }

        [Test]
        public void ServerRecordsWhenTheCollectorRecords()
        {
            var collector = new RecordingCollector();
            var server = CreateServer(collector, out var adapter);

            Assert.AreSame(collector, server.ReplayRecorder);
            Assert.AreSame(collector, adapter.ReplayRecorder);
        }

        [Test]
        public void RpcFromAnOutOfRangeSenderIsRecordedAsSenderMismatch()
        {
            var collector = new RecordingCollector();
            collector.Initialize(_config, new InitialMatchPlayerDatasGuid(ReplayFixture_0_2_0.CreatePlayers()), new LatestMessagePackSerializer());
            var adapter = CreateAdapter();
            adapter.ReplayRecorder = collector;
            var message = new ElympicsRpcMessage { NetworkId = 1, MethodId = 2, Arguments = Array.Empty<object>(), Sender = 99, SentOnTick = 3 };
            var list = new ElympicsRpcMessageList { Messages = new List<ElympicsRpcMessage> { message } };
            var invoked = 0;
            adapter.RpcMessageListReceived += _ => invoked++;

            adapter.OnInGameDataFromPlayerReliableReceived(MessagePackSerializer.Serialize<IToServer>(list), PlayerUserId);
            LogAssert.Expect(LogType.Warning, new Regex("RPC will be not invoked"));
            collector.Dispose();

            Assert.AreEqual(0, invoked);
            var packet = collector.Packages.Single().ReceivedRpcPackets.Single();
            Assert.AreEqual(ReceivedRpcOutcome.SenderMismatch, packet.Outcomes.Single());
        }

        private ElympicsServer CreateServer(SnapshotAnalysisCollector collector, out GameEngineAdapter adapter)
        {
            _serverObject = new GameObject("Elympics Server", typeof(ElympicsServer), typeof(ElympicsBehavioursManager), typeof(ElympicsFactory));
            var server = _serverObject.GetComponent<ElympicsServer>();
            var behavioursManager = _serverObject.GetComponent<ElympicsBehavioursManager>();
            behavioursManager.factory = _serverObject.GetComponent<ElympicsFactory>();
            adapter = CreateAdapter();
            var registry = ScriptableObject.CreateInstance<ElympicsPrefabRegistry>();
            registry.SetContents(Array.Empty<ElympicsPrefabRegistry.Entry>(), new Hash128(1, 2, 3, 4), 1);
            server.PrefabRegistry = registry;
            server.InitializeInternal(_config, adapter, behavioursManager, new NullServerPlayerHandler(), collector, null!);
            return server;
        }

        private GameEngineAdapter CreateAdapter()
        {
            var adapter = new GameEngineAdapter(_config);
            adapter.Initialize(new InitialMatchData
            {
                UserData = new[]
                {
                    new InitialMatchUserData { UserId = Guid.Parse("00000000-046c-0000-0000-000012345678") },
                    new InitialMatchUserData { UserId = Guid.Parse(PlayerUserId) },
                },
            });
            return adapter;
        }

        private sealed class RecordingCollector : SnapshotAnalysisCollector
        {
            public List<SnapshotSerializationPackage> Packages { get; } = new();

            public override void CaptureSnapshot(ElympicsSnapshotWithMetadata previousSnapshot, ElympicsSnapshotWithMetadata snapshot) => StoreToBuffer(previousSnapshot, snapshot);
            protected override void SaveInitData(SnapshotSaverInitData initData) { }

            protected override UniTaskVoid OnBufferLimit(SnapshotSerializationPackage package)
            {
                Packages.Add(package);
                return default;
            }

            protected override void SaveLastDataAndDispose(SnapshotSerializationPackage package) => Packages.Add(package);
        }
    }
}
