#nullable enable

using System;

namespace Elympics
{
    /// <summary>Elympics cluster that the Editor and builds point at.</summary>
    public enum ElympicsEnvironment
    {
        Production = 0,
        Staging = 1,
        /// <summary>The custom endpoints set in the Editor preferences (Preferences > Elympics).</summary>
        Custom = 2,
    }

    /// <summary>
    /// Base URLs of the Elympics services in one cluster (the instance members), and the endpoints this process uses (the static members).
    /// Resolution per endpoint: test override, then <c>ELYMPICS_*</c> parameter, then (Editor only) the Editor preference, then Production.
    /// </summary>
    internal sealed class ElympicsEndpoints
    {
        internal const string EnvironmentPreferenceKey = "Elympics.Environment";
        internal const string CustomApiPreferenceKey = "Elympics.CustomApi";
        internal const string CustomLobbyPreferenceKey = "Elympics.CustomLobby";
        internal const string CustomGameServersPreferenceKey = "Elympics.CustomGameServers";
        internal const string CustomPlatformPreferenceKey = "Elympics.CustomPlatform";

        public static readonly ElympicsEndpoints Production = new(
            api: "https://api.elympics.ai",
            auth: "https://api.elympics.ai/auth",
            lobby: "https://lobby.elympics.ai",
            gameServers: "https://gs.elympics.ai",
            healthCheckRegion: "warsaw",
            servesFullEditorApi: false,
            platform: "https://api-demo.joyflick.com/api");

        public static readonly ElympicsEndpoints Staging = new(
            api: "https://api-server.stg.elympics.ai",
            auth: "https://api-server.stg.elympics.ai/auth",
            lobby: "https://lobby.stg.elympics.ai",
            gameServers: "https://gs.stg.elympics.ai",
            healthCheckRegion: "stg",
            servesFullEditorApi: true,
            platform: "https://joyflick-demo-backend.stg.elympics.ai/api");

        public string ApiUrl { get; }
        public string AuthUrl { get; }
        public string LobbyUrl { get; }

        /// <summary>Game servers are reached through <c>&lt;region&gt;-&lt;host&gt;</c>, so this host itself may serve nothing.</summary>
        public string GameServersUrl { get; }

        public string PlatformUrl { get; }

        /// <summary>Region whose game-servers host answers <c>/health</c>, or null to check the <see cref="GameServersUrl"/> host itself.</summary>
        public string? HealthCheckRegion { get; }

        /// <summary>
        /// False when the API serves only what a public client needs: login, token refresh, game versions, regions and client builds.
        /// Production's public API doesn't serve the account's game list, the game-servers endpoint lookup or usage statistics.
        /// </summary>
        public bool ServesFullEditorApi { get; }

        public ElympicsEndpoints(string api, string auth, string lobby, string gameServers, string? healthCheckRegion, bool servesFullEditorApi, string platform = "")
        {
            ApiUrl = api;
            AuthUrl = auth;
            LobbyUrl = lobby;
            GameServersUrl = gameServers;
            PlatformUrl = platform;
            HealthCheckRegion = healthCheckRegion;
            ServesFullEditorApi = servesFullEditorApi;
        }

        /// <returns>The endpoints of a preset environment, or null for <see cref="ElympicsEnvironment.Custom"/>.</returns>
        public static ElympicsEndpoints? GetPreset(ElympicsEnvironment environment) => environment switch
        {
            ElympicsEnvironment.Production => Production,
            ElympicsEnvironment.Staging => Staging,
            _ => null,
        };

        private static string? apiOverride;
        private static string? lobbyOverride;
        private static string? gameServersOverride;
        private static string? platformOverride;

#if UNITY_EDITOR
        /// <summary>Reads an Editor preference, or an empty string if it isn't set. Tests replace it to avoid touching the real preferences.</summary>
        internal static Func<string, string> ReadEditorPreference = static key => UnityEditor.EditorPrefs.GetString(key, "");
#endif

        /// <summary>Environment the Editor preference selects. Production outside the Editor.</summary>
        internal static ElympicsEnvironment CurrentEnvironment
        {
            get
            {
#if UNITY_EDITOR
                if (Enum.TryParse<ElympicsEnvironment>(ReadEditorPreference(EnvironmentPreferenceKey), out var environment) && Enum.IsDefined(typeof(ElympicsEnvironment), environment))
                    return environment;
#endif
                return ElympicsEnvironment.Production;
            }
        }

        internal static string Api => apiOverride
            ?? ApplicationParameters.Parameters.ApiEndpoint.GetValue()?.GetAbsoluteOrRelativeString()
            ?? GetPreferred(CustomApiPreferenceKey, static endpoints => endpoints.ApiUrl);

        internal static string Lobby => lobbyOverride
            ?? ApplicationParameters.Parameters.LobbyEndpoint.GetValue()?.GetAbsoluteOrRelativeString()
            ?? GetPreferred(CustomLobbyPreferenceKey, static endpoints => endpoints.LobbyUrl);

        /// <summary>An absolute URL; a bare host gets a trailing slash.</summary>
        internal static string GameServers => gameServersOverride is { } overrideValue
            ? NormalizeHost(overrideValue)
            : ApplicationParameters.Parameters.GameServersEndpoint.GetValue()?.GetAbsoluteOrRelativeString()
            ?? NormalizeHost(GetPreferred(CustomGameServersPreferenceKey, static endpoints => endpoints.GameServersUrl));

        internal static string Platform => platformOverride
            ?? ApplicationParameters.Parameters.PlatformEndpoint.GetValue()?.GetAbsoluteOrRelativeString()
            ?? GetPreferred(CustomPlatformPreferenceKey, static endpoints => endpoints.PlatformUrl);

        /// <summary>The auth endpoint: the <c>ELYMPICS_AUTH</c> parameter, else the preferred environment's, else <c>&lt;api&gt;/auth</c> for Custom.</summary>
        internal static string Auth
        {
            get
            {
                if (ApplicationParameters.Parameters.AuthEndpoint.GetValue() is { } parameter)
                    return parameter.GetAbsoluteOrRelativeString();
                return GetPreset(CurrentEnvironment)?.AuthUrl
                    ?? (HasCustomValue(CustomApiPreferenceKey) ? Api.TrimEnd('/') + "/auth" : Production.AuthUrl);
            }
        }

        /// <summary>Overrides the endpoints for a test. Null leaves an endpoint to the normal resolution. Pair it with <see cref="ClearTestOverride"/>.</summary>
        internal static void SetTestOverride(string? api = null, string? lobby = null, string? gameServers = null, string? platform = null)
        {
            apiOverride = api;
            lobbyOverride = lobby;
            gameServersOverride = gameServers;
            platformOverride = platform;
        }

        internal static void ClearTestOverride() => SetTestOverride();

        internal static string Describe() => $"api {Api}, lobby {Lobby}, game servers {GameServers}, platform {Platform}";

        private static string GetPreferred(string customKey, Func<ElympicsEndpoints, string> select)
        {
            var environment = CurrentEnvironment;
            if (environment == ElympicsEnvironment.Custom && ReadCustomValue(customKey) is { } custom)
                return custom;
            return select(GetPreset(environment) ?? Production);
        }

        private static bool HasCustomValue(string key) => CurrentEnvironment == ElympicsEnvironment.Custom && ReadCustomValue(key) != null;

        private static string? ReadCustomValue(string key)
        {
#if UNITY_EDITOR
            var value = ReadEditorPreference(key)?.Trim();
            return string.IsNullOrEmpty(value) ? null : value;
#else
            return null;
#endif
        }

        private static string NormalizeHost(string url) => Uri.TryCreate(url, UriKind.Absolute, out var uri) ? uri.GetAbsoluteOrRelativeString() : url;
    }
}
