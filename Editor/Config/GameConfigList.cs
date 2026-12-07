#nullable enable

using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace Elympics.Editor.Config
{
    /// <summary>Edits <see cref="ElympicsConfig.availableGames"/> for the Elympics page of Project Settings.</summary>
    internal static class GameConfigList
    {
        public const string DefaultGameConfigFileName = "ElympicsGameConfig.asset";

        /// <summary>Moves the game to index 0, which is what makes it the active one.</summary>
        public static void MakeActive(ElympicsConfig config, int index)
        {
            Undo.RecordObject(config, "Set active Elympics game");
            config.SwitchGame(index);
            SaveConfig(config);
        }

        /// <summary>Takes the game out of the list. Its asset stays in the project.</summary>
        public static void Remove(ElympicsConfig config, ElympicsGameConfig gameConfig)
        {
            if (!config.availableGames.Contains(gameConfig))
                return;
            Undo.RecordObject(config, "Remove Elympics game config");
            _ = config.availableGames.Remove(gameConfig);
            SaveConfig(config);
        }

        /// <summary>Creates a game config asset at <paramref name="assetPath"/> and appends it to the list.</summary>
        public static ElympicsGameConfig CreateGameConfig(ElympicsConfig config, string assetPath)
        {
            var gameConfig = ScriptableObject.CreateInstance<ElympicsGameConfig>();
            AssetDatabase.CreateAsset(gameConfig, assetPath);
            AssetDatabase.SaveAssets();
            _ = Append(config, gameConfig);
            return gameConfig;
        }

        /// <returns>How many of <paramref name="gameConfigs"/> were added; the ones already in the list are skipped.</returns>
        public static int Import(ElympicsConfig config, IEnumerable<ElympicsGameConfig?> gameConfigs)
        {
            var added = 0;
            foreach (var gameConfig in gameConfigs)
                if (gameConfig != null && Append(config, gameConfig))
                    added++;
            return added;
        }

        public static IEnumerable<ElympicsGameConfig?> LoadProjectGameConfigs()
        {
            foreach (var guid in GameConfigAssets.FindGuids())
                yield return AssetDatabase.LoadAssetAtPath<ElympicsGameConfig>(AssetDatabase.GUIDToAssetPath(guid));
        }

        private static bool Append(ElympicsConfig config, ElympicsGameConfig gameConfig)
        {
            if (config.availableGames.Contains(gameConfig))
                return false;
            Undo.RecordObject(config, "Add Elympics game config");
            config.availableGames.Add(gameConfig);
            SaveConfig(config);
            return true;
        }

        private static void SaveConfig(ElympicsConfig config)
        {
            EditorUtility.SetDirty(config);
            if (EditorUtility.IsPersistent(config))
                AssetDatabase.SaveAssetIfDirty(config);
        }
    }
}
