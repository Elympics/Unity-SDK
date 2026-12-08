using System;
using System.Collections.Generic;
using System.Linq;
using Elympics.Core.Logger;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine.SceneManagement;

namespace Elympics
{
    /// <summary>
    /// Editor-only static class responsible for auto-assigning NetworkIds to scene objects.
    /// Auto-assigned IDs use range [0, DefaultSceneObjectsReserved).
    /// Manual IDs use range [ManualIdMin, ManualIdMax] and are validated in ElympicsBehaviourEditor.
    /// Validates all scene behaviours on play mode entry and scene save.
    /// </summary>
    internal static class SceneNetworkIdAssigner
    {
        // Paths of open scenes whose IDs were reassigned since their last save. In SessionState, because a domain reload keeps the scene open and dirty.
        internal const string UnsavedIdScenesKey = "Elympics.NetworkIds.UnsavedScenes";

        private static int? TryGetPredefinedIdFor(ElympicsBehaviour behaviour) =>
            behaviour.TryGetComponent<ElympicsUnityPhysicsSimulator>(out _)
                ? NetworkIdConstants.PhysicsSimulatorNetworkId
                : behaviour.TryGetComponent<ServerLogBehaviour>(out _)
                    ? NetworkIdConstants.ServerLogNetworkId
                    : null;

        internal static bool IsPredefinedBehaviour(ElympicsBehaviour behaviour) => TryGetPredefinedIdFor(behaviour) is not null;

        [InitializeOnLoadMethod]
        private static void RegisterValidationCallbacks()
        {
            EditorApplication.playModeStateChanged += OnPlayModeStateChanged;
            EditorSceneManager.sceneSaving += OnSceneSaving;
            EditorSceneManager.sceneSaved += OnSceneSaved;
            EditorSceneManager.sceneOpened += OnSceneOpened;
            EditorSceneManager.sceneClosed += OnSceneClosed;
        }

        private static void OnPlayModeStateChanged(PlayModeStateChange state)
        {
            if (state == PlayModeStateChange.ExitingEditMode)
                ResetAllIds(SceneManager.GetActiveScene());
        }

        // Assigned before the write, so one save stores them.
        private static void OnSceneSaving(Scene scene, string path) => ResetAllIds(scene);

        private static void OnSceneSaved(Scene scene)
        {
            SetUnsavedIdChanges(scene.path, false);
            ResetAllIds(scene);
        }

        private static void OnSceneClosed(Scene scene) => SetUnsavedIdChanges(scene.path, false);

        private static void OnSceneOpened(Scene scene, OpenSceneMode mode)
        {
            if (mode == OpenSceneMode.AdditiveWithoutLoading)
                return;
            ResetAllIds(scene);
        }

        internal static void ResetAllIds(Scene scene)
        {
            var behaviours = SceneObjectsFinder.FindObjectsOfType<ElympicsBehaviour>(scene, true);
            var changed = false;
            foreach (var (behaviour, id) in ComputeIds(behaviours))
            {
                if (id >= NetworkIdConstants.DefaultSceneObjectsReserved)
                    ElympicsLogger.LogError($"Scene object NetworkId {id} exceeds reserved range "
                        + $"(max {NetworkIdConstants.DefaultSceneObjectsReserved - 1}). "
                        + "Consider increasing DefaultSceneObjectsReserved.");
                if (behaviour.NetworkId == id)
                    continue;
                Undo.RecordObject(behaviour, "Assign network ID");
                behaviour.NetworkId = id;
                PrefabUtility.RecordPrefabInstancePropertyModifications(behaviour);
                changed = true;
            }
            if (changed)
                SetUnsavedIdChanges(scene.path, true);
        }

        /// <summary>Whether this Editor session reassigned network IDs in <paramref name="scene"/> that its saved file doesn't have yet.</summary>
        internal static bool HasUnsavedIdChanges(Scene scene) =>
            scene.isDirty && ReadUnsavedIdScenes().Contains(scene.path);

        internal static void SetUnsavedIdChanges(string scenePath, bool unsaved)
        {
            if (string.IsNullOrEmpty(scenePath))
                return;
            var paths = ReadUnsavedIdScenes();
            if (unsaved ? !paths.Add(scenePath) : !paths.Remove(scenePath))
                return;
            if (paths.Count == 0)
                SessionState.EraseString(UnsavedIdScenesKey);
            else
                SessionState.SetString(UnsavedIdScenesKey, string.Join("\n", paths));
        }

        private static HashSet<string> ReadUnsavedIdScenes() =>
            SessionState.GetString(UnsavedIdScenesKey, string.Empty).Split('\n', StringSplitOptions.RemoveEmptyEntries).ToHashSet(StringComparer.Ordinal);

        /// <returns>The network IDs <see cref="ResetAllIds"/> would assign, without changing anything.</returns>
        internal static Dictionary<ElympicsBehaviour, int> ComputeIds(List<ElympicsBehaviour> behaviours)
        {
            var ids = new Dictionary<ElympicsBehaviour, int>();
            var autoBehaviours = new List<ElympicsBehaviour>();
            foreach (var behaviour in behaviours)
                if (TryGetPredefinedIdFor(behaviour) is { } predefinedId)
                    ids[behaviour] = predefinedId;
                else
                    autoBehaviours.Add(behaviour);

            HierarchicalSorting.Sort(autoBehaviours);
            var id = NetworkIdConstants.PredefinedBehaviourCount;
            foreach (var behaviour in autoBehaviours)
                ids[behaviour] = id++;
            return ids;
        }
    }
}
