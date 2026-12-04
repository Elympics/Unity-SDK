#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using Elympics.Core.Logger;
using UnityEngine;

namespace Elympics
{
    /// <summary>
    /// Half-remote servers and clients have to keep running while out of focus: an Editor window or player that stops updating
    /// stalls the simulation and drops or times out its connection (e.g. unfocused Multiplayer Play Mode virtual players).
    /// </summary>
    internal static class HalfRemoteRunInBackground
    {
        /// <param name="role">"server" or "client", for the log message.</param>
        public static void Ensure(string role)
        {
            if (Application.runInBackground)
                return;
#if ELYMPICS_DISABLE_RUN_IN_BACKGROUND
            ElympicsLogger.LogWarning($"\"Run In Background\" is disabled, so a half-remote {role} may stall while out of focus.");
#else
            Application.runInBackground = true;
            ElympicsLogger.LogWarning($"\"Run In Background\" was disabled, but a half-remote {role} has to run while out of focus, so it has been enabled. "
                + "In the Editor, this changes the project's Player Settings.");
#endif
        }
    }

    /// <summary>
    /// What a half-remote client connects with: <see cref="HalfRemoteClientLaunchData"/> where set, otherwise
    /// the application parameters (<see cref="ParameterList.HalfRemoteUrl"/> before the IP and port), otherwise <see cref="ElympicsGameConfig"/>.
    /// </summary>
    internal sealed class HalfRemoteClientSettings
    {
        /// <summary>The server's signaling base URL; the client posts its offer under <c>v2/</c>.</summary>
        public Uri ServerUrl { get; }
        public int PlayerIndex { get; }
        public string QueueName { get; }
        public string RegionName { get; }
        /// <summary>Of the local player. Null means the value of its test player entry.</summary>
        public byte[]? GameEngineData { get; }
        /// <summary>Of the local player. Null means the value of its test player entry.</summary>
        public float[]? MatchmakerData { get; }
        public IReadOnlyDictionary<string, string> CustomMatchmakingData { get; }

        private HalfRemoteClientSettings(Uri serverUrl, int playerIndex, string queueName, string regionName, byte[]? gameEngineData, float[]? matchmakerData,
            IReadOnlyDictionary<string, string> customMatchmakingData)
        {
            ServerUrl = serverUrl;
            PlayerIndex = playerIndex;
            QueueName = queueName;
            RegionName = regionName;
            GameEngineData = gameEngineData;
            MatchmakerData = matchmakerData;
            CustomMatchmakingData = customMatchmakingData;
        }

        public static HalfRemoteClientSettings Resolve(HalfRemoteClientLaunchData? data, ElympicsGameConfig config) =>
            Resolve(data, ApplicationParameters.Parameters.HalfRemoteUrl.GetValue(), config);

        internal static HalfRemoteClientSettings Resolve(HalfRemoteClientLaunchData? data, Uri? urlParameter, ElympicsGameConfig config)
        {
            Uri url;
            if (data?.ServerAddress != null)
                url = LaunchDataParsing.TryParseHalfRemoteServerAddress(data.ServerAddress, out var parsed)
                    ? parsed!
                    : throw new ElympicsException($"Half-remote server address must be {LaunchDataParsing.HalfRemoteServerAddressFormat}, got \"{data.ServerAddress}\".");
            else
                url = urlParameter
                    ?? LaunchDataParsing.ToSignalingUrl(new IPEndPoint(LaunchDataParsing.ParseHalfRemoteIPv4(config.IpForHalfRemoteMode), config.PortForHalfRemoteMode));
            return new HalfRemoteClientSettings(url,
                data?.PlayerIndex ?? config.PlayerIndexForHalfRemoteMode,
                data?.QueueName ?? config.TestMatchData.queueName,
                data?.RegionName ?? config.TestMatchData.regionName,
                data?.GameEngineData?.ToArray(),
                data?.MatchmakerData?.ToArray(),
                HalfRemoteCustomData.Resolve(data?.CustomMatchmakingData, config));
        }
    }

    /// <summary>
    /// What a half-remote server listens on and how many players its match has: <see cref="HalfRemoteServerLaunchData"/> where set,
    /// otherwise <see cref="ElympicsGameConfig"/> (and its application parameters).
    /// </summary>
    internal sealed class HalfRemoteServerSettings
    {
        /// <summary>The WebRTC signaling endpoint.</summary>
        public IPEndPoint WebEndPoint { get; }
        /// <summary>How many <see cref="ElympicsGameConfig.TestPlayers"/> entries the match uses.</summary>
        public int PlayerCount { get; }
        public IReadOnlyDictionary<string, string> CustomMatchmakingData { get; }

        private HalfRemoteServerSettings(IPEndPoint webEndPoint, int playerCount, IReadOnlyDictionary<string, string> customMatchmakingData)
        {
            WebEndPoint = webEndPoint;
            PlayerCount = playerCount;
            CustomMatchmakingData = customMatchmakingData;
        }

        public static HalfRemoteServerSettings Resolve(HalfRemoteServerLaunchData? data, ElympicsGameConfig config)
        {
            var address = LaunchDataParsing.ParseHalfRemoteIPv4(data?.ServerHostname ?? config.IpForHalfRemoteMode);
            var web = new IPEndPoint(address, data?.SignalingPort ?? config.PortForHalfRemoteMode);
            var playerCount = Math.Min(data?.MaxPlayers ?? int.MaxValue, config.TestPlayers.Count);
            return new HalfRemoteServerSettings(web, playerCount, HalfRemoteCustomData.Resolve(data?.CustomMatchmakingData, config));
        }
    }

    /// <summary>Launch data, else the <see cref="ParameterList.CustomMatchmakingData"/> parameter, else <see cref="ElympicsGameConfig.TestMatchData"/>; never merged.</summary>
    internal static class HalfRemoteCustomData
    {
        public static IReadOnlyDictionary<string, string> Resolve(IReadOnlyDictionary<string, string>? fromLaunchData, ElympicsGameConfig config) =>
            Resolve(fromLaunchData, ApplicationParameters.Parameters.CustomMatchmakingData.GetValue(), config);

        internal static IReadOnlyDictionary<string, string> Resolve(IReadOnlyDictionary<string, string>? fromLaunchData,
            IReadOnlyDictionary<string, string>? fromParameter, ElympicsGameConfig config) =>
            fromLaunchData ?? fromParameter ?? ReadFromConfig(config);

        private static Dictionary<string, string> ReadFromConfig(ElympicsGameConfig config)
        {
            var result = new Dictionary<string, string>();
            foreach (var entry in config.TestMatchData.customMatchmakingData)
                if (!result.TryAdd(entry.key, entry.value))
                    throw new InvalidOperationException($"The custom matchmaking data of {config.GameName}'s test match data has a duplicate key: '{entry.key}'. "
                        + "Fix: remove the duplicate in the Elympics config Inspector.");
            return result;
        }
    }
}
