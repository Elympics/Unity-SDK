#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using Elympics.Behaviour;
using Elympics.Core.Logger;
using Elympics.Cysharp.Threading.Tasks;
using Elympics.SnapshotAnalysis.Serialization;

namespace Elympics.SnapshotAnalysis
{
    internal abstract class SnapshotAnalysisCollector : IDisposable
    {
        protected SnapshotSerializer SnapshotSerializer = null!;
        private const int ChunkLimit = 1000;
        private readonly ElympicsSnapshotWithMetadata[] _buffer1 = new ElympicsSnapshotWithMetadata[ChunkLimit];
        private readonly ElympicsSnapshotWithMetadata[] _buffer2 = new ElympicsSnapshotWithMetadata[ChunkLimit];
        private int _index;
        private int _currentBuffer = 1;
        private bool _disposed;
        private bool _initialized;
        private int _packageCount;
        private long _lastTick = -1;
        private MatchEndReason _endReason = MatchEndReason.Aborted;
        private ReplayLogs _logs = new();

        private readonly object _pendingLock = new();
        private List<ReceivedInputPacketRecord> _pendingInputPackets = new();
        private List<ReceivedRpcPacketRecord> _pendingRpcPackets = new();
        private List<ReceivedInputPacketRecord> _drainedInputPackets = new();
        private List<ReceivedRpcPacketRecord> _drainedRpcPackets = new();
        private readonly Dictionary<int, PlayerLink> _playerLinks = new();
        private readonly List<int> _idBuffer = new();

        /// <summary>Set by the server when it schedules the game start. Written into every chunk saved after that.</summary>
        internal long? GameStartTick { get; set; }

        /// <summary>Whether the logs below are recorded. Collectors that save nothing turn them into no-ops.</summary>
        protected virtual bool RecordsLogs => true;

        internal bool IsRecording => RecordsLogs;

        public void Initialize(ElympicsGameConfig gameConfig, InitialMatchPlayerDatasGuid initialMatchPlayerData, SnapshotSerializer serializer)
        {
            var initData = new SnapshotSaverInitData(
                SerializationUtil.LatestVersion,
                gameConfig.GameName,
                gameConfig.gameId,
                gameConfig.gameVersion,
                gameConfig.MaxPlayers,
                ElympicsConfig.SdkVersion,
                gameConfig.TickDuration,
                new CollectorMatchData
                {
                    MatchId = initialMatchPlayerData.MatchId,
                    QueueName = initialMatchPlayerData.QueueName,
                    RegionName = initialMatchPlayerData.RegionName,
                    CustomRoomData = initialMatchPlayerData.CustomRoomData?.ToDictionary(x => x.Key,
                        x => (IDictionary<string, string>)new Dictionary<string, string>(x.Value)),
                    CustomMatchmakingData = initialMatchPlayerData.CustomMatchmakingData?.ToDictionary(x => x.Key, x => x.Value),
                },
                initialMatchPlayerData.ExternalGameData,
                new List<InitialMatchPlayerDataGuid>(initialMatchPlayerData)
            );
            SnapshotSerializer = serializer;
            _initialized = true;
            SaveInitData(initData);
        }

        public abstract void CaptureSnapshot(ElympicsSnapshotWithMetadata? previousSnapshot, ElympicsSnapshotWithMetadata snapshot);

        protected void StoreToBuffer(ElympicsSnapshotWithMetadata? previousSnapshot, ElympicsSnapshotWithMetadata currentSnapshot)
        {
            if (_disposed)
                return;

            var buffer = GetBuffer;
            var data = currentSnapshot.Data!;
            var metadata = currentSnapshot.Metadata;
            using (ElympicsMarkers.Elympics_SnapshotCollector_BufferStore.Auto())
                if (previousSnapshot is not null)
                {
                    var copyCreated = false;
                    var finder = new NetworkBehaviourFinder(previousSnapshot, currentSnapshot);
                    foreach (var behaviourPair in finder)
                    {
                        if (!behaviourPair.DataFromFirst.SequenceEqual(behaviourPair.DataFromSecond))
                            continue;

                        if (!copyCreated)
                        {
                            data = new Dictionary<int, byte[]>(data);
                            copyCreated = true;
                        }
                        data[behaviourPair.NetworkId] = null!;
                    }

                    if (AreMetadataEqual(previousSnapshot.Metadata, currentSnapshot.Metadata))
                        metadata = null!;
                }

            // The inputs are in the applied-input log, not in every snapshot.
            buffer[_index] = new ElympicsSnapshotWithMetadata(
                currentSnapshot.Tick, currentSnapshot.TickStartUtc, currentSnapshot.Factory, data, null!, currentSnapshot.TickEndUtc, metadata);
            _lastTick = currentSnapshot.Tick;
            ++_index;
            if (_index != ChunkLimit)
                return;
            _index = 0;
            var chunk = CreatePackage(buffer, ChunkLimit);
            _currentBuffer = GetNewBufferNumber();
            using (ElympicsMarkers.Elympics_SnapshotCollector_OnBufferLimit.Auto())
                OnBufferLimit(chunk).Forget();
        }

        private static bool AreMetadataEqual(List<ElympicsBehaviourMetadata>? first, List<ElympicsBehaviourMetadata>? second)
        {
            if (first is null || second is null || first.Count != second.Count)
                return false;
            for (var i = 0; i < first.Count; i++)
            {
                var a = first[i];
                var b = second[i];
                if (a.NetworkId != b.NetworkId || a.Name != b.Name || a.PrefabName != b.PrefabName
                    || a.PredictableForIndex != b.PredictableForIndex || a.VisibleForIndex != b.VisibleForIndex || a.NetUpdateInterval != b.NetUpdateInterval)
                    return false;
            }
            return true;
        }

        /// <summary>Takes the logs recorded so far, so the chunk and its logs travel together and the next chunk starts clean.</summary>
        private SnapshotSerializationPackage CreatePackage(ElympicsSnapshotWithMetadata[] buffer, int count)
        {
            var snapshots = new ElympicsSnapshotWithMetadata[count];
            Array.Copy(buffer, snapshots, count);
            var package = new SnapshotSerializationPackage { Snapshots = snapshots, GameStartTick = GameStartTick };
            _logs.CopyTo(package);
            _logs = new ReplayLogs();
            _packageCount++;
            return package;
        }

        public void Dispose()
        {
            if (_disposed)
                return;

            lock (_pendingLock)
                _disposed = true;
            if (_initialized)
            {
                // Nothing drained here is ever applied, so every input keeps its bytes.
                DrainReceivedPackets(_lastTick + 1, true);
                // Always written, even with no snapshots: the end record is how a reader knows the replay is complete.
                var package = CreatePackage(GetBuffer, _index);
                package.End = new ReplayEndRecord { EndTick = _lastTick, Reason = _endReason, PackageCount = _packageCount };
                ElympicsLogger.LogInfo($"Saving the last snapshots, up to tick {_lastTick}.");
                SaveLastDataAndDispose(package);
            }

            ElympicsLogger.LogDebug($"{nameof(SnapshotAnalysisCollector)} disposed.");
        }

        protected abstract void SaveInitData(SnapshotSaverInitData initData);
        protected abstract UniTaskVoid OnBufferLimit(SnapshotSerializationPackage package);
        protected abstract void SaveLastDataAndDispose(SnapshotSerializationPackage package);

        protected ElympicsSnapshotWithMetadata[] GetBuffer => _currentBuffer switch
        {
            1 => _buffer1,
            2 => _buffer2,
            _ => throw new ArgumentOutOfRangeException()
        };

        private int GetNewBufferNumber() => _currentBuffer switch
        {
            1 => 2,
            2 => 1,
            _ => throw new InvalidOperationException()
        };

        #region Logs

        private sealed class PlayerLink
        {
            public int Joins;
            public int ReliableOrdinal;
            public int UnreliableOrdinal;

            public int TakeNextOrdinal(ReplayChannel channel) => channel == ReplayChannel.Reliable ? ReliableOrdinal++ : UnreliableOrdinal++;
        }

        private PlayerLink GetLink(int player)
        {
            if (!_playerLinks.TryGetValue(player, out var link))
                _playerLinks[player] = link = new PlayerLink();
            return link;
        }

        /// <remarks>May be called from the network thread.</remarks>
        internal void RecordPlayerConnected(int player)
        {
            if (!RecordsLogs)
                return;
            lock (_pendingLock)
            {
                if (_disposed)
                    return;
                var link = GetLink(player);
                link.Joins++;
                link.ReliableOrdinal = 0;
                link.UnreliableOrdinal = 0;
            }
        }

        /// <remarks>Network thread. Stamps no tick: <see cref="DrainReceivedPackets"/> does that on the main thread.</remarks>
        internal void RecordReceivedInputPacket(int player, ReplayChannel channel, long lastReceivedSnapshot, ReceivedInputRecord[] inputs)
        {
            if (!RecordsLogs)
                return;
            lock (_pendingLock)
            {
                if (_disposed)
                    return;
                var link = GetLink(player);
                _pendingInputPackets.Add(new ReceivedInputPacketRecord
                {
                    Player = player,
                    Connection = link.Joins - 1,
                    Channel = channel,
                    Ordinal = link.TakeNextOrdinal(channel),
                    LastReceivedSnapshot = lastReceivedSnapshot,
                    Inputs = inputs,
                });
            }
        }

        /// <remarks>Network thread. Marks the messages with their origin, so their invoking can be logged. Call before they are queued.</remarks>
        internal void RecordReceivedRpcPacket(int player, ReplayChannel channel, ElympicsRpcMessage[] messages, ReceivedRpcOutcome[] outcomes)
        {
            if (!RecordsLogs)
                return;
            lock (_pendingLock)
            {
                if (_disposed)
                    return;
                var link = GetLink(player);
                var connection = link.Joins - 1;
                var ordinal = link.TakeNextOrdinal(channel);
                for (var i = 0; i < messages.Length; i++)
                    messages[i].ReplayOrigin = new ReplayRpcOrigin { IsSet = true, Connection = connection, Channel = channel, Ordinal = ordinal, IndexInPacket = i };
                _pendingRpcPackets.Add(new ReceivedRpcPacketRecord
                {
                    Player = player,
                    Connection = connection,
                    Channel = channel,
                    Ordinal = ordinal,
                    Messages = messages,
                    Outcomes = outcomes,
                });
            }
        }

        /// <summary>Moves the packets received since the last call into the log, stamped with <paramref name="tick"/>, the tick that is about to start.</summary>
        internal void DrainReceivedPackets(long tick) => DrainReceivedPackets(tick, false);

        private void DrainReceivedPackets(long tick, bool keepAllInputBytes)
        {
            if (!RecordsLogs)
                return;
            lock (_pendingLock)
            {
                (_pendingInputPackets, _drainedInputPackets) = (_drainedInputPackets, _pendingInputPackets);
                (_pendingRpcPackets, _drainedRpcPackets) = (_drainedRpcPackets, _pendingRpcPackets);
            }

            foreach (var packet in _drainedInputPackets)
            {
                packet.ArrivalTick = tick;
                var inputs = packet.Inputs;
                for (var i = 0; i < inputs.Length; i++)
                {
                    // An input still to be applied is in the applied-input log. Only one that never is needs its bytes here.
                    var isNeverApplied = keepAllInputBytes
                        || inputs[i].Outcome is ReceivedInputOutcome.OutsideBuffer or ReceivedInputOutcome.NoBuffer
                        || (inputs[i].Outcome == ReceivedInputOutcome.Buffered && inputs[i].Tick < tick);
                    if (!isNeverApplied)
                        inputs[i].Input = null;
                }
                _logs.ReceivedInputPackets.Add(packet);
            }
            _drainedInputPackets.Clear();

            foreach (var packet in _drainedRpcPackets)
            {
                packet.ArrivalTick = tick;
                _logs.ReceivedRpcPackets.Add(packet);
            }
            _drainedRpcPackets.Clear();
        }

        internal void RecordAppliedInput(long tick, int player, ElympicsInput? input, bool repeated)
        {
            if (!RecordsLogs)
                return;
            _logs.AppliedInputs.Add(new AppliedInputRecord { Tick = tick, Player = player, Input = repeated ? null : input, Repeated = repeated });
        }

        internal void RecordRpcInvoked(long tick, ElympicsRpcMessage message, RpcInvokeOutcome outcome)
        {
            var origin = message.ReplayOrigin;
            if (!RecordsLogs || !origin.IsSet)
                return;
            _logs.InvokedRpcs.Add(new RpcInvokeRecord
            {
                Tick = tick,
                Player = message.Sender,
                Connection = origin.Connection,
                Channel = origin.Channel,
                Ordinal = origin.Ordinal,
                IndexInPacket = origin.IndexInPacket,
                Outcome = outcome,
            });
        }

        internal void RecordSentRpcs(long tick, bool reliable, ElympicsRpcMessageList messages)
        {
            if (!RecordsLogs || messages.Count == 0)
                return;
            _logs.SentRpcs.Add(new SentRpcRecord { Tick = tick, Channel = reliable ? ReplayChannel.Reliable : ReplayChannel.Unreliable, Messages = messages.Messages.ToArray() });
        }

        internal void RecordDispatchedCallback(long tick, ReplayCallbackKind kind, int player)
        {
            if (!RecordsLogs)
                return;
            _logs.DispatchedCallbacks.Add(new DispatchedCallbackRecord { Tick = tick, Kind = kind, Player = player });
        }

        internal void RecordSentSnapshot(long tick, int player, Dictionary<int, byte[]>? data)
        {
            if (!RecordsLogs)
                return;
            _idBuffer.Clear();
            if (data != null)
                _idBuffer.AddRange(data.Keys);
            _idBuffer.Sort();
            var gaps = new int[_idBuffer.Count];
            var previous = 0;
            for (var i = 0; i < gaps.Length; i++)
            {
                gaps[i] = _idBuffer[i] - previous;
                previous = _idBuffer[i];
            }
            _logs.SentSnapshots.Add(new SentSnapshotRecord { Tick = tick, Player = player, IdGaps = gaps });
        }

        /// <summary>Without this call, a disposed collector reports <see cref="MatchEndReason.Aborted"/>.</summary>
        internal void RecordMatchEnd(MatchEndReason reason) => _endReason = reason;

        #endregion
    }
}
