#nullable enable

using System.Collections.Generic;
using System.Net;
using JetBrains.Annotations;

namespace Elympics
{
    /// <summary>Every property is optional: null means the value from <see cref="ElympicsGameConfig"/>. Not available on WebGL and iOS.</summary>
    [PublicAPI]
    public sealed class HalfRemoteServerLaunchData : LaunchData
    {
        /// <summary>IP address to listen on; 0.0.0.0 means every interface. Null means <see cref="ElympicsGameConfig.IpForHalfRemoteMode"/>.</summary>
        public string? ServerHostname { get; }
        /// <summary>Null means <see cref="ElympicsGameConfig.PortForHalfRemoteMode"/>.</summary>
        public int? SignalingPort { get; }
        /// <summary>How many <see cref="ElympicsGameConfig.TestPlayers"/> entries the match uses. Null means all of them.</summary>
        public int? MaxPlayers { get; }
        /// <summary>
        /// Custom matchmaking data of the match, e.g. <c>:pub:seed</c> (see <see cref="InitialMatchPlayerDatasGuid.Seed"/>).
        /// Null means the <c>ELYMPICS_CUSTOM_MATCHMAKING_DATA</c> parameter, else <see cref="ElympicsGameConfig.TestMatchData"/>. Empty means none (an empty array on the wire means unset).
        /// </summary>
        public IReadOnlyDictionary<string, string>? CustomMatchmakingData { get; }

        public HalfRemoteServerLaunchData(string? serverHostname = null, int? signalingPort = null, int? maxPlayers = null, IReadOnlyDictionary<string, string>? customMatchmakingData = null)
        {
            ServerHostname = serverHostname;
            SignalingPort = signalingPort;
            MaxPlayers = maxPlayers;
            CustomMatchmakingData = CopyOrNull(customMatchmakingData);
        }

        internal override string ModeName => "HalfRemoteServer";

        internal override bool TryValidate(ElympicsGameConfig gameConfig, ElympicsLaunchPlatform platform, out ElympicsLaunchFailure? failure)
        {
            if (!platform.CanListen)
                return Fail(ElympicsLaunchErrorCode.UnsupportedMode, $"{ModeName} is not supported: {ElympicsLaunchPlatform.CannotListenMessage}.", out failure);
            if (ServerHostname != null && !IPAddress.TryParse(ServerHostname, out _))
                return Fail(ElympicsLaunchErrorCode.InvalidPayload, $"{nameof(ServerHostname)} must be an IP address, got \"{ServerHostname}\".", out failure);
            if (SignalingPort is { } signalingPort && !LaunchDataParsing.IsValidPort(signalingPort))
                return Fail(ElympicsLaunchErrorCode.InvalidPayload, $"{nameof(SignalingPort)} must be a port number, got {signalingPort}.", out failure);
            if (MaxPlayers is { } maxPlayers && (maxPlayers < 1 || maxPlayers > gameConfig.MaxPlayers))
                return Fail(ElympicsLaunchErrorCode.InvalidPayload,
                    $"{nameof(MaxPlayers)} must be between 1 and {nameof(ElympicsGameConfig.MaxPlayers)} ({gameConfig.MaxPlayers}) of {gameConfig.GameName}, got {maxPlayers}.", out failure);
            return TryValidateCustomMatchmakingData(CustomMatchmakingData, out failure);
        }

#if UNITY_WEBGL && !UNITY_EDITOR
        // Unreachable after validation. Not referencing the initializer lets the linker drop the half-remote server.
        private protected override GameSceneInitializer CreateInitializer(GameSceneLaunchContext context) =>
            throw new ElympicsException(ElympicsLaunchPlatform.CannotListenMessage);
#else
        private protected override GameSceneInitializer CreateInitializer(GameSceneLaunchContext context) => new HalfRemoteGameServerInitializer(this);
#endif
    }
}
