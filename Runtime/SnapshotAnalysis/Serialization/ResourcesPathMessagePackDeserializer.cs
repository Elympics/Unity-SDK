#nullable enable

using System;
using System.Collections.Generic;
using MessagePack;
using MessagePack.Formatters;
using MessagePack.Resolvers;

namespace Elympics.SnapshotAnalysis.Serialization
{
    internal static partial class SnapshotDeserializer
    {
        /// <summary>Reads files whose spawned objects are identified by their Resources paths instead of prefab IDs.</summary>
        private sealed class ResourcesPathMessagePackDeserializer : LatestMessagePackDeserializer
        {
            internal const string Version = "0.1.0";

            private readonly PrefabRegistryLookup _prefabLookup;
            private SnapshotWithGameStartTickFormatter? _snapshotFormatter;

            public ResourcesPathMessagePackDeserializer(PrefabRegistryLookup prefabLookup) => _prefabLookup = prefabLookup;

            protected override long? GetGameStartTick(SnapshotSerializationPackage package) => _snapshotFormatter!.LastGameStartTick;

            protected override MessagePackSerializerOptions CreateOptions()
            {
                var latestOptions = base.CreateOptions();
                _snapshotFormatter = new SnapshotWithGameStartTickFormatter(latestOptions.Resolver.GetFormatterWithVerify<ElympicsSnapshotWithMetadata>());
                return latestOptions.WithResolver(CompositeResolver.Create(
                    new IMessagePackFormatter[] { new InstanceDataWithResourcesPathFormatter(_prefabLookup), _snapshotFormatter },
                    new[] { latestOptions.Resolver }));
            }
        }

        /// <summary>Reads the start tick that version 0.1.0 stored in every snapshot (key 7) instead of in the package.</summary>
        private sealed class SnapshotWithGameStartTickFormatter : IMessagePackFormatter<ElympicsSnapshotWithMetadata>
        {
            private const int GameStartTickKey = 7;

            private readonly IMessagePackFormatter<ElympicsSnapshotWithMetadata> _latestFormatter;

            public long? LastGameStartTick { get; private set; }

            public SnapshotWithGameStartTickFormatter(IMessagePackFormatter<ElympicsSnapshotWithMetadata> latestFormatter) =>
                _latestFormatter = latestFormatter;

            public void Serialize(ref MessagePackWriter writer, ElympicsSnapshotWithMetadata value, MessagePackSerializerOptions options) =>
                throw new NotSupportedException($"Snapshot files are only written in version {SerializationUtil.LatestVersion}.");

            public ElympicsSnapshotWithMetadata Deserialize(ref MessagePackReader reader, MessagePackSerializerOptions options)
            {
                var peekReader = reader.CreatePeekReader();
                if (!peekReader.TryReadNil() && peekReader.ReadArrayHeader() > GameStartTickKey)
                {
                    for (var i = 0; i < GameStartTickKey; i++)
                        peekReader.Skip();
                    if (!peekReader.TryReadNil())
                        LastGameStartTick = peekReader.ReadInt64();
                }
                return _latestFormatter.Deserialize(ref reader, options);
            }
        }

        private sealed class InstanceDataWithResourcesPathFormatter : IMessagePackFormatter<DynamicElympicsBehaviourInstanceData>
        {
            private readonly PrefabRegistryLookup _prefabLookup;
            private readonly Dictionary<string, int> _prefabIdsByResourcesPath = new();

            public InstanceDataWithResourcesPathFormatter(PrefabRegistryLookup prefabLookup) => _prefabLookup = prefabLookup;

            public void Serialize(ref MessagePackWriter writer, DynamicElympicsBehaviourInstanceData value, MessagePackSerializerOptions options) =>
                throw new NotSupportedException($"Snapshot files are only written in version {SerializationUtil.LatestVersion}.");

            public DynamicElympicsBehaviourInstanceData Deserialize(ref MessagePackReader reader, MessagePackSerializerOptions options)
            {
                options.Security.DepthStep(ref reader);
                var length = reader.ReadArrayHeader();
                var id = 0;
                var networkIds = Array.Empty<int>();
                var resourcesPath = string.Empty;
                for (var i = 0; i < length; i++)
                    switch (i)
                    {
                        case 0:
                            id = reader.ReadInt32();
                            break;
                        case 1:
                            networkIds = options.Resolver.GetFormatterWithVerify<int[]>().Deserialize(ref reader, options);
                            break;
                        case 2:
                            resourcesPath = reader.ReadString() ?? string.Empty;
                            break;
                        default:
                            reader.Skip();
                            break;
                    }
                reader.Depth--;

                return new DynamicElympicsBehaviourInstanceData(id, networkIds, GetPrefabId(resourcesPath));
            }

            private int GetPrefabId(string resourcesPath)
            {
                if (_prefabIdsByResourcesPath.TryGetValue(resourcesPath, out var prefabId))
                    return prefabId;
                if (!_prefabLookup.TryGetIdByResourcesPath(resourcesPath, out prefabId))
                    throw new ElympicsException($"The snapshot file spawns prefab {resourcesPath}, which isn't in the prefab registry. "
                        + $"Fix: restore the prefab at Resources/{resourcesPath} with an {nameof(ElympicsBehaviour)}, then rescan the prefab registry.");
                _prefabIdsByResourcesPath.Add(resourcesPath, prefabId);
                return prefabId;
            }
        }
    }
}
