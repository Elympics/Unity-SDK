#nullable enable

using System;
using System.IO;
using MessagePack;

namespace Elympics.SnapshotAnalysis.Serialization
{
    internal static partial class SnapshotDeserializer
    {
        /// <param name="prefabRegistry">Maps the prefabs that version 0.1.0 files name by Resources path to prefab IDs.
        /// Defaults to the project's registry.</param>
        /// <param name="loadFromResources">Resolves those Resources paths. Defaults to <see cref="UnityEngine.Resources.Load{T}(string)"/>.</param>
        public static SnapshotReplayData DeserializeSnapshots(Stream stream, ElympicsPrefabRegistry? prefabRegistry = null,
            Func<string, UnityEngine.GameObject?>? loadFromResources = null)
        {
            var serializerVersion = MessagePackSerializer.Deserialize<string>(stream);
            return CreateMatchingDeserializer(serializerVersion, prefabRegistry, loadFromResources).DeserializeSnapshots(stream);
        }

        private static Deserializer CreateMatchingDeserializer(string version, ElympicsPrefabRegistry? prefabRegistry,
            Func<string, UnityEngine.GameObject?>? loadFromResources)
        {
            return version switch
            {
                SerializationUtil.LatestVersion => new LatestMessagePackDeserializer(),
                ResourcesPathMessagePackDeserializer.Version => new ResourcesPathMessagePackDeserializer(
                    new PrefabRegistryLookup(prefabRegistry ? prefabRegistry : ElympicsPrefabRegistry.LoadOrCreateEmpty(), loadFromResources)),
                _ => throw new ArgumentException($"Unknown deserializer version: {version}", nameof(version)),
            };
        }

        private abstract class Deserializer
        {
            public abstract SnapshotReplayData DeserializeSnapshots(Stream stream);
        }
    }
}
