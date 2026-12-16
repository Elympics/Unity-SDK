#nullable enable

namespace Elympics.SnapshotAnalysis.Retrievers
{
    internal abstract class SnapshotAnalysisRetriever
    {
        public SnapshotReplayData Replay { get; protected set; }

        /// <summary>The replay file on disk; null for a replay downloaded or built in memory.</summary>
        public string? SourcePath { get; protected set; }
    }
}
