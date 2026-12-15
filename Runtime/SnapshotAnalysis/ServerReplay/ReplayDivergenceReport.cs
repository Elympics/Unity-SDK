#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Elympics.Core.Logger;
using UnityEngine;

namespace Elympics.SnapshotAnalysis
{
    /// <summary>Collects where a re-simulation first parted from the recording, and writes that as a plain-text report.</summary>
    internal sealed class ReplayDivergenceReport
    {
        internal const string FactoryField = "factory";
        internal const string MissingField = "(missing)";
        internal const string LayoutField = "(layout)";

        private readonly HashSet<(int NetworkId, string Field)> _reported = new();
        private readonly HashSet<int> _divergedBehaviours = new();
        private readonly StringBuilder _entries = new();

        public int TicksSimulated { get; private set; }
        public int DivergenceCount { get; private set; }
        public int BehavioursDiverged => _divergedBehaviours.Count;
        public long? FirstDivergentTick { get; private set; }
        public long? GameCodeEndGameTick { get; private set; }
        public MatchEndReason? GameCodeEndGameReason { get; private set; }

        public void NoteTickSimulated() => TicksSimulated++;

        public void NoteGameCodeEndGame(long tick, MatchEndReason reason)
        {
            if (GameCodeEndGameTick != null)
                return;
            GameCodeEndGameTick = tick;
            GameCodeEndGameReason = reason;
        }

        public bool IsReported(int networkId, string field) => _reported.Contains((networkId, field));

        /// <returns>Whether this is the first divergence of the field; later ones are dropped.</returns>
        public bool RecordDivergence(long tick, int networkId, string behaviourName, string component, string field, string? resimulated, string? recorded)
        {
            if (!_reported.Add((networkId, field)))
                return false;
            _ = _divergedBehaviours.Add(networkId);
            DivergenceCount++;
            FirstDivergentTick ??= tick;

            var location = string.IsNullOrEmpty(component) ? field : $"{component}.{field}";
            var line = $"tick {tick}: network id {networkId} ({behaviourName}) field {location}: re-simulated '{resimulated}', recorded '{recorded}'";
            _ = _entries.AppendLine(line);
            ElympicsLogger.LogWarning($"Replay diverged at {line}.");
            return true;
        }

        public string FormatSummary() =>
            $"Replay re-simulation finished: {TicksSimulated} ticks simulated, {BehavioursDiverged} behaviours diverged, "
            + $"first divergent tick: {(FirstDivergentTick is { } tick ? tick.ToString() : "none")}.";

        public string FormatReport(SnapshotReplayData replay, string? sourcePath, long firstTick, long lastTick)
        {
            var builder = new StringBuilder();
            _ = builder.AppendLine("Elympics replay re-simulation report");
            _ = builder.AppendLine($"Replay: {(string.IsNullOrEmpty(sourcePath) ? "(in memory)" : sourcePath)}");
            _ = builder.AppendLine($"Format: {replay.InitData.SnapshotSaverVersion}, game {replay.InitData.GameName} {replay.InitData.GameVersion}, SDK {replay.InitData.SdkVersion}");
            _ = builder.AppendLine($"Recorded ticks: {firstTick}..{lastTick}");
            if (replay.AppliedInputsByTick == null)
                _ = builder.AppendLine("Note: this recording has no RPC and callback logs, so divergence is expected wherever the game uses RPCs or connection callbacks.");
            if (replay.IsTruncated)
                _ = builder.AppendLine("Note: the recording ends without its end record.");
            if (GameCodeEndGameTick is { } endTick)
                _ = builder.AppendLine($"Game code called EndGame at tick {endTick} ({GameCodeEndGameReason}); it was ignored.");
            _ = builder.AppendLine();
            _ = builder.AppendLine(DivergenceCount == 0 ? "No divergence." : "First divergence of each behaviour field:");
            _ = builder.Append(_entries);
            _ = builder.AppendLine();
            _ = builder.AppendLine(FormatSummary());
            return builder.ToString();
        }

        /// <summary>The report path: the given one, else next to the replay file, else under <see cref="Application.persistentDataPath"/>.</summary>
        public static string ResolvePath(string? configuredPath, string? replayPath, Guid matchId)
        {
            var fileName = $"replay-report-{(matchId == Guid.Empty ? DateTime.UtcNow.ToString("yyyyMMdd-HHmmss") : matchId.ToString())}.txt";
            if (!string.IsNullOrWhiteSpace(configuredPath))
            {
                var endsWithSeparator = configuredPath![^1] is '/' or '\\';
                return endsWithSeparator || Directory.Exists(configuredPath) ? Path.Combine(configuredPath, fileName) : configuredPath;
            }
            if (!string.IsNullOrEmpty(replayPath))
                return replayPath + ".report.txt";
            return Path.Combine(Application.persistentDataPath, fileName);
        }

        public bool TryWrite(string path, string content)
        {
            try
            {
                var directory = Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(directory))
                    _ = Directory.CreateDirectory(directory);
                File.WriteAllText(path, content);
                ElympicsLogger.LogInfo($"Replay divergence report written to {path}");
                return true;
            }
            catch (Exception e)
            {
                ElympicsLogger.LogError($"Could not write the replay divergence report to {path}: {e.Message}");
                return false;
            }
        }
    }
}
