#nullable enable

using System.Linq;
using Unity.Pipeline.Commands;
using UnityEditor;

namespace Elympics.Editor.UnityCli
{
    public static class ElympicsPrefabRegistryCliCommands
    {
        [CliCommand("elympics_rescan_prefab_registry",
            "Rescan the project for networked prefabs (Spawnable, or in Resources with an ElympicsBehaviour) and save the prefab registry "
            + "if it changed. Builds do this too. Lists the registered prefabs and the registry hash.",
            Tags = new[] { "elympics/build" })]
        public static object RescanPrefabRegistry() => CliRun.Run(() =>
        {
            var changed = PrefabRegistryCollector.RescanAll();
            var registry = AssetDatabase.LoadAssetAtPath<ElympicsPrefabRegistry>(PrefabRegistryCollector.RegistryAssetPath);
            return new
            {
                status = "ok",
                changed,
                assetPath = registry != null ? PrefabRegistryCollector.RegistryAssetPath : null,
                hash = registry != null ? registry.Hash.ToString() : default(UnityEngine.Hash128).ToString(),
                prefabs = registry == null
                    ? new object[0]
                    : registry.Entries.Select((entry, id) => (object)new
                    {
                        id,
                        path = AssetDatabase.GUIDToAssetPath(entry.guid),
                        resourcesPath = entry.resourcesPath.Length > 0 ? entry.resourcesPath : null,
                    }).ToArray(),
            };
        });
    }
}
