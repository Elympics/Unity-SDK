#nullable enable
using System;
using Elympics.SnapshotAnalysis;
using Elympics.SnapshotAnalysis.Retrievers;

namespace Elympics
{
    internal class EditorSnapshotReplayInitializer : SnapshotReplayInitializer
    {
        public static Func<IReplayManipulator>? GetManipulator;

        /// <summary>Whether to replay in the server role, state only, instead of the client role. Set by the Replay Controller.</summary>
        public static Func<bool>? UseServerView;

        private readonly SnapshotAnalysisRetriever _snapshotRetriever;

        public EditorSnapshotReplayInitializer(SnapshotAnalysisRetriever snapshotRetriever) => _snapshotRetriever = snapshotRetriever;

        public override void Initialize(
            ElympicsClient client,
            ElympicsServer server,
            ElympicsGameConfig gameConfig,
            ElympicsBehavioursManager behavioursManager)
        {
            InitializeInternal(
                server,
                gameConfig,
                behavioursManager,
                _snapshotRetriever,
                (GetManipulator ?? throw new Exception($"{nameof(GetManipulator)} should always be set in editor, are you trying to use {nameof(EditorSnapshotReplayInitializer)} outside of editor?")).Invoke());
            _snapshotRetriever.AddStateMetaData(behavioursManager);
        }
    }
}
