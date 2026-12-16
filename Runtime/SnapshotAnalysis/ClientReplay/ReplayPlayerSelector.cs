#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using Elympics.Core.Logger;

namespace Elympics.SnapshotAnalysis
{
    internal static class ReplayPlayerSelector
    {
        /// <summary>The player to replay as: the one with <paramref name="userId"/>, else the one with index <paramref name="player"/>, else the lowest non-bot player.</summary>
        public static InitialMatchPlayerDataGuid Select(IList<InitialMatchPlayerDataGuid>? players, Guid? userId, int? player)
        {
            if (players == null || players.Count == 0)
                throw new ElympicsException("The replay has no players to replay as.");

            if (userId is { } id)
            {
                foreach (var candidate in players)
                    if (candidate.UserId == id)
                        return candidate;
                ElympicsLogger.LogWarning($"The replay has no player with user ID {id}. Falling back to the requested player index or the lowest-numbered human player.");
            }

            if (player is { } index)
            {
                foreach (var candidate in players)
                    if ((int)candidate.Player == index)
                        return candidate;
                ElympicsLogger.LogWarning($"The replay has no player with index {index}. Falling back to the lowest-numbered human player.");
            }

            return players.Where(candidate => !candidate.IsBot).OrderBy(candidate => (int)candidate.Player).FirstOrDefault()
                ?? players.OrderBy(candidate => (int)candidate.Player).First();
        }
    }
}
