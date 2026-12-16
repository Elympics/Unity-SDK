#nullable enable

using System;
using System.Collections.Generic;

namespace Elympics
{
    // JsonUtility has no nullables, so "unset" is an empty string or array, 0 for ports and counts, and -1 for indices.

    [Serializable]
    internal class ElympicsLaunchOptionsDto
    {
        public string requestId = "";
        public int launchTimeoutSeconds;
        public int postMatchTimeoutSeconds;

        public bool TryToOptions(out ElympicsLaunchOptions? options, out ElympicsLaunchFailure? failure)
        {
            options = null;
            if (!TryToTimeout(launchTimeoutSeconds, nameof(launchTimeoutSeconds), out var launchTimeout, out failure)
                || !TryToTimeout(postMatchTimeoutSeconds, nameof(postMatchTimeoutSeconds), out var postMatchTimeout, out failure))
                return false;
            options = new ElympicsLaunchOptions
            {
                RequestId = string.IsNullOrEmpty(requestId) ? null : requestId,
                LaunchTimeout = launchTimeout,
                PostMatchTimeout = postMatchTimeout,
            };
            return true;
        }

        private static bool TryToTimeout(int seconds, string name, out TimeSpan? timeout, out ElympicsLaunchFailure? failure)
        {
            failure = null;
            timeout = seconds switch
            {
                0 => null,
                ElympicsLaunchDefaults.NoTimeout => System.Threading.Timeout.InfiniteTimeSpan,
                _ => TimeSpan.FromSeconds(seconds),
            };
            if (seconds >= ElympicsLaunchDefaults.NoTimeout)
                return true;
            return ElympicsLaunchDtoParsing.Fail($"{name} must be positive, 0 (default) or {ElympicsLaunchDefaults.NoTimeout} (never), got {seconds}.", out failure);
        }
    }

    internal static class ElympicsLaunchDtoParsing
    {
        public static bool TryParseGuid(string? value, string name, bool required, out Guid? guid, out ElympicsLaunchFailure? failure)
        {
            failure = null;
            guid = null;
            if (string.IsNullOrEmpty(value))
                return !required || Fail($"{name} is required.", out failure);
            if (Guid.TryParse(value, out var parsed))
            {
                guid = parsed;
                return true;
            }
            return Fail($"{name} must be a GUID, got \"{value}\".", out failure);
        }

        public static bool TryParseGuids(string[]? values, string name, out Guid[] guids, out ElympicsLaunchFailure? failure)
        {
            failure = null;
            values ??= Array.Empty<string>();
            guids = new Guid[values.Length];
            for (var i = 0; i < values.Length; i++)
                if (!Guid.TryParse(values[i], out guids[i]))
                    return Fail($"{name}[{i}] must be a GUID, got \"{values[i]}\".", out failure);
            return true;
        }

        public static bool TryParseBase64(string? value, string name, out byte[]? bytes, out ElympicsLaunchFailure? failure)
        {
            failure = null;
            bytes = null;
            if (string.IsNullOrEmpty(value))
                return true;
            try
            {
                bytes = Convert.FromBase64String(value);
                return true;
            }
            catch (FormatException)
            {
                return Fail($"{name} must be base64.", out failure);
            }
        }

        public static bool TryParseKeyValues(KeyValueDto[]? entries, string name, out IReadOnlyDictionary<string, string>? result, out ElympicsLaunchFailure? failure)
        {
            failure = null;
            result = null;
            if (entries is not { Length: > 0 })
                return true;
            var parsed = new Dictionary<string, string>();
            for (var i = 0; i < entries.Length; i++)
            {
                var key = entries[i]?.key;
                if (string.IsNullOrEmpty(key))
                    return Fail($"{name}[{i}].key must not be empty.", out failure);
                if (parsed.ContainsKey(key!))
                    return Fail($"{name} has the key \"{key}\" more than once.", out failure);
                parsed[key!] = entries[i].value ?? "";
            }
            result = parsed;
            return true;
        }

        public static string? NullIfEmpty(string? value) => string.IsNullOrEmpty(value) ? null : value;

        public static float[]? NullIfEmpty(float[]? values) => values is { Length: > 0 } ? values : null;

        internal static bool Fail(string message, out ElympicsLaunchFailure? failure)
        {
            failure = new ElympicsLaunchFailure(ElympicsLaunchErrorCode.InvalidPayload, message);
            return false;
        }
    }

    [Serializable]
    internal class KeyValueDto
    {
        public string key = "";
        public string value = "";
    }

    internal interface ILaunchDataDto
    {
        bool TryToLaunchData(out LaunchData? data, out ElympicsLaunchFailure? failure);
    }

    [Serializable]
    internal class OnlineLaunchDataDto : ILaunchDataDto
    {
        public string serverAddress = "";
        public string matchId = "";
        public string userSecret = "";
        public string userId = "";
        public string[] matchedPlayers = Array.Empty<string>();
        public string regionName = "";
        public string gameEngineData = "";
        public float[] matchmakerData = Array.Empty<float>();
        public IceServer[] iceServers = Array.Empty<IceServer>();
        public string joinToken = "";

        public bool TryToLaunchData(out LaunchData? data, out ElympicsLaunchFailure? failure)
        {
            data = null;
            if (!ElympicsLaunchDtoParsing.TryParseGuid(matchId, nameof(matchId), true, out var parsedMatchId, out failure)
                || !ElympicsLaunchDtoParsing.TryParseGuid(userId, nameof(userId), true, out var parsedUserId, out failure)
                || !ElympicsLaunchDtoParsing.TryParseGuids(matchedPlayers, nameof(matchedPlayers), out var players, out failure)
                || !ElympicsLaunchDtoParsing.TryParseBase64(gameEngineData, nameof(gameEngineData), out var engineData, out failure))
                return false;
            data = new OnlineLaunchData(serverAddress, parsedMatchId!.Value, userSecret, parsedUserId!.Value, players,
                ElympicsLaunchDtoParsing.NullIfEmpty(regionName), engineData, matchmakerData, joinToken)
            {
                IceServers = iceServers,
            };
            return true;
        }
    }

    [Serializable]
    internal class SinglePlayerLaunchDataDto : ILaunchDataDto
    {
        public string matchId = "";
        public string userId = "";
        public string queueName = "";
        public string regionName = "";
        public string gameEngineData = "";
        public float[] matchmakerData = Array.Empty<float>();

        public bool TryToLaunchData(out LaunchData? data, out ElympicsLaunchFailure? failure)
        {
            data = null;
            if (!ElympicsLaunchDtoParsing.TryParseGuid(matchId, nameof(matchId), false, out var parsedMatchId, out failure)
                || !ElympicsLaunchDtoParsing.TryParseGuid(userId, nameof(userId), false, out var parsedUserId, out failure)
                || !ElympicsLaunchDtoParsing.TryParseBase64(gameEngineData, nameof(gameEngineData), out var engineData, out failure))
                return false;
            data = new SinglePlayerLaunchData(parsedMatchId, parsedUserId, ElympicsLaunchDtoParsing.NullIfEmpty(queueName),
                ElympicsLaunchDtoParsing.NullIfEmpty(regionName), engineData, matchmakerData);
            return true;
        }
    }

    [Serializable]
    internal class HalfRemoteClientLaunchDataDto : ILaunchDataDto
    {
        public string serverAddress = "";
        public int playerIndex = -1;
        public string regionName = "";
        public string queueName = "";
        public string gameEngineData = "";
        public float[] matchmakerData = Array.Empty<float>();
        public KeyValueDto[] customMatchmakingData = Array.Empty<KeyValueDto>();

        public bool TryToLaunchData(out LaunchData? data, out ElympicsLaunchFailure? failure)
        {
            data = null;
            if (!ElympicsLaunchDtoParsing.TryParseBase64(gameEngineData, nameof(gameEngineData), out var engineData, out failure)
                || !ElympicsLaunchDtoParsing.TryParseKeyValues(customMatchmakingData, nameof(customMatchmakingData), out var customData, out failure))
                return false;
            if (playerIndex < -1)
                return ElympicsLaunchDtoParsing.Fail($"{nameof(playerIndex)} must be -1 (default) or an index, got {playerIndex}.", out failure);
            data = new HalfRemoteClientLaunchData(ElympicsLaunchDtoParsing.NullIfEmpty(serverAddress), playerIndex < 0 ? null : playerIndex,
                ElympicsLaunchDtoParsing.NullIfEmpty(regionName), ElympicsLaunchDtoParsing.NullIfEmpty(queueName), engineData,
                ElympicsLaunchDtoParsing.NullIfEmpty(matchmakerData), customData);
            return true;
        }
    }

    [Serializable]
    internal class HalfRemoteServerLaunchDataDto : ILaunchDataDto
    {
        public string serverHostname = "";
        public int signalingPort;
        public int maxPlayers;
        public KeyValueDto[] customMatchmakingData = Array.Empty<KeyValueDto>();

        public bool TryToLaunchData(out LaunchData? data, out ElympicsLaunchFailure? failure)
        {
            data = null;
            if (!ElympicsLaunchDtoParsing.TryParseKeyValues(customMatchmakingData, nameof(customMatchmakingData), out var customData, out failure))
                return false;
            data = new HalfRemoteServerLaunchData(ElympicsLaunchDtoParsing.NullIfEmpty(serverHostname),
                signalingPort == 0 ? null : signalingPort, maxPlayers == 0 ? null : maxPlayers, customData);
            return true;
        }
    }

    [Serializable]
    internal class SnapshotReplayLaunchDataDto : ILaunchDataDto
    {
        public string path = "";
        public string userId = "";
        public int player = -1;

        public bool TryToLaunchData(out LaunchData? data, out ElympicsLaunchFailure? failure)
        {
            data = null;
            Guid? parsedUserId = null;
            if (!string.IsNullOrEmpty(userId))
            {
                if (!Guid.TryParse(userId, out var guid))
                {
                    failure = new ElympicsLaunchFailure(ElympicsLaunchErrorCode.InvalidPayload, $"{nameof(userId)} must be a GUID.");
                    return false;
                }
                parsedUserId = guid;
            }
            failure = null;
            data = new SnapshotReplayLaunchData(path, parsedUserId, player < 0 ? null : player);
            return true;
        }
    }

    internal static class ElympicsLaunchDtos
    {
        public static ILaunchDataDto Create(ElympicsHostLaunchKind kind) => kind switch
        {
            ElympicsHostLaunchKind.Online => new OnlineLaunchDataDto(),
            ElympicsHostLaunchKind.SinglePlayer => new SinglePlayerLaunchDataDto(),
            ElympicsHostLaunchKind.HalfRemoteClient => new HalfRemoteClientLaunchDataDto(),
            ElympicsHostLaunchKind.HalfRemoteServer => new HalfRemoteServerLaunchDataDto(),
            ElympicsHostLaunchKind.SnapshotReplay => new SnapshotReplayLaunchDataDto(),
            _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, null),
        };
    }
}
