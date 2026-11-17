#nullable enable

using System;
using System.Collections.Generic;
using UnityEngine;

namespace Elympics
{
    /// <summary>Maps prefabs and Resources paths to prefab IDs, and prefab IDs to prefabs, for one match.</summary>
    internal sealed class PrefabRegistryLookup
    {
        internal const string RebuildFix = "Fix: build the server and the client from the same project state.";

        private static readonly Func<string, GameObject?> LoadFromResourcesDefault = path => Resources.Load<GameObject>(path);

        private readonly IReadOnlyList<ElympicsPrefabRegistry.Entry> _entries;
        private readonly Dictionary<GameObject, int> _idsByPrefab = new();
        private readonly Func<string, GameObject?> _loadFromResources;

        /// <param name="loadFromResources">Resolves a Resources path to a prefab. Defaults to <see cref="Resources.Load{T}(string)"/>.</param>
        internal PrefabRegistryLookup(ElympicsPrefabRegistry registry, Func<string, GameObject?>? loadFromResources = null)
        {
            _entries = registry.Entries;
            _loadFromResources = loadFromResources ?? LoadFromResourcesDefault;
            for (var id = 0; id < _entries.Count; id++)
            {
                var entry = _entries[id];
                if (entry.prefab != null)
                    _idsByPrefab[entry.prefab] = id;
            }
        }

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
            // Resources.Load returns a real null for a missing path, so ?? is safe here.
            var prefab = LoadFromResources(pathInResources)
                ?? throw new ElympicsException($"There is no prefab at Resources path {pathInResources}. "
                    + "Fix: make sure the path is relative to a Resources folder.");
            return GetId(prefab);
        }

        internal bool TryGetIdByResourcesPath(string pathInResources, out int id)
        {
            id = -1;
            var prefab = LoadFromResources(pathInResources);
            return prefab != null && _idsByPrefab.TryGetValue(prefab, out id);
        }

        internal GameObject GetPrefab(int id)
        {
            if (id >= 0 && id < _entries.Count && _entries[id].prefab != null)
                return _entries[id].prefab;
            throw new ElympicsException($"Received an unknown prefab ID {id} (the local prefab registry has {_entries.Count} entries). "
                + $"The server and client prefab registries differ. {RebuildFix}");
        }

        private GameObject? LoadFromResources(string pathInResources) =>
            string.IsNullOrEmpty(pathInResources) ? null : _loadFromResources(pathInResources);
    }
}
