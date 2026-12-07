#nullable enable

using System;
using System.Linq;
using UnityEditor;

namespace Elympics.Editor.Config
{
    /// <summary>Keeps <see cref="ElympicsGameConfig.GameplayScene"/> and <see cref="ElympicsConfig.BootScene"/> in step with scene assets that are moved, renamed or reimported.</summary>
    internal class GameplayScenePathPostprocessor : AssetPostprocessor
    {
#pragma warning disable IDE0060
        private static void OnPostprocessAllAssets(string[] importedAssets, string[] deletedAssets, string[] movedAssets, string[] movedFromAssetPaths)
#pragma warning restore IDE0060
        {
            if (!importedAssets.Any(IsScene) && !movedAssets.Any(IsScene))
                return;
            foreach (var guid in GameConfigAssets.FindGuids())
            {
                AssetDatabase.LoadAssetAtPath<ElympicsGameConfig>(AssetDatabase.GUIDToAssetPath(guid))?.RefreshGameplayScene();
            }
            ElympicsConfig.Load()?.RefreshBootScene();
        }

        private static bool IsScene(string path) => path.EndsWith(".unity", StringComparison.OrdinalIgnoreCase);
    }
}
