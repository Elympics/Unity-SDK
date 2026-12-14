#nullable enable

using System.Linq;
using Unity.Pipeline.Commands;
using UnityEditor;

namespace Elympics.Editor.UnityCli
{
    public static class ElympicsPrefabRegistryCliCommands
    {
        [CliCommand(ElympicsCliNames.Group, "rescan_prefab_registry",
            "Rescan the project for networked prefabs (Instantiable, or in Resources with an ElympicsBehaviour) and save the prefab registry "
            + "if it changed. Builds do this too. Lists the registered prefabs and the registry hash.",
            Tags = new[] { "elympics/build" })]
        public static object RescanPrefabRegistry() => CliRun.Run(() =>
        {
            var changed = PrefabRegistryCollector.RescanAll(out var registry);
            return new
            {
                status = "ok",
                changed,
                assetPath = registry != null ? PrefabRegistryCollector.RegistryAssetPath : null,
                hash = registry != null ? registry.Hash.ToString() : default(UnityEngine.Hash128).ToString(),
                prefabs = registry == null
                    ? System.Array.Empty<object>()
                    : registry.Entries.Select(entry => (object)new
                    {
                        id = ElympicsPrefabRegistry.ComputeId(entry.guid),
                        path = AssetDatabase.GUIDToAssetPath(entry.guid),
                    }).ToArray(),
            };
        });
    }
}
