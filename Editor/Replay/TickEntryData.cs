using System.Collections.Generic;
using Elympics.SnapshotAnalysis;
using UnityEngine;

namespace Elympics.Editor.Replay
{
    internal class TickEntryData
    {
        internal long Tick => Snapshot.Tick;
        internal float ExecutionTime { get; }
        internal List<ElympicsBehaviourMetadata> SynchronizedState => Snapshot.Metadata;
        internal ElympicsSnapshotWithMetadata Snapshot { get; }
        internal InputInfo[] InputInfos { get; }

        internal TickEntryData(ElympicsSnapshotWithMetadata snapshot, SnapshotReplayData replay, int numberOfPlayers)
        {
            Snapshot = snapshot;
            ExecutionTime = (float)(snapshot.TickEndUtc - snapshot.TickStartUtc).TotalMilliseconds;

            InputInfos = new InputInfo[numberOfPlayers];
            for (var i = 0; i < InputInfos.Length; i++)
            {
                InputInfos[i] = new InputInfo(snapshot.Tick, replay, i);
            }
        }
    }

    internal struct InputInfo
    {
        private static readonly string ReceivedInputInfo = "Received ({0}B)";
        private static readonly string RepeatedInputInfo = "Repeated ({0}B)";
        private static readonly string MissingInputInfo = "Missing";

        internal string Message { get; }
        internal Color Color { get; }

        internal InputInfo(long tick, SnapshotReplayData replay, int player)
        {
            if (replay.TryGetAppliedInput(tick, player, out var applied))
            {
                Message = string.Format(applied.IsRepeated ? RepeatedInputInfo : ReceivedInputInfo, applied.Input.Data.Count);
                Color = applied.Input.Data.Count > 0 && !applied.IsRepeated ? EditorReplayUtils.PositiveColor : EditorReplayUtils.WarningColor;
            }
            else
            {
                Message = MissingInputInfo;
                Color = EditorReplayUtils.WarningColor;
            }
        }
    }
}
