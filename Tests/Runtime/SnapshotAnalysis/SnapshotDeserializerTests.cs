using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Elympics.Cysharp.Threading.Tasks;
using Elympics.SnapshotAnalysis;
using Elympics.SnapshotAnalysis.Serialization;
using NUnit.Framework;
using UnityEngine.TestTools;

namespace Elympics.Tests.SnapshotAnalysis
{
    public class SnapshotDeserializerTests
    {
        private LatestMessagePackSerializer _sut = new();

        private static readonly int[] Count = { 0, 1, 2, 3, 5, 257 };
        [UnityTest]
        public IEnumerator Deserialize([ValueSource(nameof(Count))] int count) => UniTask.ToCoroutine(async () =>
        {
            MemoryStream stream = new();
            Dictionary<long, ElympicsSnapshotWithMetadata> snapshots = new(count);
            var initData = CreateTestInitData();

            for (var i = 0; i < count; i++)
                snapshots.Add(i, CreateTestSnapshot(i));

            await _sut.SerializeVersionToStream(stream, SerializationUtil.LatestVersion);
            await _sut.SerializeToStream(stream, initData);

            for (var i = 0; i < count; i++)
                await ReplayPackageChecksum.WritePackageAsync(_sut, stream,
                    new SnapshotSerializationPackage
                    {
                        Snapshots = new ElympicsSnapshotWithMetadata[]
                            { snapshots[i] }
                    });

            stream.Position = 0;
            var deserialized = SnapshotDeserializer.DeserializeSnapshots(stream);

            Assert.AreEqual(initData, deserialized.InitData);
            Assert.AreEqual(snapshots.Count, deserialized.Snapshots.Count);
            CollectionAssert.AreEqual(snapshots.Keys, deserialized.Snapshots.Keys);

            foreach (var (a, b) in snapshots.Values.Zip(deserialized.Snapshots.Values, (x, y) => (x, y)))
                AssertSnapshotsAreEqual(a, b);
        });

        // The collector stores a state that did not change as null, and the deserializer restores it from the last stored one.
        [UnityTest]
        public IEnumerator UnchangedStatesAreRestoredFromEarlierSnapshots() => UniTask.ToCoroutine(async () =>
        {
            MemoryStream stream = new();
            var first = CreateTestSnapshot(0);
            var second = CreateTestSnapshot(1);
            second.Data![27] = null!;
            var third = CreateTestSnapshot(2);
            third.Data![27] = null!;
            third.Data[28] = null!;

            await _sut.SerializeVersionToStream(stream, SerializationUtil.LatestVersion);
            await _sut.SerializeToStream(stream, CreateTestInitData());
            await ReplayPackageChecksum.WritePackageAsync(_sut, stream, new SnapshotSerializationPackage { Snapshots = new[] { first, second } });
            await ReplayPackageChecksum.WritePackageAsync(_sut, stream, new SnapshotSerializationPackage { Snapshots = new[] { third } });

            stream.Position = 0;
            var deserialized = SnapshotDeserializer.DeserializeSnapshots(stream);

            Assert.AreEqual(3, deserialized.Snapshots.Count);
            foreach (var tick in new long[] { 1, 2 })
            {
                CollectionAssert.AreEqual(new byte[] { 1, 2, 3 }, deserialized.Snapshots[tick].Data![27]);
                CollectionAssert.AreEqual(new byte[] { 1, 2, 3 }, deserialized.Snapshots[tick].Data![28]);
            }
        });

        [TestCase(null)]
        [TestCase(123L)]
        public void PackageGameStartTickSurvivesSerialization(long? startTick)
        {
            var package = new SnapshotSerializationPackage { Snapshots = new[] { CreateTestSnapshot(0) }, GameStartTick = startTick };

            var deserialized = MessagePack.MessagePackSerializer.Deserialize<SnapshotSerializationPackage>(MessagePack.MessagePackSerializer.Serialize(package));

            Assert.AreEqual(startTick, deserialized.GameStartTick);
        }

        [UnityTest]
        public IEnumerator DeserializerReturnsTheLastGameStartTickOfThePackages() => UniTask.ToCoroutine(async () =>
        {
            MemoryStream stream = new();
            await _sut.SerializeVersionToStream(stream, SerializationUtil.LatestVersion);
            await _sut.SerializeToStream(stream, CreateTestInitData());
            await ReplayPackageChecksum.WritePackageAsync(_sut, stream, new SnapshotSerializationPackage { Snapshots = new[] { CreateTestSnapshot(0) } });
            await ReplayPackageChecksum.WritePackageAsync(_sut, stream, new SnapshotSerializationPackage { Snapshots = new[] { CreateTestSnapshot(1) }, GameStartTick = 40 });
            await ReplayPackageChecksum.WritePackageAsync(_sut, stream, new SnapshotSerializationPackage { Snapshots = new[] { CreateTestSnapshot(2) } });

            stream.Position = 0;
            var deserialized = SnapshotDeserializer.DeserializeSnapshots(stream);

            Assert.AreEqual(40L, deserialized.GameStartTick);
        });

        [UnityTest]
        public IEnumerator DeserializerReturnsNoGameStartTickWhenNoPackageHasOne() => UniTask.ToCoroutine(async () =>
        {
            MemoryStream stream = new();
            await _sut.SerializeVersionToStream(stream, SerializationUtil.LatestVersion);
            await _sut.SerializeToStream(stream, CreateTestInitData());
            await ReplayPackageChecksum.WritePackageAsync(_sut, stream, new SnapshotSerializationPackage { Snapshots = new[] { CreateTestSnapshot(0) } });

            stream.Position = 0;
            var deserialized = SnapshotDeserializer.DeserializeSnapshots(stream);

            Assert.IsNull(deserialized.GameStartTick);
        });

        private static void AssertSnapshotsAreEqual(ElympicsSnapshotWithMetadata snapshot, ElympicsSnapshotWithMetadata retrievedSnapshot)
        {
            Assert.AreEqual(snapshot.Tick, retrievedSnapshot.Tick);
            Assert.AreEqual(snapshot.TickStartUtc, retrievedSnapshot.TickStartUtc);
            Assert.AreEqual(snapshot.TickEndUtc, retrievedSnapshot.TickEndUtc);
            CollectionAssert.AreEqual(snapshot.Data, retrievedSnapshot.Data);
            CollectionAssert.AreEqual(snapshot.Metadata, retrievedSnapshot.Metadata, new ElympicsBehaviourMetadataComparer());
            CollectionAssert.AreEqual(snapshot.Factory.Parts, retrievedSnapshot.Factory.Parts);
        }

        private static SnapshotSaverInitData CreateTestInitData() => new("test", "test", "test", "test", 6, "test", 30f, default, null, new List<InitialMatchPlayerDataGuid>());

        private static ElympicsSnapshotWithMetadata CreateTestSnapshot(long tick)
        {
            var tickStartUtc = DateTime.UtcNow;
            var tickEndUtc = DateTime.UtcNow;
            return new ElympicsSnapshotWithMetadata(
                tick,
                tickStartUtc,
                new
                (
                    new()
                    {
                        { 27, new(29, new(1, new() { { 30, new(31, new[] { 32 }, 1) } } )) },
                        { 33, new(34, new(1, new() { { 35, new(36, new[] { 37 }, 2) } } )) },
                    }
                ),
                new() { { 27, new byte[] { 1, 2, 3 } }, { 28, new byte[] { 1, 2, 3 } } },
                null,
                tickEndUtc,
                new()
                {
                    new() { Name = "test", NetworkId = 27, PredictableFor = ElympicsPlayer.FromIndex(1), VisibleFor = ElympicsPlayer.World, NetUpdateInterval = 3, PrefabName = "test"},
                    new() { Name = "test", NetworkId = 28, PredictableFor = ElympicsPlayer.All, VisibleFor = ElympicsPlayer.FromIndex(0), NetUpdateInterval = 1, PrefabName = "test"}
                });
        }

        private class ElympicsBehaviourMetadataComparer : IComparer
        {
            public int Compare(object x, object y)
            {
                var a = (ElympicsBehaviourMetadata)x;
                var b = (ElympicsBehaviourMetadata)y;

                var equal = a.Name == b.Name;
                equal &= a.NetworkId == b.NetworkId;
                equal &= a.PredictableFor == b.PredictableFor;
                equal &= a.VisibleFor == b.VisibleFor;
                equal &= a.NetUpdateInterval == b.NetUpdateInterval;
                equal &= a.PrefabName == b.PrefabName;

                return equal ? 0 : 1;
            }
        }
    }
}
