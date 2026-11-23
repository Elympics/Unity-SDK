#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using Elympics.Core.Logger;
using Elympics.Editor;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace Elympics
{
    /// <summary>Keeps <see cref="ElympicsPrefabRegistry"/> in sync with the project's networked prefabs.</summary>
    /// <remarks>
    /// A prefab is registered if its root <see cref="ElympicsBehaviour"/> is spawnable, or if it is in a player Resources folder
    /// and contains an <see cref="ElympicsBehaviour"/>.
    /// </remarks>
    [InitializeOnLoad]
    internal static class PrefabRegistryCollector
    {
        /// <summary>Bump whenever the entry rule or the hash recipe changes, so existing registries get rescanned.</summary>
        internal const int CollectorVersion = 3;
        /// <summary>The SDK's own Resources/Elympics.prefab, which games never spawn.</summary>
        internal const string SdkPrefabGuid = "f96262bc694c229408688203398b88ed";
        internal const string RegistryAssetPath = ElympicsConfig.ElympicsResourcesPath + "/ElympicsPrefabRegistry.asset";

        private const string ResourcesFolder = "Resources";
        private const string EditorFolder = "Editor";
        private const string PrefabExtension = ".prefab";
        private const string PendingPathsKey = "Elympics.PrefabRegistry.PendingPaths";
        internal const string ScannedVersionKey = "Elympics.PrefabRegistry.ScannedVersion";

        private static bool isUpdateScheduled;
        private static string? elympicsBehaviourScriptPath;

        static PrefabRegistryCollector()
        {
            if (PlayModeInstance.IsVirtualPlayer)
                return;
            EditorApplication.playModeStateChanged += RunScheduledUpdateBeforePlayMode;
            if (!string.IsNullOrEmpty(SessionState.GetString(PendingPathsKey, string.Empty)) || IsFullRescanNeeded())
                ScheduleUpdate();
        }

        /// <summary>Rescans every prefab in the project and saves the registry if it changed.</summary>
        /// <returns>True if the registry asset was written.</returns>
        internal static bool RescanAll()
        {
            SessionState.EraseString(PendingPathsKey);
            SessionState.SetInt(ScannedVersionKey, CollectorVersion);
            var entries = new List<ElympicsPrefabRegistry.Entry>();
            foreach (var guid in AssetDatabase.FindAssets("t:Prefab"))
                if (TryCreateEntry(AssetDatabase.GUIDToAssetPath(guid), guid, out var entry))
                    entries.Add(entry);
            return SaveIfChanged(entries);
        }

        /// <summary>Re-evaluates the given prefab paths, drops entries whose prefabs are gone, and saves the registry if it changed.</summary>
        /// <returns>True if the registry asset was written.</returns>
        internal static bool Update(IEnumerable<string> changedPaths)
        {
            var registry = LoadRegistry();
            var entriesByGuid = new Dictionary<string, ElympicsPrefabRegistry.Entry>(StringComparer.Ordinal);
            if (registry != null)
                foreach (var entry in registry.Entries)
                    if (entry.prefab != null && !string.IsNullOrEmpty(AssetDatabase.GUIDToAssetPath(entry.guid)))
                        entriesByGuid[entry.guid] = entry;

            foreach (var path in changedPaths)
            {
                if (!IsPrefabPath(path))
                    continue;
                var guid = AssetDatabase.AssetPathToGUID(path, AssetPathToGUIDOptions.OnlyExistingAssets);
                if (string.IsNullOrEmpty(guid))
                    continue;
                if (TryCreateEntry(path, guid, out var entry))
                    entriesByGuid[guid] = entry;
                else
                    _ = entriesByGuid.Remove(guid);
            }
            return SaveIfChanged(entriesByGuid.Values);
        }

        /// <summary>True if <paramref name="assetPath"/> is in a Resources folder that is included in player builds.</summary>
        internal static bool IsInPlayerResources(string assetPath) => GetResourcesFolderIndex(SplitPath(assetPath)) >= 0;

        /// <summary>Finds the asset path of the prefab whose root is <paramref name="behaviour"/>, in the Project window or in Prefab Mode.</summary>
        internal static bool TryGetPrefabRootAssetPath(ElympicsBehaviour behaviour, out string prefabPath)
        {
            var gameObject = behaviour.gameObject;
            if (PrefabUtility.IsPartOfPrefabAsset(gameObject) && gameObject.transform.parent == null)
            {
                prefabPath = AssetDatabase.GetAssetPath(gameObject);
                return !string.IsNullOrEmpty(prefabPath);
            }
            var stage = PrefabStageUtility.GetPrefabStage(gameObject);
            if (stage != null && stage.prefabContentsRoot == gameObject)
            {
                prefabPath = stage.assetPath;
                return true;
            }
            prefabPath = string.Empty;
            return false;
        }

        internal static Hash128 ComputeHash(IEnumerable<string> orderedGuids)
        {
            var hash = default(Hash128);
            foreach (var guid in orderedGuids)
                hash.Append(guid);
            return hash;
        }

        [MenuItem(ElympicsEditorMenuPaths.RescanPrefabRegistry, priority = 7)]
        private static void RescanAllFromMenu()
        {
            var changed = RescanAll();
            var registry = LoadRegistry();
            ElympicsLogger.LogInfo($"Elympics prefab registry rescanned: {registry?.Entries.Count ?? 0} prefab(s), "
                + (changed ? "registry updated." : "no changes."));
        }

        private static bool IsFullRescanNeeded()
        {
            var registry = LoadRegistry();
            if (registry != null)
                return registry.CollectorVersion != CollectorVersion;
            // Without networked prefabs, no registry is written, so scan once per Editor session instead of on every code reload.
            return SessionState.GetInt(ScannedVersionKey, 0) != CollectorVersion;
        }

        private static void ScheduleUpdate()
        {
            if (isUpdateScheduled)
                return;
            isUpdateScheduled = true;
            EditorApplication.delayCall += RunScheduledUpdate;
        }

        // A background Editor runs no delayCall until its window is activated, so a match could start with a stale registry.
        private static void RunScheduledUpdateBeforePlayMode(PlayModeStateChange change)
        {
            if (change != PlayModeStateChange.ExitingEditMode || !isUpdateScheduled)
                return;
            EditorApplication.delayCall -= RunScheduledUpdate;
            RunScheduledUpdate();
        }

        private static void RunScheduledUpdate()
        {
            isUpdateScheduled = false;
            try
            {
                if (IsFullRescanNeeded())
                    _ = RescanAll();
                else
                    _ = Update(TakePendingPaths());
            }
            catch (Exception e)
            {
                ElympicsLogger.LogException(e);
            }
        }

        private static void AddPendingPaths(IEnumerable<string> paths)
        {
            var pending = new HashSet<string>(ReadPendingPaths(), StringComparer.Ordinal);
            var added = false;
            foreach (var path in paths)
                if (IsPrefabPath(path))
                    added |= pending.Add(path);
            if (!added)
                return;
            // SessionState survives the domain reload that may come before delayCall runs.
            SessionState.SetString(PendingPathsKey, string.Join("\n", pending));
            ScheduleUpdate();
        }

        private static string[] TakePendingPaths()
        {
            var paths = ReadPendingPaths();
            SessionState.EraseString(PendingPathsKey);
            return paths;
        }

        private static string[] ReadPendingPaths() =>
            SessionState.GetString(PendingPathsKey, string.Empty).Split('\n', StringSplitOptions.RemoveEmptyEntries);

        internal static bool TryCreateEntry(string path, string guid, out ElympicsPrefabRegistry.Entry entry)
        {
            entry = default;
            if (guid == SdkPrefabGuid || !IsPrefabPath(path) || !DependsOnElympicsBehaviour(path))
                return false;
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            if (prefab == null)
                return false;

            var inResources = IsInPlayerResources(path);
            var isRegistered = inResources
                ? prefab.GetComponentInChildren<ElympicsBehaviour>(true) != null
                : prefab.TryGetComponent<ElympicsBehaviour>(out var rootBehaviour) && rootBehaviour.spawnable;
            if (!isRegistered)
                return false;
            entry = new ElympicsPrefabRegistry.Entry(guid, prefab);
            return true;
        }

        private static bool DependsOnElympicsBehaviour(string prefabPath)
        {
            var scriptPath = elympicsBehaviourScriptPath ??= FindElympicsBehaviourScriptPath();
            return scriptPath.Length == 0 || Array.IndexOf(AssetDatabase.GetDependencies(prefabPath, true), scriptPath) >= 0;
        }

        private static string FindElympicsBehaviourScriptPath()
        {
            foreach (var guid in AssetDatabase.FindAssets($"t:{nameof(MonoScript)} {nameof(ElympicsBehaviour)}"))
            {
                var path = AssetDatabase.GUIDToAssetPath(guid);
                if (AssetDatabase.LoadAssetAtPath<MonoScript>(path)?.GetClass() == typeof(ElympicsBehaviour))
                    return path;
            }
            return string.Empty;
        }

        private static bool SaveIfChanged(IEnumerable<ElympicsPrefabRegistry.Entry> entries)
        {
            var sorted = entries.OrderBy(entry => entry.guid, StringComparer.Ordinal).ToArray();
            var hash = ComputeHash(sorted.Select(entry => entry.guid));
            if (FindIdCollision(sorted) is { } collision)
                ElympicsLogger.LogError(collision);
            var registry = LoadRegistry();
            if (registry == null)
            {
                if (sorted.Length == 0)
                    return false;
                ElympicsTools.EnsureElympicsResourcesDirectoryExists();
                registry = ScriptableObject.CreateInstance<ElympicsPrefabRegistry>();
                registry.SetContents(sorted, hash, CollectorVersion);
                AssetDatabase.CreateAsset(registry, RegistryAssetPath);
                return true;
            }
            if (registry.Hash == hash && registry.CollectorVersion == CollectorVersion && registry.Entries.SequenceEqual(sorted, EntryComparer.Instance))
                return false;
            registry.SetContents(sorted, hash, CollectorVersion);
            EditorUtility.SetDirty(registry);
            AssetDatabase.SaveAssetIfDirty(registry);
            return true;
        }

        /// <returns>An error message if two entries get the same prefab ID, otherwise null.</returns>
        internal static string? FindIdCollision(IEnumerable<ElympicsPrefabRegistry.Entry> entries)
        {
            var pathsById = new Dictionary<int, string>();
            foreach (var entry in entries)
            {
                var id = ElympicsPrefabRegistry.ComputeId(entry.guid);
                var path = AssetDatabase.GUIDToAssetPath(entry.guid);
                if (pathsById.TryGetValue(id, out var otherPath))
                    return PrefabRegistryLookup.CreateIdCollisionMessage(otherPath, path, id);
                pathsById.Add(id, path);
            }
            return null;
        }

        internal static ElympicsPrefabRegistry? LoadRegistry() => AssetDatabase.LoadAssetAtPath<ElympicsPrefabRegistry>(RegistryAssetPath);

        private static bool IsPrefabPath(string path) => path.EndsWith(PrefabExtension, StringComparison.OrdinalIgnoreCase);

        private static string[] SplitPath(string assetPath) => assetPath.Replace('\\', '/').Split('/');

        /// <returns>The index of the innermost Resources folder among <paramref name="segments"/>, or -1 if there is none, it is
        /// inside an Editor folder, or the path isn't under Assets or Packages.</returns>
        private static int GetResourcesFolderIndex(string[] segments)
        {
            if (segments.Length < 2 || (segments[0] != "Assets" && segments[0] != "Packages"))
                return -1;
            var resourcesIndex = Array.LastIndexOf(segments, ResourcesFolder, segments.Length - 2);
            if (resourcesIndex < 0)
                return -1;
            var editorIndex = Array.IndexOf(segments, EditorFolder, 0, resourcesIndex);
            return editorIndex < 0 ? resourcesIndex : -1;
        }

        private sealed class EntryComparer : IEqualityComparer<ElympicsPrefabRegistry.Entry>
        {
            public static readonly EntryComparer Instance = new();

            public bool Equals(ElympicsPrefabRegistry.Entry x, ElympicsPrefabRegistry.Entry y) =>
                x.guid == y.guid && x.prefab == y.prefab;

            public int GetHashCode(ElympicsPrefabRegistry.Entry entry) => entry.guid.GetHashCode();
        }

        internal sealed class Postprocessor : AssetPostprocessor
        {
            private static void OnPostprocessAllAssets(string[] importedAssets, string[] deletedAssets, string[] movedAssets, string[] movedFromAssetPaths)
            {
                if (PlayModeInstance.IsVirtualPlayer)
                    return;
                OnAssetsChanged(importedAssets, deletedAssets, movedAssets, movedFromAssetPaths);
            }
        }

        internal static void OnAssetsChanged(string[] importedAssets, string[] deletedAssets, string[] movedAssets, string[] movedFromAssetPaths)
        {
            // Rebuilding a deleted registry from the changed prefabs alone would drop every other prefab.
            if (deletedAssets.Contains(RegistryAssetPath, StringComparer.OrdinalIgnoreCase)
                || movedFromAssetPaths.Contains(RegistryAssetPath, StringComparer.OrdinalIgnoreCase))
            {
                SessionState.EraseInt(ScannedVersionKey);
                SessionState.EraseString(PendingPathsKey);
                ScheduleUpdate();
                return;
            }
            AddPendingPaths(importedAssets.Concat(deletedAssets).Concat(movedAssets).Concat(movedFromAssetPaths));
        }
    }
}
