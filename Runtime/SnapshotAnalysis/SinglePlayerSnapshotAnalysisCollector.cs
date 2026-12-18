#nullable enable

using Elympics.Cysharp.Threading.Tasks;
using Elympics.SnapshotAnalysis.Serialization;

namespace Elympics.SnapshotAnalysis
{
    internal class SinglePlayerSnapshotAnalysisCollector : SnapshotAnalysisCollector
    {
        protected override bool RecordsLogs => false;
        public override void CaptureSnapshot(ElympicsSnapshotWithMetadata? previousSnapshot, ElympicsSnapshotWithMetadata snapshot)
        { }
        protected override void SaveInitData(SnapshotSaverInitData initData)
        { }
        protected override UniTaskVoid OnBufferLimit(SnapshotSerializationPackage package) => new();
        protected override void SaveLastDataAndDispose(SnapshotSerializationPackage package) { }
    }
}
