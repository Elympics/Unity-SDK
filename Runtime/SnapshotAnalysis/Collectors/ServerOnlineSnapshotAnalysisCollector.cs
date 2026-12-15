#nullable enable
using System.IO;
using Elympics.Cysharp.Threading.Tasks;
using Elympics.SnapshotAnalysis.Serialization;

namespace Elympics.SnapshotAnalysis
{
    internal class ServerOnlineSnapshotAnalysisCollector : SnapshotAnalysisCollector
    {
        private readonly MemoryStream _stream = new();
        private readonly GameEngineAdapter _gameEngineAdapter;
        private readonly ElympicsBase _elympicsBase;
        private readonly ElympicsBehavioursManager _elympicsBehavioursManager;
        public ServerOnlineSnapshotAnalysisCollector(GameEngineAdapter gameEngineAdapter, ElympicsBase elympicsBase, ElympicsBehavioursManager elympicsBehavioursManager)
        {
            _gameEngineAdapter = gameEngineAdapter;
            _elympicsBase = elympicsBase;
            _elympicsBehavioursManager = elympicsBehavioursManager;
        }

        /// <remarks>Written and sent synchronously: the host connector copies the bytes before the stream is reused.</remarks>
        private void SerializeAndSendInitData(SnapshotSaverInitData initData)
        {
            lock (_stream)
            {
                _stream.SetLength(0);
                SnapshotSerializer.SerializeVersion(_stream, initData.SnapshotSaverVersion);
                SnapshotSerializer.Serialize(_stream, initData);
                if (_stream.TryGetBuffer(out var buffer))
                    _gameEngineAdapter.SaveReplayInitData(buffer);
            }
        }

        private void SerializeAndSendPackage(SnapshotSerializationPackage package)
        {
            lock (_stream)
            {
                _stream.SetLength(0);
                ReplayPackageChecksum.WritePackage(SnapshotSerializer, _stream, package);
                if (_stream.TryGetBuffer(out var buffer))
                    _gameEngineAdapter.SaveSnapshotForReplay(buffer);
            }
        }

        public override void CaptureSnapshot(ElympicsSnapshotWithMetadata? previousSnapshot, ElympicsSnapshotWithMetadata snapshot) => StoreToBuffer(previousSnapshot, snapshot);
        protected override void SaveInitData(SnapshotSaverInitData initData) => SerializeAndSendInitData(initData);
        protected override UniTaskVoid OnBufferLimit(SnapshotSerializationPackage package)
        {
            SerializeAndSendPackage(package);
            return default;
        }
        protected override void SaveLastDataAndDispose(SnapshotSerializationPackage package) => SerializeAndSendPackage(package);
    }
}
