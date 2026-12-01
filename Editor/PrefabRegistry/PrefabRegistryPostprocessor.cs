#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using Elympics.Core.Logger;
using UnityEditor;
using UnityEngine;

namespace Elympics
{
    /// <summary>Queues prefab changes for <see cref="PrefabRegistryCollector"/> and keeps prefabs moved out of Resources registered.</summary>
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

            var movedOutOfResources = FindPrefabsMovedOutOfResources(movedAssets, movedFromAssetPaths);
            if (movedOutOfResources.Length > 0)
                EditorApplication.delayCall += () => KeepMovedPrefabsRegistered(movedOutOfResources);
        }

        /// <summary>Enables Instantiable on the root of each prefab, so that moving it out of Resources doesn't unregister it.</summary>
        internal static void KeepMovedPrefabsRegistered(IEnumerable<string> prefabPaths)
        {
            foreach (var path in prefabPaths)
            {
                var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                if (prefab == null)
                    continue;
                if (!prefab.TryGetComponent<ElympicsBehaviour>(out var rootBehaviour))
                {
                    if (prefab.GetComponentInChildren<ElympicsBehaviour>(true) != null)
                        ElympicsLogger.LogWarning($"Prefab {path} was moved out of Resources and is no longer in the prefab registry, because only a child has an "
                            + $"{nameof(ElympicsBehaviour)}. Fix: add an {nameof(ElympicsBehaviour)} to the root of the prefab and enable Instantiable.");
                    continue;
                }
                var serializedBehaviour = new SerializedObject(rootBehaviour);
                var instantiable = serializedBehaviour.FindProperty(nameof(ElympicsBehaviour.instantiable));
                if (instantiable.boolValue)
                    continue;
                instantiable.boolValue = true;
                _ = serializedBehaviour.ApplyModifiedPropertiesWithoutUndo();
                AssetDatabase.SaveAssetIfDirty(prefab);
                ElympicsLogger.LogInfo($"Prefab {path} was moved out of Resources, so Instantiable was enabled on it to keep it in the prefab registry.");
            }
        }

        internal static string[] FindPrefabsMovedOutOfResources(string[] movedAssets, string[] movedFromAssetPaths)
        {
            var result = new List<string>();
            for (var i = 0; i < movedAssets.Length && i < movedFromAssetPaths.Length; i++)
            {
                if (PrefabRegistryCollector.IsPrefabPath(movedAssets[i])
                    && PrefabRegistryCollector.IsInPlayerResources(movedFromAssetPaths[i])
                    && !PrefabRegistryCollector.IsInPlayerResources(movedAssets[i]))
                    result.Add(movedAssets[i]);
            }
            return result.ToArray();
        }
    }
}
