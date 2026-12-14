using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Elympics.Cysharp.Threading.Tasks;
using Elympics.SnapshotAnalysis;
using Elympics.SnapshotAnalysis.Serialization;
using NUnit.Framework;
using UnityEngine;

namespace Elympics.Tests.SnapshotAnalysis
{
    public class Replay030Tests
    {
        private RecordingCollector _collector;
        private ElympicsGameConfig _config;

        [SetUp]
        public void SetUp()
        {
            _config = ScriptableObject.CreateInstance<ElympicsGameConfig>();
            _collector = new RecordingCollector();
            _collector.Initialize(_config, new InitialMatchPlayerDatasGuid(Replay020Fixture.CreatePlayers()), new LatestMessagePackSerializer());
        }

        [TearDown]
        public void TearDown()
        {
            _collector.Dispose();
            Object.DestroyImmediate(_config);
        }

        [Test]
        public void OneChunkIsOnePackageWithoutOverlap()
        {
            CaptureSnapshots(2500);
            _collector.Dispose();

            CollectionAssert.AreEqual(new[] { 1000, 1000, 500 }, _collector.Packages.Select(x => x.Snapshots.Length));
            var ticks = _collector.Packages.SelectMany(x => x.Snapshots).Select(x => x.Tick).ToArray();
            CollectionAssert.AreEqual(Enumerable.Range(0, 2500).Select(x => (long)x), ticks);
            Assert.IsNull(_collector.Packages[0].End);
            Assert.IsNull(_collector.Packages[1].End);
            Assert.AreEqual(3, _collector.Packages[2].End.PackageCount);
            Assert.AreEqual(2499, _collector.Packages[2].End.EndTick);
        }

        [Test]
        public void FinalPackageIsWrittenWhenTheMatchEndsOnAChunkBoundary()
        {
            CaptureSnapshots(2000);
            _collector.RecordMatchEnd(MatchEndReason.GameCode);
            _collector.Dispose();

            Assert.AreEqual(3, _collector.Packages.Count);
            Assert.AreEqual(0, _collector.Packages[2].Snapshots.Length);
            Assert.AreEqual(MatchEndReason.GameCode, _collector.Packages[2].End.Reason);
            Assert.AreEqual(3, _collector.Packages[2].End.PackageCount);
            Assert.AreEqual(1999, _collector.Packages[2].End.EndTick);

            var replay = Deserialize(WriteFile());
            Assert.IsFalse(replay.IsTruncated);
            Assert.AreEqual(2000, replay.Snapshots.Count);
        }

        [Test]
        public void MatchEndDefaultsToAborted()
        {
            CaptureSnapshots(3);
            _collector.Dispose();

            Assert.AreEqual(MatchEndReason.Aborted, _collector.Packages.Single().End.Reason);
        }

        [Test]
        public void EveryLogSurvivesTheRoundTrip()
        {
            var input = new ElympicsInput { Tick = 5, Data = new List<KeyValuePair<int, byte[]>> { new(10, new byte[] { 1, 2 }) } };
            var rpc = new ElympicsRpcMessage { NetworkId = 3, MethodId = 4, Arguments = new object[] { 7 }, Sender = 1, SentOnTick = 5, ExecuteNotBeforeTick = 6 };

            CaptureSnapshots(1100, tick =>
            {
                if (tick == 5)
                {
                    _collector.RecordPlayerConnected(1);
                    _collector.RecordReceivedInputPacket(1, ReplayChannel.Unreliable, 4, new[] { new ReceivedInputRecord { Tick = 5, Outcome = ReceivedInputOutcome.Buffered, Input = input } });
                    _collector.RecordReceivedRpcPacket(1, ReplayChannel.Reliable, new[] { rpc }, new[] { ReceivedRpcOutcome.Queued });
                }
                _collector.DrainReceivedPackets(tick);
                _collector.RecordAppliedInput(tick, 1, tick == 5 ? input : null, tick != 5);
                if (tick == 6)
                    _collector.RecordRpcInvoked(tick, rpc, RpcInvokeOutcome.Invoked);
                if (tick == 1050)
                    _collector.RecordSentRpcs(tick, true, new ElympicsRpcMessageList { Messages = new List<ElympicsRpcMessage> { rpc } });
                if (tick is 7 or 1020)
                    _collector.RecordDispatchedCallback(tick, tick == 7 ? ReplayCallbackKind.PlayerConnected : ReplayCallbackKind.PlayerDisconnected, 1);
                _collector.RecordSentSnapshot(tick, 1, new Dictionary<int, byte[]> { { 9, null }, { 2, null }, { 40, null } });
            });
            _collector.RecordMatchEnd(MatchEndReason.ReadyTimeout);
            _collector.Dispose();

            var replay = Deserialize(WriteFile());

            Assert.IsFalse(replay.IsTruncated);
            Assert.AreEqual(MatchEndReason.ReadyTimeout, replay.End.Reason);
            Assert.AreEqual(1099, replay.End.EndTick);
            Assert.AreEqual(1100, replay.AppliedInputs.Count);
            CollectionAssert.AreEqual(Enumerable.Range(0, 1100).Select(x => (long)x), replay.AppliedInputs.Select(x => x.Tick));
            Assert.IsTrue(replay.AppliedInputs[6].Repeated);
            Assert.IsTrue(replay.TryGetAppliedInput(5, 1, out var applied));
            CollectionAssert.AreEqual(new byte[] { 1, 2 }, applied.Input.Data.Single().Value);
            Assert.IsTrue(replay.TryGetAppliedInput(6, 1, out applied));
            Assert.IsTrue(applied.IsRepeated);
            CollectionAssert.AreEqual(new byte[] { 1, 2 }, applied.Input.Data.Single().Value);

            var inputPacket = replay.ReceivedInputPackets.Single();
            Assert.AreEqual(5, inputPacket.ArrivalTick);
            Assert.AreEqual(4, inputPacket.LastReceivedSnapshot);
            Assert.AreEqual(ReplayChannel.Unreliable, inputPacket.Channel);
            Assert.AreEqual(ReceivedInputOutcome.Buffered, inputPacket.Inputs.Single().Outcome);

            var rpcPacket = replay.ReceivedRpcPackets.Single();
            Assert.AreEqual(ReceivedRpcOutcome.Queued, rpcPacket.Outcomes.Single());
            Assert.AreEqual(4, rpcPacket.Messages.Single().MethodId);
            var invoked = replay.InvokedRpcs.Single();
            Assert.AreEqual(6, invoked.Tick);
            Assert.AreEqual(rpcPacket.Ordinal, invoked.Ordinal);
            Assert.AreEqual(rpcPacket.Connection, invoked.Connection);
            Assert.AreEqual(0, invoked.IndexInPacket);

            var sentRpc = replay.SentRpcs.Single();
            Assert.AreEqual(1050, sentRpc.Tick);
            Assert.AreEqual(ReplayChannel.Reliable, sentRpc.Channel);

            CollectionAssert.AreEqual(new[] { 7L, 1020L }, replay.DispatchedCallbacks.Select(x => x.Tick));
            CollectionAssert.AreEqual(new[] { ReplayCallbackKind.PlayerConnected, ReplayCallbackKind.PlayerDisconnected }, replay.DispatchedCallbacks.Select(x => x.Kind));

            Assert.AreEqual(1100, replay.SentSnapshots.Count);
            CollectionAssert.AreEqual(new[] { 2, 9, 40 }, replay.SentSnapshots[1050].GetNetworkIds());
        }

        [Test]
        public void MetadataAndStatesAreRestoredWhenUnchanged()
        {
            CaptureSnapshots(1100);
            _collector.Dispose();

            Assert.IsNull(_collector.Packages[0].Snapshots[1].Metadata);
            Assert.IsNull(_collector.Packages[0].Snapshots[1].TickToPlayersInputData);
            var replay = Deserialize(WriteFile());
            var expected = Replay020Fixture.CreateSnapshot(0).Metadata;
            foreach (var snapshot in replay.Snapshots.Values)
            {
                Assert.AreEqual(expected.Count, snapshot.Metadata.Count);
                for (var i = 0; i < expected.Count; i++)
                {
                    Assert.AreEqual(expected[i].NetworkId, snapshot.Metadata[i].NetworkId);
                    Assert.AreEqual(expected[i].VisibleForIndex, snapshot.Metadata[i].VisibleForIndex);
                    Assert.AreEqual(expected[i].NetUpdateInterval, snapshot.Metadata[i].NetUpdateInterval);
                }
                Assert.AreEqual(3, snapshot.Data.Count(x => x.Value != null));
            }
        }

        [Test]
        public void ReceivedInputBytesAreKeptOnlyWhenTheyAreNeverApplied()
        {
            static ElympicsInput CreateInput(long tick) => new() { Tick = tick, Data = new List<KeyValuePair<int, byte[]>> { new(1, new byte[] { 1 }) } };
            _collector.RecordReceivedInputPacket(0, ReplayChannel.Reliable, 0, new[]
            {
                new ReceivedInputRecord { Tick = 10, Outcome = ReceivedInputOutcome.Buffered, Input = CreateInput(10) },
                new ReceivedInputRecord { Tick = 8, Outcome = ReceivedInputOutcome.Buffered, Input = CreateInput(8) },
                new ReceivedInputRecord { Tick = 9, Outcome = ReceivedInputOutcome.Duplicate, Input = CreateInput(9) },
                new ReceivedInputRecord { Tick = 1, Outcome = ReceivedInputOutcome.OutsideBuffer, Input = CreateInput(1) },
            });
            _collector.DrainReceivedPackets(10);
            _collector.Dispose();

            var inputs = _collector.Packages.Single().ReceivedInputPackets.Single().Inputs;
            Assert.IsNull(inputs[0].Input, "on-time input is in the applied log");
            Assert.IsNotNull(inputs[1].Input, "a late input was never applied");
            Assert.IsNull(inputs[2].Input, "a redundant copy is not needed");
            Assert.IsNotNull(inputs[3].Input, "an input outside the buffer was never applied");
        }

        [Test]
        public void ChangedChecksumIsDetected()
        {
            CaptureSnapshots(10);
            _collector.Dispose();
            var bytes = WriteFile();
            bytes[^1] ^= 0xFF;

            _ = Assert.Throws<InvalidDataException>(() => Deserialize(bytes));
        }

        [Test]
        public void ChangedPackageBytesAreDetected()
        {
            CaptureSnapshots(10);
            _collector.Dispose();
            var bytes = WriteFile();
            bytes[^20] ^= 0xFF;

            _ = Assert.Throws<InvalidDataException>(() => Deserialize(bytes));
        }

        [Test]
        public void FileCutInsideAPackageIsDetected()
        {
            CaptureSnapshots(1100);
            _collector.Dispose();
            var bytes = WriteFile();

            _ = Assert.Throws<InvalidDataException>(() => Deserialize(bytes.Take(bytes.Length - 3).ToArray()));
        }

        [Test]
        public void FileWithoutItsLastPackageIsTruncated()
        {
            CaptureSnapshots(1100);
            _collector.Dispose();
            var bytes = WriteFile(_collector.Packages.Take(1).ToArray());

            var replay = Deserialize(bytes);

            Assert.IsTrue(replay.IsTruncated);
            Assert.IsNull(replay.End);
            Assert.AreEqual(1000, replay.Snapshots.Count);
        }

        [Test]
        public void FileMissingAMiddlePackageIsDetected()
        {
            CaptureSnapshots(2500);
            _collector.Dispose();
            var bytes = WriteFile(new[] { _collector.Packages[0], _collector.Packages[2] });

            _ = Assert.Throws<InvalidDataException>(() => Deserialize(bytes));
        }

        private void CaptureSnapshots(int count, System.Action<long> beforeCapture = null)
        {
            ElympicsSnapshotWithMetadata previous = null;
            for (var tick = 0L; tick < count; tick++)
            {
                beforeCapture?.Invoke(tick);
                var snapshot = Replay020Fixture.CreateSnapshot(tick);
                _collector.CaptureSnapshot(previous, snapshot);
                previous = snapshot;
            }
        }

        private byte[] WriteFile(IReadOnlyList<SnapshotSerializationPackage> packages = null)
        {
            var serializer = new LatestMessagePackSerializer();
            using var stream = new MemoryStream();
            Task.Run(async () =>
            {
                await serializer.SerializeVersionToStream(stream, SerializationUtil.LatestVersion);
                await serializer.SerializeToStream(stream, _collector.InitData);
                foreach (var package in packages ?? _collector.Packages)
                    await ReplayPackageChecksum.WritePackageAsync(serializer, stream, package);
            }).GetAwaiter().GetResult();
            return stream.ToArray();
        }

        private static SnapshotReplayData Deserialize(byte[] bytes)
        {
            using var stream = new MemoryStream(bytes);
            return SnapshotDeserializer.DeserializeSnapshots(stream);
        }

        private sealed class RecordingCollector : SnapshotAnalysisCollector
        {
            public SnapshotSaverInitData InitData { get; private set; }
            public List<SnapshotSerializationPackage> Packages { get; } = new();

            public override void CaptureSnapshot(ElympicsSnapshotWithMetadata previousSnapshot, ElympicsSnapshotWithMetadata snapshot) => StoreToBuffer(previousSnapshot, snapshot);
            protected override void SaveInitData(SnapshotSaverInitData initData) => InitData = initData;

            protected override UniTaskVoid OnBufferLimit(SnapshotSerializationPackage package)
            {
                Packages.Add(package);
                return default;
            }

            protected override void SaveLastDataAndDispose(SnapshotSerializationPackage package) => Packages.Add(package);
        }
    }
}
