#nullable enable

namespace Elympics
{
    /// <summary>Elympics cluster that <see cref="ElympicsConfig"/> points the Editor and builds at.</summary>
    public enum ElympicsEnvironment
    {
        Production = 0,
        Staging = 1,
        /// <summary>The custom endpoints set in <see cref="ElympicsConfig"/>.</summary>
        Custom = 2,
    }

    /// <summary>Base URLs of the Elympics services in one cluster. Command-line, environment and URL parameters override them at runtime.</summary>
    internal sealed class ElympicsEndpoints
    {
        public static readonly ElympicsEndpoints Production = new(
            api: "https://api.elympics.ai",
            auth: "https://api.elympics.ai/auth",
            lobby: "https://lobby.elympics.ai",
            gameServers: "https://gs.elympics.ai",
            healthCheckRegion: "warsaw",
            servesFullEditorApi: false);

        public static readonly ElympicsEndpoints Staging = new(
            api: "https://api-server.stg.elympics.ai",
            auth: "https://api-server.stg.elympics.ai/auth",
            lobby: "https://lobby.stg.elympics.ai",
            gameServers: "https://gs.stg.elympics.ai",
            healthCheckRegion: "stg",
            servesFullEditorApi: true);

        public string Api { get; }
        public string Auth { get; }
        public string Lobby { get; }

        /// <summary>Game servers are reached through <c>&lt;region&gt;-&lt;host&gt;</c>, so this host itself may serve nothing.</summary>
        public string GameServers { get; }

        /// <summary>Region whose game-servers host answers <c>/health</c>, or null to check the <see cref="GameServers"/> host itself.</summary>
        public string? HealthCheckRegion { get; }

        /// <summary>
        /// False when the API serves only what a public client needs: login, token refresh, game versions, regions and client builds.
        /// Production's public API doesn't serve the account's game list, the game-servers endpoint lookup or usage statistics.
        /// </summary>
        public bool ServesFullEditorApi { get; }

        public ElympicsEndpoints(string api, string auth, string lobby, string gameServers, string? healthCheckRegion, bool servesFullEditorApi)
        {
            Api = api;
            Auth = auth;
            Lobby = lobby;
            GameServers = gameServers;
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
    }
}
