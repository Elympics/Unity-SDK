#nullable enable

using System;
using System.Collections.Generic;
using System.Net;
using JetBrains.Annotations;

namespace Elympics
{
    [Flags, PublicAPI]
    public enum ElympicsHalfRemoteProtocols
    {
        TcpUdp = 1,
        WebRtc = 2,
        Both = TcpUdp | WebRtc,
    }

    /// <summary>Every property is optional: null means the value from <see cref="ElympicsGameConfig"/>. Not available on WebGL and iOS.</summary>
    [PublicAPI]
    public sealed class HalfRemoteServerLaunchData : LaunchData
    {
        /// <summary>Null means <see cref="ElympicsHalfRemoteProtocols.Both"/>.</summary>
        public ElympicsHalfRemoteProtocols? Protocols { get; }
        /// <summary>IP address to listen on. Null means <see cref="ElympicsGameConfig.IpForHalfRemoteMode"/>.</summary>
        public string? ServerHostname { get; }
        /// <summary>Used only when listening on <see cref="ElympicsHalfRemoteProtocols.TcpUdp"/>. Null means <see cref="ElympicsGameConfig.TcpPortForHalfRemoteMode"/>.</summary>
        public int? TcpUdpPort { get; }
        /// <summary>Used only when listening on <see cref="ElympicsHalfRemoteProtocols.WebRtc"/>. Null means <see cref="ElympicsGameConfig.WebPortForHalfRemoteMode"/>.</summary>
        public int? SignalingPort { get; }
        /// <summary>How many <see cref="ElympicsGameConfig.TestPlayers"/> entries the match uses. Null means all of them.</summary>
        public int? MaxPlayers { get; }
        /// <summary>
        /// Custom matchmaking data of the match, e.g. <c>:pub:seed</c> (see <see cref="InitialMatchPlayerDatasGuid.Seed"/>).
        /// Null means the <c>ELYMPICS_CUSTOM_MATCHMAKING_DATA</c> parameter, else <see cref="ElympicsGameConfig.TestMatchData"/>. Empty means none (an empty array on the wire means unset).
        /// </summary>
        public IReadOnlyDictionary<string, string>? CustomMatchmakingData { get; }

        public HalfRemoteServerLaunchData(ElympicsHalfRemoteProtocols? protocols = null, string? serverHostname = null, int? tcpUdpPort = null,
            int? signalingPort = null, int? maxPlayers = null, IReadOnlyDictionary<string, string>? customMatchmakingData = null)
        {
            Protocols = protocols;
            ServerHostname = serverHostname;
            TcpUdpPort = tcpUdpPort;
            SignalingPort = signalingPort;
            MaxPlayers = maxPlayers;
            CustomMatchmakingData = CopyOrNull(customMatchmakingData);
        }

        internal override string ModeName => "HalfRemoteServer";

        internal override bool TryValidate(ElympicsGameConfig gameConfig, ElympicsLaunchPlatform platform, out ElympicsLaunchFailure? failure)
        {
            if (!platform.CanListen)
                return Fail(ElympicsLaunchErrorCode.UnsupportedMode, $"{ModeName} is not supported: {ElympicsLaunchPlatform.CannotListenMessage}.", out failure);
            if (BuildOnlyStubs.IsServerBuildOnlyCodeStripped)
                return Fail(ElympicsLaunchErrorCode.UnsupportedMode, $"{ModeName} is not supported: {BuildOnlyStubs.ServerCodeStrippedMessage}", out failure);
            if (Protocols is { } protocols && (protocols == 0 || (protocols & ~ElympicsHalfRemoteProtocols.Both) != 0))
                return Fail(ElympicsLaunchErrorCode.InvalidPayload, $"{nameof(Protocols)} must be {nameof(ElympicsHalfRemoteProtocols.TcpUdp)}, "
                    + $"{nameof(ElympicsHalfRemoteProtocols.WebRtc)} or {nameof(ElympicsHalfRemoteProtocols.Both)}, got {(int)protocols}.", out failure);
            if (ServerHostname != null && !IPAddress.TryParse(ServerHostname, out _))
                return Fail(ElympicsLaunchErrorCode.InvalidPayload, $"{nameof(ServerHostname)} must be an IP address, got \"{ServerHostname}\".", out failure);
            if (TcpUdpPort is { } tcpUdpPort && !LaunchDataParsing.IsValidPort(tcpUdpPort))
                return Fail(ElympicsLaunchErrorCode.InvalidPayload, $"{nameof(TcpUdpPort)} must be a port number, got {tcpUdpPort}.", out failure);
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
