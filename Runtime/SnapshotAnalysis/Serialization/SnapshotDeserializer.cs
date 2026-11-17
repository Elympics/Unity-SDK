#nullable enable

using System;
using System.IO;
using MessagePack;

namespace Elympics.SnapshotAnalysis.Serialization
{
    internal static partial class SnapshotDeserializer
    {
        /// <param name="prefabRegistry">Maps the Resources paths of spawned prefabs in version 0.1.0 files to prefab IDs.
        /// Defaults to the project's registry.</param>
        public static SnapshotReplayData DeserializeSnapshots(Stream stream, ElympicsPrefabRegistry? prefabRegistry = null)
        {
            var serializerVersion = MessagePackSerializer.Deserialize<string>(stream);
            return CreateMatchingDeserializer(serializerVersion, prefabRegistry).DeserializeSnapshots(stream);
        }

        private static Deserializer CreateMatchingDeserializer(string version, ElympicsPrefabRegistry? prefabRegistry)
        {
            return version switch
            {
                SerializationUtil.LatestVersion => new LatestMessagePackDeserializer(),
                ResourcesPathMessagePackDeserializer.Version => new ResourcesPathMessagePackDeserializer(
                    new PrefabRegistryLookup(prefabRegistry != null ? prefabRegistry : ElympicsPrefabRegistry.LoadOrCreateEmpty())),
                _ => throw new ArgumentException($"Unknown deserializer version: {version}", nameof(version)),
            };
        }

        private abstract class Deserializer
        {
            public abstract SnapshotReplayData DeserializeSnapshots(Stream stream);
        }
    }
}
