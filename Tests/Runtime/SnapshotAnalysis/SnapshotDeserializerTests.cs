using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Elympics.Cysharp.Threading.Tasks;
using Elympics.SnapshotAnalysis;
using Elympics.SnapshotAnalysis.Serialization;
using MessagePack;
using MessagePack.Formatters;
using MessagePack.Resolvers;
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
                await _sut.SerializeToStream(stream,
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
            await _sut.SerializeToStream(stream, new SnapshotSerializationPackage { Snapshots = new[] { first, second } });
            await _sut.SerializeToStream(stream, new SnapshotSerializationPackage { Snapshots = new[] { third } });

            stream.Position = 0;
            var deserialized = SnapshotDeserializer.DeserializeSnapshots(stream);

            Assert.AreEqual(3, deserialized.Snapshots.Count);
            foreach (var tick in new long[] { 1, 2 })
            {
                CollectionAssert.AreEqual(new byte[] { 1, 2, 3 }, deserialized.Snapshots[tick].Data![27]);
                CollectionAssert.AreEqual(new byte[] { 1, 2, 3 }, deserialized.Snapshots[tick].Data![28]);
            }
        });

        [Test]
        public void Version010FilesMapResourcesPathsToPrefabIds()
        {
            var snapshot = CreateTestSnapshot(0);
            var stream = CreateVersion010Stream(snapshot, ResourcesPaths);

            var deserialized = SnapshotDeserializer.DeserializeSnapshots(stream, CreateRegistry(), LoadFromFakeResources);

            AssertSnapshotsAreEqual(snapshot, deserialized.Snapshots[0]);
        }

        [Test]
        public void Version010FilesWithAnUnregisteredPathThrow()
        {
            var stream = CreateVersion010Stream(CreateTestSnapshot(0), new[] { "a/zero", "missing/prefab", "c/two" });

            var exception = Assert.Catch(() => SnapshotDeserializer.DeserializeSnapshots(stream, CreateRegistry(), LoadFromFakeResources));

            while (exception.InnerException != null)
                exception = exception.InnerException;
            Assert.That(exception, Is.TypeOf<ElympicsException>());
            StringAssert.Contains("missing/prefab", exception.Message);
        }

        [Test]
        public void Version010FilesReadTheGameStartTickFromTheirSnapshots()
        {
            var stream = CreateVersion010Stream(CreateTestSnapshot(0), ResourcesPaths, gameStartTick: 40);

            var deserialized = SnapshotDeserializer.DeserializeSnapshots(stream, CreateRegistry(), LoadFromFakeResources);

            Assert.AreEqual(40L, deserialized.GameStartTick);
        }

        private static readonly string[] ResourcesPaths = { "a/zero", "b/one", "c/two" };
        private readonly Dictionary<string, UnityEngine.GameObject> _prefabsInFakeResources = new(StringComparer.OrdinalIgnoreCase);

        [TearDown]
        public void DestroyFakePrefabs()
        {
            foreach (var prefab in _prefabsInFakeResources.Values)
                UnityEngine.Object.DestroyImmediate(prefab);
            _prefabsInFakeResources.Clear();
        }

        private ElympicsPrefabRegistry CreateRegistry()
        {
            var entries = ResourcesPaths.Select((path, id) =>
            {
                var prefab = new UnityEngine.GameObject(path);
                _prefabsInFakeResources.Add(path, prefab);
                return new ElympicsPrefabRegistry.Entry(id.ToString(), prefab);
            }).ToArray();
            var registry = UnityEngine.ScriptableObject.CreateInstance<ElympicsPrefabRegistry>();
            registry.SetContents(entries, default, 0);
            return registry;
        }

        private UnityEngine.GameObject LoadFromFakeResources(string path) => _prefabsInFakeResources.GetValueOrDefault(path);

        /// <summary>Writes a file in the 0.1.0 format, which identified spawned prefabs by their Resources paths
        /// and stored the start tick in every snapshot.</summary>
        private static MemoryStream CreateVersion010Stream(ElympicsSnapshotWithMetadata snapshot, string[] pathsByPrefabId, long? gameStartTick = null)
        {
            var resolver = CompositeResolver.Create(
                new IMessagePackFormatter[] { new InstanceDataWithResourcesPathFormatter(pathsByPrefabId) },
                new[] { MessagePackSerializer.DefaultOptions.Resolver });
            var snapshotFormatters = gameStartTick is { } tick
                ? new IMessagePackFormatter[] { new SnapshotWithGameStartTickWriter(MessagePackSerializer.DefaultOptions.WithResolver(resolver), tick) }
                : Array.Empty<IMessagePackFormatter>();
            var options = MessagePackSerializer.DefaultOptions
                .WithCompression(MessagePackCompression.Lz4BlockArray)
                .WithResolver(CompositeResolver.Create(snapshotFormatters, new[] { resolver }));
            var stream = new MemoryStream();
            MessagePackSerializer.Serialize(stream, "0.1.0");
            MessagePackSerializer.Serialize(stream, CreateTestInitData(), options);
            MessagePackSerializer.Serialize(stream, new SnapshotSerializationPackage { Snapshots = new[] { snapshot } }, options);
            stream.Position = 0;
            return stream;
        }

        private class InstanceDataWithResourcesPathFormatter : IMessagePackFormatter<DynamicElympicsBehaviourInstanceData>
        {
            private readonly string[] _pathsByPrefabId;

            public InstanceDataWithResourcesPathFormatter(string[] pathsByPrefabId) => _pathsByPrefabId = pathsByPrefabId;

            public void Serialize(ref MessagePackWriter writer, DynamicElympicsBehaviourInstanceData value, MessagePackSerializerOptions options)
            {
                writer.WriteArrayHeader(3);
                writer.Write(value.ID);
                options.Resolver.GetFormatterWithVerify<int[]>().Serialize(ref writer, value.NetworkIds, options);
                writer.Write(_pathsByPrefabId[value.PrefabId]);
            }

            public DynamicElympicsBehaviourInstanceData Deserialize(ref MessagePackReader reader, MessagePackSerializerOptions options) =>
                throw new NotSupportedException();
        }

        private class SnapshotWithGameStartTickWriter : IMessagePackFormatter<ElympicsSnapshotWithMetadata>
        {
            private const int GameStartTickKey = 7;

            private readonly MessagePackSerializerOptions _latestOptions;
            private readonly long _gameStartTick;

            public SnapshotWithGameStartTickWriter(MessagePackSerializerOptions latestOptions, long gameStartTick)
            {
                _latestOptions = latestOptions;
                _gameStartTick = gameStartTick;
            }

            public void Serialize(ref MessagePackWriter writer, ElympicsSnapshotWithMetadata value, MessagePackSerializerOptions options)
            {
                var latestReader = new MessagePackReader(MessagePackSerializer.Serialize(value, _latestOptions));
                var length = latestReader.ReadArrayHeader();
                Assert.That(length, Is.LessThanOrEqualTo(GameStartTickKey));
                writer.WriteArrayHeader(GameStartTickKey + 1);
                for (var i = 0; i < length; i++)
                    writer.WriteRaw(latestReader.ReadRaw());
                for (var i = length; i < GameStartTickKey; i++)
                    writer.WriteNil();
                writer.Write(_gameStartTick);
            }

            public ElympicsSnapshotWithMetadata Deserialize(ref MessagePackReader reader, MessagePackSerializerOptions options) =>
                throw new NotSupportedException();
        }

        [TestCase(null)]
        [TestCase(123L)]
        public void PackageGameStartTickSurvivesSerialization(long? startTick)
        {
            var package = new SnapshotSerializationPackage { Snapshots = new[] { CreateTestSnapshot(0) }, GameStartTick = startTick };

            var deserialized = MessagePackSerializer.Deserialize<SnapshotSerializationPackage>(MessagePackSerializer.Serialize(package));

            Assert.AreEqual(startTick, deserialized.GameStartTick);
        }

        [UnityTest]
        public IEnumerator DeserializerReturnsTheLastGameStartTickOfThePackages() => UniTask.ToCoroutine(async () =>
        {
            MemoryStream stream = new();
            await _sut.SerializeVersionToStream(stream, SerializationUtil.LatestVersion);
            await _sut.SerializeToStream(stream, CreateTestInitData());
            await _sut.SerializeToStream(stream, new SnapshotSerializationPackage { Snapshots = new[] { CreateTestSnapshot(0) } });
            await _sut.SerializeToStream(stream, new SnapshotSerializationPackage { Snapshots = new[] { CreateTestSnapshot(1) }, GameStartTick = 40 });
            await _sut.SerializeToStream(stream, new SnapshotSerializationPackage { Snapshots = new[] { CreateTestSnapshot(2) } });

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
            await _sut.SerializeToStream(stream, new SnapshotSerializationPackage { Snapshots = new[] { CreateTestSnapshot(0) } });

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
                    new() { Name = "test", NetworkId = 27, PredictableFor = ElympicsPlayer.All, PrefabName = "test"},
                    new() { Name = "test", NetworkId = 28, PredictableFor = ElympicsPlayer.All, PrefabName = "test"}
                });
        }

        private class ElympicsBehaviourMetadataComparer : IComparer
        {
            public int Compare(object x, object y)
            {
                var a = (ElympicsBehaviourMetadata)x;
                var b = (ElympicsBehaviourMetadata)x;

                var equal = a.Name == b.Name;
                equal &= a.NetworkId == b.NetworkId;
                equal &= a.PredictableFor == b.PredictableFor;
                equal &= a.PrefabName == b.PrefabName;


                if (!equal)
                    return 1;

                return equal ? 0 : 1;
            }
        }
    }
}
