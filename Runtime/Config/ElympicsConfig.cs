using System;
using System.Collections.Generic;
using System.Linq;
using Elympics.Core.Logger;
using UnityEngine;
#if UNITY_EDITOR
using UnityEditor;
#endif

#nullable enable

namespace Elympics
{
    [CreateAssetMenu(fileName = "ElympicsConfig", menuName = "Elympics/Config")]
    public class ElympicsConfig : ScriptableObject
    {
        public const string ElympicsResourcesPath = "Assets/Resources/Elympics";
        internal const string PathInResourcesDefault = "Elympics/ElympicsConfig";
        public static string PathInResources { get; internal set; } = PathInResourcesDefault;

        [SerializeField] internal List<ElympicsGameConfig> availableGames = new();

        [Tooltip("Scene the match launcher returns to after a match. Must be in Build Settings.")]
        [SerializeField] internal string bootScene = "";
#if UNITY_EDITOR
        [SerializeField] internal SceneAsset? bootSceneAsset;
#endif

        private static string sdkVersion = "";

        internal static string SdkVersion
        {
            get
            {
                if (string.IsNullOrEmpty(sdkVersion))
                    UpdateSdkVersion();
                return sdkVersion;
            }
        }

#if UNITY_EDITOR
        [InitializeOnLoadMethod]
#endif
        private static void UpdateSdkVersion() => sdkVersion = ElympicsVersionRetriever.GetVersionStringFromAssembly();

        public IReadOnlyList<ElympicsGameConfig> AvailableGames => availableGames;

        /// <summary>Path of the scene the match launcher returns to after a match.</summary>
        public string BootScene => bootScene;

        public event Action? CurrentGameSwitched;

        public static ElympicsConfig? Load() => Resources.Load<ElympicsConfig>(PathInResources);

        public static ElympicsGameConfig? LoadCurrentElympicsGameConfig()
        {
            var elympicsConfig = Resources.Load<ElympicsConfig>(PathInResources);
            if (elympicsConfig)
                return elympicsConfig.GetCurrentGameConfig();
            throw new ElympicsException($"Couldn't load ElympicsConfig from {PathInResources}");
        }

        public ElympicsGameConfig? GetCurrentGameConfig()
        {
            var gameConfig = availableGames.FirstOrDefault(gameConfig => gameConfig != null);
            if (gameConfig != null)
                UpdateLoggerState(gameConfig);
            return gameConfig;
        }

        public void SwitchGame(int game)
        {
            ValidateGameIndex(game);

            var activeGame = availableGames[game];
            availableGames.RemoveAt(game);
            availableGames.Insert(0, activeGame);
            UpdateLoggerState(activeGame);
            CurrentGameSwitched?.Invoke();
        }

        private void ValidateGameIndex(int game)
        {
            if (availableGames.Count == 0)
                throw ElympicsLogger.LogExceptionAndReturn(new InvalidOperationException(
                    $"No game configs have been configured in {nameof(ElympicsConfig)}"));
            if (game < 0 || game >= availableGames.Count)
                throw ElympicsLogger.LogExceptionAndReturn(new ArgumentOutOfRangeException(nameof(game)));
        }

#if UNITY_EDITOR
        /// <summary>Re-derives <see cref="BootScene"/> from the scene asset, whose path goes stale after a move or rename.</summary>
        internal void RefreshBootScene()
        {
            if (bootSceneAsset == null)
                return;
            var path = AssetDatabase.GetAssetOrScenePath(bootSceneAsset);
            if (path == bootScene)
                return;
            bootScene = path;
            EditorUtility.SetDirty(this);
        }
#endif

        internal static void UpdateLoggerState(ElympicsGameConfig gameConfig)
        {
            var gameId = Guid.TryParse(gameConfig.GameId, out var parsedId) ? parsedId : Guid.NewGuid();
            ElympicsLogger.State.SetGame(gameId, gameConfig.GameVersion);
            ElympicsLogger.State.SetGameName(gameConfig.GameName);
            ElympicsLogger.State.SetWebRtc();
        }
    }
}
