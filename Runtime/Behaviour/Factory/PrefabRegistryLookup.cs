#nullable enable

using System;
using System.Collections.Generic;
using UnityEngine;

namespace Elympics
{
    /// <summary>Maps prefabs and Resources paths to prefab IDs and back, for one match.</summary>
    internal sealed class PrefabRegistryLookup
    {
        internal const string RebuildFix = "Fix: build the server and the client from the same project state.";

        private readonly IReadOnlyList<ElympicsPrefabRegistry.Entry> _entries;
        private readonly Dictionary<GameObject, int> _idsByPrefab = new();
        // Resources.Load ignores case, so callers of the path overloads may not match it.
        private readonly Dictionary<string, int> _idsByResourcesPath = new(StringComparer.OrdinalIgnoreCase);

        internal PrefabRegistryLookup(ElympicsPrefabRegistry registry)
        {
            _entries = registry.Entries;
            for (var id = 0; id < _entries.Count; id++)
            {
                var entry = _entries[id];
                if (entry.prefab != null)
                    _idsByPrefab[entry.prefab] = id;
                if (!string.IsNullOrEmpty(entry.resourcesPath))
                    _idsByResourcesPath[entry.resourcesPath] = id;
            }
        }

        internal int GetId(GameObject prefab)
        {
            if (prefab == null)
                throw new ElympicsException("The prefab to instantiate is null.");
            if (_idsByPrefab.TryGetValue(prefab, out var id))
                return id;
            throw new ElympicsException($"Prefab {prefab.name} can't be instantiated by Elympics, because it isn't in the prefab registry. "
                + $"Fix: enable Spawnable on the {nameof(ElympicsBehaviour)} at the root of the prefab.");
        }

        internal int GetId(string pathInResources)
        {
            if (_idsByResourcesPath.TryGetValue(pathInResources, out var id))
                return id;
            throw new ElympicsException($"Prefab {pathInResources} can't be instantiated by Elympics. "
                + $"Fix: make sure the path is relative to a Resources folder and the prefab has an {nameof(ElympicsBehaviour)}.");
        }

        internal bool TryGetIdByResourcesPath(string pathInResources, out int id) => _idsByResourcesPath.TryGetValue(pathInResources, out id);

        internal GameObject GetPrefab(int id)
        {
            if (id >= 0 && id < _entries.Count && _entries[id].prefab != null)
                return _entries[id].prefab;
            throw new ElympicsException($"Received an unknown prefab ID {id} (the local prefab registry has {_entries.Count} entries). "
                + $"The server and client prefab registries differ. {RebuildFix}");
        }
    }
}
