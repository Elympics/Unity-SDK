using System;
using System.Collections.Generic;
using System.Linq;
using Elympics.Core.Logger;
using JetBrains.Annotations;
using UnityEngine;
using UnityEngine.Serialization;
#if UNITY_EDITOR
using UnityEditor;
#endif

#nullable enable

namespace Elympics
{
    [CreateAssetMenu(fileName = "ElympicsConfig", menuName = "Elympics/Config")]
    public class ElympicsConfig : ScriptableObject, ISerializationCallbackReceiver
    {
        public const string ElympicsResourcesPath = "Assets/Resources/Elympics";
        internal const string PathInResourcesDefault = "Elympics/ElympicsConfig";
        public static string PathInResources { get; internal set; } = PathInResourcesDefault;

        [SerializeField] internal ElympicsEnvironment environment = ElympicsEnvironment.Production;
        [SerializeField] internal string customApiEndpoint = "";
        [SerializeField] internal string customAuthEndpoint = "";
        [SerializeField] internal string customLobbyEndpoint = "";
        [FormerlySerializedAs("elympicsGameServersEndpoint")]
        [SerializeField] internal string customGameServersEndpoint = "";

        // Before 0.31.0 every service was <web endpoint>/v2/<service>. Non-empty only in an asset that hasn't been migrated yet.
        [SerializeField, HideInInspector] internal string elympicsWebEndpoint = "";

        internal const string LegacyProductionWebEndpoint = "https://api.elympics.cc";
        internal const string LegacyStagingWebEndpoint = "https://api-stg.elympics.cc";

        [NonSerialized] private string? _legacyEndpointsMigration;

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

        [PublicAPI]
        public ElympicsEnvironment Environment => environment;

        /// <summary>The endpoints configured for <see cref="Environment"/>, without the runtime parameter overrides.</summary>
        internal ElympicsEndpoints Endpoints => ElympicsEndpoints.GetPreset(environment)
            ?? new ElympicsEndpoints(customApiEndpoint, customAuthEndpoint, customLobbyEndpoint, customGameServersEndpoint, null, true);

        internal string ElympicsApiEndpoint => GetValueOrConfigured(ApplicationParameters.Parameters.ApiEndpoint, Endpoints.Api);

        internal string ElympicsAuthEndpoint => GetValueOrConfigured(ApplicationParameters.Parameters.AuthEndpoint, Endpoints.Auth);

        internal string ElympicsLobbyEndpoint => GetValueOrConfigured(ApplicationParameters.Parameters.LobbyEndpoint, Endpoints.Lobby);

        internal string ElympicsGameServersEndpoint => ApplicationParameters.Parameters.GameServersEndpoint.GetValue(new UriBuilder(Endpoints.GameServers).Uri)
            .GetAbsoluteOrRelativeString();

        internal string ElympicsAvailableRegionsUrl => ElympicsApiEndpoint.AppendPathSegments(ElympicsApiModels.ApiModels.Regions.Routes.AllRegionsRouteUnityFormat).ToString();
        internal string GameAvailableRegionsUrl(string gameId) =>
            ElympicsApiEndpoint.AppendPathSegments(string.Format(ElympicsApiModels.ApiModels.Regions.Routes.RegionForGameIdRoute, gameId)).ToString();

        private static string GetValueOrConfigured(Parameter<Uri> parameter, string configured) =>
            parameter.GetValue() is { } value ? value.GetAbsoluteOrRelativeString() : configured;

        /// <returns>The <paramref name="serviceName"/> endpoint of <see cref="Environment"/>: <c>api</c>, <c>auth</c> or <c>lobby</c>.</returns>
        [PublicAPI]
        [Obsolete("Elympics services no longer share one web endpoint with /v2/<service> paths. Each environment has its own api, auth and lobby endpoints.")]
        public Uri GetV2Endpoint(string serviceName) => new(serviceName switch
        {
            "api" => Endpoints.Api,
            "auth" => Endpoints.Auth,
            "lobby" => Endpoints.Lobby,
            _ => throw new ArgumentException($"Unknown Elympics service \"{serviceName}\". Known services: api, auth, lobby.", nameof(serviceName)),
        }, UriKind.RelativeOrAbsolute);

        void ISerializationCallbackReceiver.OnBeforeSerialize() { }

        // Runs in players too, so a build made from an asset that wasn't migrated still uses the new endpoints.
        void ISerializationCallbackReceiver.OnAfterDeserialize() => _legacyEndpointsMigration ??= MigrateLegacyEndpoints();

        /// <summary>Moves a pre-0.31.0 web endpoint to an environment: the old production and staging hosts to their presets, anything else to custom <c>/v2/&lt;service&gt;</c> endpoints.</summary>
        /// <returns>What changed, or null if there was nothing to migrate.</returns>
        internal string? MigrateLegacyEndpoints()
        {
            if (string.IsNullOrWhiteSpace(elympicsWebEndpoint))
                return null;

            var web = elympicsWebEndpoint.Trim().TrimEnd('/');
            var gameServers = customGameServersEndpoint;
            if (string.Equals(web, LegacyProductionWebEndpoint, StringComparison.OrdinalIgnoreCase))
                environment = ElympicsEnvironment.Production;
            else if (string.Equals(web, LegacyStagingWebEndpoint, StringComparison.OrdinalIgnoreCase))
                environment = ElympicsEnvironment.Staging;
            else
                environment = ElympicsEnvironment.Custom;

            if (environment == ElympicsEnvironment.Custom)
            {
                customApiEndpoint = web + "/v2/api";
                customAuthEndpoint = web + "/v2/auth";
                customLobbyEndpoint = web + "/v2/lobby";
            }
            else
                customGameServersEndpoint = "";
            elympicsWebEndpoint = "";

            var endpoints = Endpoints;
            return $"Moved the ElympicsConfig endpoints (web \"{web}\", game servers \"{gameServers}\") to the {environment} environment: "
                + $"api {endpoints.Api}, auth {endpoints.Auth}, lobby {endpoints.Lobby}, game servers {endpoints.GameServers}.";
        }

#if UNITY_EDITOR
        private void OnEnable()
        {
            if (_legacyEndpointsMigration is not { } migration)
                return;
            _legacyEndpointsMigration = null;
            ElympicsLogger.LogWarning(migration);
            // Assets can't be saved while they're being loaded. A batch-mode Editor that quits first migrates again on its next load.
            EditorApplication.delayCall += () =>
            {
                if (this == null || !EditorUtility.IsPersistent(this))
                    return;
                EditorUtility.SetDirty(this);
                AssetDatabase.SaveAssetIfDirty(this);
            };
        }
#endif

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

        internal static void UpdateLoggerState(ElympicsGameConfig gameConfig)
        {
            var gameId = Guid.TryParse(gameConfig.GameId, out var parsedId) ? parsedId : Guid.NewGuid();
            ElympicsLogger.State.SetGame(gameId, gameConfig.GameVersion);
            ElympicsLogger.State.SetGameName(gameConfig.GameName);
            if (gameConfig.UseWeb)
                ElympicsLogger.State.SetWebRtc();
            else
                ElympicsLogger.State.SetTcpUdp();
        }

#if UNITY_EDITOR

        #region EditorPrefs

        private const string UsernameKey = "Username";
        private const string PasswordKey = "Password";
        private const string RefreshTokenKey = "RefreshToken";
        private const string AuthTokenKey = "AuthToken";
        private const string AuthTokenExpKey = "AuthTokenExp";
        private const string IsLoginKey = "IsLogin";


        public static string Username
        {
            get => EditorPrefs.GetString(UsernameKey);
            set => EditorPrefs.SetString(UsernameKey, value);
        }

        public static string Password
        {
            get => EditorPrefs.GetString(PasswordKey);
            set => EditorPrefs.SetString(PasswordKey, value);
        }

        public static string RefreshToken
        {
            get => EditorPrefs.GetString(RefreshTokenKey);
            set => EditorPrefs.SetString(RefreshTokenKey, value);
        }

        public static string AuthToken
        {
            get => EditorPrefs.GetString(AuthTokenKey);
            set => EditorPrefs.SetString(AuthTokenKey, value);
        }

        public static string AuthTokenExp
        {
            get => EditorPrefs.GetString(AuthTokenExpKey);
            set => EditorPrefs.SetString(AuthTokenExpKey, value);
        }

        public static bool IsLogin
        {
            get => EditorPrefs.GetBool(IsLoginKey);
            set => EditorPrefs.SetBool(IsLoginKey, value);
        }

        #endregion

#endif
    }
}
