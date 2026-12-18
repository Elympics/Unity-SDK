#nullable enable

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Elympics.Core.Logger;

namespace Elympics
{
    internal static class LaunchDataFromParameters
    {
        public const string HalfRemoteClient = "halfRemoteClient";
        public const string HalfRemoteServer = "halfRemoteServer";
        public const string SinglePlayer = "singlePlayer";
        public const string SnapshotReplay = "snapshotReplay";

        public static readonly IReadOnlyList<string> All = new[] { HalfRemoteClient, HalfRemoteServer, SinglePlayer, SnapshotReplay };

        /// <returns>The launch mode matching <paramref name="mode"/> case-insensitively, or null.</returns>
        public static string? Normalize(string? mode) => All.FirstOrDefault(known => string.Equals(known, mode, StringComparison.OrdinalIgnoreCase));

        /// <summary>Reads an optional replay user ID. Missing or blank gives null; anything but a GUID gives null and a warning, since it is never a player index.</summary>
        public static Guid? ParseReplayUserId(string? value)
        {
            if (string.IsNullOrWhiteSpace(value))
                return null;
            if (Guid.TryParse(value!.Trim(), out var userId))
                return userId;
            ElympicsLogger.LogWarning($"The replay user ID \"{value}\" is not a user ID (a GUID), so it is ignored. Use the player index to pick a player by number.");
            return null;
        }

        /// <summary>
        /// Reads an optional replay player index. Missing, blank or negative gives null (a negative index means none, like <c>player</c> -1
        /// in the host's launch data); anything but an integer gives null and a warning.
        /// </summary>
        public static int? ParseReplayPlayer(string? value)
        {
            if (string.IsNullOrWhiteSpace(value))
                return null;
            if (int.TryParse(value!.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var player))
                return player >= 0 ? player : null;
            ElympicsLogger.LogWarning($"The replay player \"{value}\" is not a player index (an integer), so it is ignored.");
            return null;
        }

        public static bool IsSet => !string.IsNullOrEmpty(ApplicationParameters.Parameters.LaunchMode.GetValue());

        public static bool TryCreate(string? mode, string? replayPath, ElympicsGameConfig gameConfig, out LaunchData? data, out string error, Guid? replayUserId = null, int? replayPlayer = null)
        {
            error = string.Empty;
            // The half-remote endpoints and player index reach the settings through the ElympicsGameConfig getters, which read their parameters.
            data = Normalize(mode) switch
            {
                HalfRemoteClient => new HalfRemoteClientLaunchData(),
                HalfRemoteServer => new HalfRemoteServerLaunchData(),
                SinglePlayer => new SinglePlayerLaunchData(),
                SnapshotReplay => new SnapshotReplayLaunchData(string.IsNullOrEmpty(replayPath) ? gameConfig.SnapshotFilePath : replayPath!, replayUserId, replayPlayer is < 0 ? null : replayPlayer),
                _ => null,
            };
            if (data != null)
                return true;
            error = $"Unknown launch mode \"{mode}\". Use {string.Join(", ", All)}.";
            return false;
        }
    }
}
