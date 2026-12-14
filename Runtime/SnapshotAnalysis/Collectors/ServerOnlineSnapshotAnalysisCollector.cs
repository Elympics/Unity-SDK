#nullable enable
using System.IO;
using System.Threading.Tasks;
using Elympics.Cysharp.Threading.Tasks;
using Elympics.SnapshotAnalysis.Serialization;
using UnityEngine;

namespace Elympics.SnapshotAnalysis
{
    internal class ServerOnlineSnapshotAnalysisCollector : SnapshotAnalysisCollector
    {
        private readonly GameEngineAdapter _gameEngineAdapter;
        private readonly ElympicsBase _elympicsBase;
        private readonly ElympicsBehavioursManager _elympicsBehavioursManager;
        public ServerOnlineSnapshotAnalysisCollector(GameEngineAdapter gameEngineAdapter, ElympicsBase elympicsBase, ElympicsBehavioursManager elympicsBehavioursManager)
        {
            _gameEngineAdapter = gameEngineAdapter;
            _elympicsBase = elympicsBase;
            _elympicsBehavioursManager = elympicsBehavioursManager;
        }

        private async UniTaskVoid SerializeAndSendInitData(SnapshotSaverInitData initData)
        {
            var stream = new MemoryStream();
            await SnapshotSerializer.SerializeVersionToStream(stream, initData.SnapshotSaverVersion);
            await SnapshotSerializer.SerializeToStream(stream, initData);
            if (stream.TryGetBuffer(out var buffer))
                _gameEngineAdapter.SaveReplayInitData(buffer);
        }

        /// <remarks>Each package gets its own stream: packages are written while the next chunk is already filling.</remarks>
        private async Task SerializeAndSendPackage(SnapshotSerializationPackage package)
        {
            var stream = new MemoryStream();
            await ReplayPackageChecksum.WritePackageAsync(SnapshotSerializer, stream, package);
            if (stream.TryGetBuffer(out var buffer))
                _gameEngineAdapter.SaveSnapshotForReplay(buffer);
        }
        public override void CaptureSnapshot(ElympicsSnapshotWithMetadata? previousSnapshot, ElympicsSnapshotWithMetadata snapshot) => StoreToBuffer(previousSnapshot, snapshot);
        protected override void SaveInitData(SnapshotSaverInitData initData) => SerializeAndSendInitData(initData).Forget();
        protected override async UniTaskVoid OnBufferLimit(SnapshotSerializationPackage package) => await SerializeAndSendPackage(package);
        protected override void SaveLastDataAndDispose(SnapshotSerializationPackage package)
        {
            var task = SerializeAndSendPackage(package);

            if (!task.IsCompleted)
                Debug.LogError($"{nameof(SerializeAndSendPackage)} returned a task that is not completed. Implementation of disposing {nameof(ServerOnlineSnapshotAnalysisCollector)} needs to be updated.");
        }
    }
}
