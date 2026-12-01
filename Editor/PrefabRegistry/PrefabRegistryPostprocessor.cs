#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;

namespace Elympics
{
    /// <summary>Queues prefab changes for <see cref="PrefabRegistryCollector"/>.</summary>
    internal sealed class PrefabRegistryPostprocessor : AssetPostprocessor
    {
        private static void OnPostprocessAllAssets(string[] importedAssets, string[] deletedAssets, string[] movedAssets, string[] movedFromAssetPaths)
        {
            if (PlayModeInstance.IsVirtualPlayer)
                return;
            OnAssetsChanged(importedAssets, deletedAssets, movedAssets, movedFromAssetPaths);
        }

        internal static void OnAssetsChanged(string[] importedAssets, string[] deletedAssets, string[] movedAssets, string[] movedFromAssetPaths)
        {
            PrefabRegistryCollector.AddMovedOutOfResourcesPaths(FindPathsMovedOutOfResources(movedAssets, movedFromAssetPaths));
            // Rebuilding a deleted registry from the changed prefabs alone would drop every other prefab.
            if (deletedAssets.Contains(PrefabRegistryCollector.RegistryAssetPath, StringComparer.OrdinalIgnoreCase)
                || movedFromAssetPaths.Contains(PrefabRegistryCollector.RegistryAssetPath, StringComparer.OrdinalIgnoreCase))
            {
                SessionState.EraseInt(PrefabRegistryCollector.ScannedVersionKey);
                SessionState.EraseString(PrefabRegistryCollector.PendingPathsKey);
                PrefabRegistryCollector.ScheduleUpdate();
                return;
            }
            PrefabRegistryCollector.AddPendingPaths(importedAssets.Concat(deletedAssets).Concat(movedAssets).Concat(movedFromAssetPaths));
        }

        private static IEnumerable<string> FindPathsMovedOutOfResources(string[] movedAssets, string[] movedFromAssetPaths)
        {
            for (var i = 0; i < movedAssets.Length && i < movedFromAssetPaths.Length; i++)
                if (PrefabRegistryCollector.IsInPlayerResources(movedFromAssetPaths[i]) && !PrefabRegistryCollector.IsInPlayerResources(movedAssets[i]))
                    yield return movedAssets[i];
        }
    }
}
