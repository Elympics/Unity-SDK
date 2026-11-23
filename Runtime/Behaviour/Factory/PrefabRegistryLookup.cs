#nullable enable

using System;
using System.Collections.Generic;
using UnityEngine;

namespace Elympics
{
    /// <summary>Maps prefabs and Resources paths to prefab IDs, and prefab IDs to prefabs.</summary>
    internal sealed class PrefabRegistryLookup
    {
        internal const string RebuildFix = "Fix: build the server and the client from the same project state.";

        private readonly Dictionary<int, GameObject> _prefabsById = new();
        private readonly Dictionary<GameObject, int> _idsByPrefab = new();
        private readonly Func<string, GameObject?>? _loadFromResources;

        /// <param name="loadFromResources">Resolves a Resources path to a prefab. Defaults to <see cref="Resources.Load{T}(string)"/>.</param>
        internal PrefabRegistryLookup(ElympicsPrefabRegistry registry, Func<string, GameObject?>? loadFromResources = null)
        {
            _loadFromResources = loadFromResources;
            foreach (var entry in registry.Entries)
            {
                if (entry.prefab == null)
                    continue;
                var id = ElympicsPrefabRegistry.ComputeId(entry.guid);
                if (_prefabsById.TryGetValue(id, out var other))
                    throw new ElympicsException(CreateIdCollisionMessage(other.name, entry.prefab.name, id));
                _prefabsById.Add(id, entry.prefab);
                _idsByPrefab[entry.prefab] = id;
            }
        }

        internal static string CreateIdCollisionMessage(string prefabName, string otherPrefabName, int id) =>
            $"Prefabs {prefabName} and {otherPrefabName} get the same prefab ID {id} from their asset GUIDs. "
            + "Fix: duplicate one of them (the copy gets a new GUID), switch its references to the copy and delete the original.";

        internal int GetId(GameObject prefab)
        {
            if (prefab == null)
                throw new ElympicsException("The prefab to instantiate is null.");
            if (_idsByPrefab.TryGetValue(prefab, out var id))
                return id;
            if (prefab.scene.IsValid())
                throw new ElympicsException($"{prefab.name} can't be instantiated by Elympics, because it is an object in a scene, not a prefab. "
                    + "Fix: pass the prefab asset.");
            throw new ElympicsException($"Prefab {prefab.name} can't be instantiated by Elympics, because it isn't in the prefab registry. "
                + $"Fix: enable Spawnable on the {nameof(ElympicsBehaviour)} at the root of the prefab (add one if the root has none).");
        }

        internal int GetId(string pathInResources)
        {
            var prefab = LoadFromResources(pathInResources);
            return prefab
                ? GetId(prefab!)
                : throw new ElympicsException($"There is no prefab at Resources path {pathInResources}. "
                    + "Fix: make sure the path is relative to a Resources folder.");
        }

        internal bool TryGetIdByResourcesPath(string pathInResources, out int id)
        {
            id = -1;
            var prefab = LoadFromResources(pathInResources);
            return prefab != null && _idsByPrefab.TryGetValue(prefab, out id);
        }

        internal GameObject GetPrefab(int id) =>
            _prefabsById.TryGetValue(id, out var prefab) && prefab != null
                ? prefab
                : throw new ElympicsException($"Received an unknown prefab ID {id}: the prefab is registered on the server but not here. "
                    + RebuildFix);

        private GameObject? LoadFromResources(string pathInResources) =>
            string.IsNullOrEmpty(pathInResources) ? null
            : _loadFromResources != null ? _loadFromResources(pathInResources)
            : Resources.Load<GameObject>(pathInResources);
    }
}
