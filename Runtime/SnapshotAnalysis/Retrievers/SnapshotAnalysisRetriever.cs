#nullable enable

namespace Elympics.SnapshotAnalysis.Retrievers
{
    internal abstract class SnapshotAnalysisRetriever
    {
        public SnapshotReplayData Replay { get; protected set; }

        /// <summary>Feeds every snapshot's metadata to <paramref name="behaviourManager"/>, then restores the first snapshot.</summary>
        public void AddStateMetaData(ElympicsBehavioursManager behaviourManager)
        {
            long? firstTick = null;
            foreach (var snapshotWithMeta in Replay.Snapshots)
            {
                firstTick ??= snapshotWithMeta.Key;
                behaviourManager.ApplySnapshot(snapshotWithMeta.Value, ElympicsBehavioursManager.StatePredictability.Both, true);
                behaviourManager.AddStateMetaData(snapshotWithMeta.Value);
            }
            behaviourManager.ApplySnapshot(Replay.Snapshots[firstTick!.Value]);
        }
    }
}
