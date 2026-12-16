#nullable enable

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using Elympics.Core.Logger;
using UnityEngine;

namespace Elympics.SnapshotAnalysis
{
    /// <summary>Collects where a re-simulation first parted from the recording, and writes that as a versioned JSON report.</summary>
    internal sealed class ReplayDivergenceReport
    {
        /// <summary>The <c>reportVersion</c> of the JSON report. An added field bumps the minor; a removed, renamed or retyped field bumps the major.</summary>
        internal const string ReportVersion = "1.0.0";

        internal const string FactoryField = "factory";
        internal const string MissingField = "(missing)";
        internal const string LayoutField = "(layout)";
        internal const string ExceptionField = "(exception)";
        internal const string InstallField = "(install)";
        internal const string SnapshotField = "(snapshot)";
        internal const string InMemoryPath = "(in memory)";

        private readonly HashSet<(int NetworkId, int ComponentIndex, string Field)> _reported = new();
        private readonly HashSet<int> _divergedBehaviours = new();
        private readonly HashSet<string> _exceptionTypes = new();
        private readonly List<DivergenceEntry> _entries = new();

        public int TicksSimulated { get; private set; }
        public int DivergenceCount { get; private set; }
        public int BehavioursDiverged => _divergedBehaviours.Count;
        public int ExceptionCount { get; private set; }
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

        public bool IsReported(int networkId, int componentIndex, string field) => _reported.Contains((networkId, componentIndex, field));

        /// <param name="componentIndex">The component's position in the behaviour's observed components, or -1 if the divergence is not in a component.</param>
        /// <returns>Whether this is the first divergence of the field; later ones are dropped.</returns>
        public bool RecordDivergence(long tick, int networkId, string behaviourName, string component, int componentIndex, string field, string? resimulated, string? recorded, string? detail = null)
        {
            if (!_reported.Add((networkId, componentIndex, field)))
                return false;
            _ = _divergedBehaviours.Add(networkId);
            AddEntry(tick, networkId, behaviourName, component, componentIndex, field, resimulated, recorded, detail);
            return true;
        }

        /// <summary>Counts a game exception, and records an <see cref="ExceptionField"/> entry for the first one of its type.</summary>
        /// <returns>Whether this is the first exception of its type.</returns>
        public bool RecordException(long tick, Exception exception)
        {
            ExceptionCount++;
            var typeName = exception.GetType().Name;
            if (!_exceptionTypes.Add(typeName))
                return false;
            AddEntry(tick, -1, string.Empty, typeName, -1, ExceptionField, exception.Message, string.Empty);
            return true;
        }

        private void AddEntry(long tick, int networkId, string behaviourName, string component, int componentIndex, string field, string? resimulated, string? recorded, string? detail = null)
        {
            DivergenceCount++;
            FirstDivergentTick ??= tick;

            _entries.Add(new DivergenceEntry
            {
                tick = tick,
                networkId = networkId,
                behaviour = behaviourName,
                component = component,
                componentIndex = componentIndex,
                field = field,
                resimulated = resimulated ?? string.Empty,
                recorded = recorded ?? string.Empty,
            });
            var location = string.IsNullOrEmpty(component) ? field : $"{component}.{field}";
            ElympicsLogger.LogWarning($"Replay diverged at tick {tick}: network id {networkId} ({behaviourName}) field {location}: re-simulated '{resimulated}', recorded '{recorded}'.{(detail == null ? string.Empty : $"\n{detail}")}");
        }

        public string FormatSummary() =>
            $"Replay re-simulation finished: {TicksSimulated} ticks simulated, {BehavioursDiverged} behaviours diverged, "
            + $"first divergent tick: {(FirstDivergentTick is { } tick ? tick.ToString() : "none")}"
            + (ExceptionCount > 0 ? $", game exceptions: {ExceptionCount}." : ".");

        public string FormatReport(SnapshotReplayData replay, string? sourcePath, long firstTick, long lastTick)
        {
            var report = new ReportData
            {
                reportVersion = ReportVersion,
                replay = new ReplayInfo
                {
                    path = string.IsNullOrEmpty(sourcePath) ? InMemoryPath : sourcePath!,
                    format = replay.InitData.SnapshotSaverVersion,
                    game = replay.InitData.GameName,
                    gameVersion = replay.InitData.GameVersion,
                    sdk = replay.InitData.SdkVersion,
                    firstTick = firstTick,
                    lastTick = lastTick,
                    hasRpcLogs = replay.AppliedInputsByTick != null,
                    complete = !replay.IsTruncated,
                },
                ticksSimulated = TicksSimulated,
                gameExceptions = ExceptionCount,
                firstDivergentTick = FirstDivergentTick ?? -1,
                ignoredEndGame = new IgnoredEndGameInfo
                {
                    tick = GameCodeEndGameTick ?? -1,
                    reason = GameCodeEndGameReason?.ToString() ?? string.Empty,
                },
                divergences = _entries,
            };
            return JsonUtility.ToJson(report, true);
        }

        /// <summary>The report path: the given one, else next to the replay file, else under <see cref="Application.persistentDataPath"/>.</summary>
        public static string ResolvePath(string? configuredPath, string? replayPath, Guid matchId)
        {
            var fileName = $"replay-report-{(matchId == Guid.Empty ? DateTime.UtcNow.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture) : matchId.ToString())}.json";
            if (!string.IsNullOrWhiteSpace(configuredPath))
            {
                var endsWithSeparator = configuredPath![^1] is '/' or '\\';
                return endsWithSeparator || Directory.Exists(configuredPath) ? Path.Combine(configuredPath, fileName) : configuredPath;
            }
            if (!string.IsNullOrEmpty(replayPath))
                return replayPath + ".report.json";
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

        [Serializable]
        internal sealed class ReportData
        {
            public string reportVersion = string.Empty;
            public ReplayInfo replay = new();
            public int ticksSimulated;
            public int gameExceptions;
            public long firstDivergentTick = -1;
            public IgnoredEndGameInfo ignoredEndGame = new();
            public List<DivergenceEntry> divergences = new();
        }

        [Serializable]
        internal sealed class ReplayInfo
        {
            public string path = string.Empty;
            public string format = string.Empty;
            public string game = string.Empty;
            public string gameVersion = string.Empty;
            public string sdk = string.Empty;
            public long firstTick;
            public long lastTick;
            public bool hasRpcLogs;
            public bool complete;
        }

        [Serializable]
        internal sealed class IgnoredEndGameInfo
        {
            public long tick = -1;
            public string reason = string.Empty;
        }

        [Serializable]
        internal sealed class DivergenceEntry
        {
            public long tick;
            public int networkId;
            public string behaviour = string.Empty;
            public string component = string.Empty;
            public int componentIndex = -1;
            public string field = string.Empty;
            public string resimulated = string.Empty;
            public string recorded = string.Empty;
        }
    }
}
