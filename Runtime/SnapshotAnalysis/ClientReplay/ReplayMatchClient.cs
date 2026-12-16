#nullable enable

using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using MatchTcpClients.Synchronizer;

namespace Elympics.SnapshotAnalysis
{
    /// <summary>
    /// Plays a recorded match to an <see cref="ElympicsClient"/> as the server would have: snapshots and RPCs at their ticks, the game start and the match end.
    /// Nothing the client sends goes anywhere.
    /// </summary>
    internal sealed class ReplayMatchClient : IMatchClient
    {
#pragma warning disable CS0067 // Never raised: a replay has no time synchronization, server hello or start delay.
        public event Action<TimeSynchronizationData>? Synchronized;
        public event Action<ElympicsServerHelloMessage>? ServerHelloReceived;
        public event Action<ElympicsStartDelayMessage>? StartDelayReceived;
#pragma warning restore CS0067
        public event Action<ElympicsSnapshot>? SnapshotReceived;
        public event Action<ElympicsRpcMessageList>? RpcMessageListReceived;
        public event Action<ElympicsGameStartMessage>? GameStartReceived;
        public event Action<Guid>? MatchEnded;

        private readonly SnapshotReplayData _data;
        private readonly long[] _snapshotTicks;
        private readonly Dictionary<long, int[]>? _sentIdsByTick;
        private readonly Dictionary<long, ElympicsRpcMessageList> _rpcsByTick = new();
        private readonly HashSet<int> _loggedMissingIds = new();

        private long _startTick;
        private long _beganAtTick;
        private int _cursor = -1;
        private long _rpcTick;
        private bool _hasEnded;
        private readonly long[] _inputTicks;
        private readonly ElympicsInput[] _inputs;

        public ElympicsPlayer Player { get; }
        /// <summary>The first snapshot the player's live client received, or the first recorded one when the file doesn't say.</summary>
        public long FirstTick { get; }
        public long LastTick { get; }
        public bool HasStarted { get; private set; }
        public Guid MatchId => _data.InitData.CollectorMatchData.MatchId ?? Guid.Empty;

        /// <summary>Inputs and RPCs the client tried to send. They are dropped.</summary>
        public int DiscardedSendCount { get; private set; }

        public ReplayMatchClient(SnapshotReplayData data, ElympicsPlayer player)
        {
            _data = data;
            Player = player;

            _snapshotTicks = new long[data.Snapshots.Count];
            data.Snapshots.Keys.CopyTo(_snapshotTicks, 0);
            Array.Sort(_snapshotTicks);
            if (_snapshotTicks.Length == 0)
                throw new ElympicsException("The replay has no snapshots to play.");

            LastTick = data.End?.EndTick ?? _snapshotTicks[^1];

            if (data.AppliedInputsByTick != null)
                _sentIdsByTick = IndexSentSnapshots(data.SentSnapshots, (int)player);
            // The player's live client never had the earlier snapshots.
            FirstTick = _sentIdsByTick == null ? _snapshotTicks[0] : FloorSnapshotTick(_sentIdsByTick.Keys.Min());
            _startTick = FirstTick;
            IndexRpcs(data.SentRpcs);
            _inputs = CollectReceivedInputs(data, (int)player, _snapshotTicks);
            _inputTicks = _inputs.Select(input => input.Tick).ToArray();
        }

        public void RequestStartTick(long tick) => _startTick = FloorSnapshotTick(tick);

        /// <summary>Called when the client joins. Raises the game start, then the first snapshot, whole.</summary>
        public void DeliverInitial()
        {
            if (_data.GameStartTick is { } startTick)
                GameStartReceived?.Invoke(new ElympicsGameStartMessage { StartTick = startTick });
            BeginAt(_startTick);
        }

        /// <summary>Delivers the whole snapshot recorded at <paramref name="tick"/> or before it, once the client was reset. Returns the tick of that snapshot.</summary>
        public long SeekTo(long tick)
        {
            var delivered = FloorSnapshotTick(tick);
            BeginAt(delivered);
            return delivered;
        }

        /// <summary>Delivers what the server would have sent while the client predicted up to <paramref name="previousTick"/>.</summary>
        public void Advance(long previousTick)
        {
            if (!HasStarted)
                return;

            previousTick = Math.Max(previousTick, _beganAtTick);

            if (_cursor + 1 < _snapshotTicks.Length && _snapshotTicks[_cursor + 1] <= previousTick)
                DeliverRecordedSnapshot(_snapshotTicks[++_cursor]);

            for (var upTo = Math.Min(previousTick, LastTick); _rpcTick < upTo;)
                if (_rpcsByTick.TryGetValue(++_rpcTick, out var rpcs))
                    RpcMessageListReceived?.Invoke(rpcs);

            if (!_hasEnded && previousTick >= LastTick)
            {
                _hasEnded = true;
                MatchEnded?.Invoke(MatchId);
            }
        }

        /// <summary>
        /// The input the server applied on <paramref name="tick"/>: the last one it received for a tick up to it.
        /// A repeated input keeps its own tick, so <see cref="ElympicsBehaviour.TryGetInput"/> ages it out as on the server.
        /// </summary>
        public bool TryGetInput(long tick, out ElympicsInput input)
        {
            var index = Array.BinarySearch(_inputTicks, tick);
            if (index < 0)
                index = ~index - 1;
            input = index >= 0 ? _inputs[index] : null!;
            return index >= 0;
        }

        private static ElympicsInput[] CollectReceivedInputs(SnapshotReplayData data, int player, long[] snapshotTicks)
        {
            if (data.AppliedInputsByTick != null)
                return data.AppliedInputsByTick
                    .Where(entry => entry.Key.Player == player && !entry.Value.IsRepeated)
                    .Select(entry => entry.Value.Input)
                    .OrderBy(input => input.Tick)
                    .ToArray();

            var inputs = new List<ElympicsInput>();
            foreach (var tick in snapshotTicks)
                if (data.TryGetAppliedInput(tick, player, out var applied))
                    inputs.Add(applied.Input);
            return inputs.ToArray();
        }

        public bool TryGetMetadata(long tick, int networkId, out ElympicsBehaviourMetadata metadata)
        {
            if (_data.Snapshots.TryGetValue(tick, out var snapshot) && snapshot.Metadata != null)
                foreach (var candidate in snapshot.Metadata)
                {
                    if (candidate.NetworkId != networkId)
                        continue;
                    metadata = candidate;
                    return true;
                }
            metadata = default;
            return false;
        }

        public bool TryMarkMissingIdLogged(int networkId) => _loggedMissingIds.Add(networkId);

        private void BeginAt(long tick)
        {
            HasStarted = true;
            _hasEnded = false;
            _beganAtTick = tick;
            _cursor = Array.BinarySearch(_snapshotTicks, tick);
            _rpcTick = tick - 1;
            SnapshotReceived?.Invoke(FilterVisible(_data.Snapshots[tick]));
        }

        private ElympicsSnapshot FilterVisible(ElympicsSnapshotWithMetadata recorded)
        {
            if (recorded.Data == null || recorded.Metadata == null)
                return recorded;
            Dictionary<int, byte[]>? data = null;
            foreach (var metadata in recorded.Metadata)
            {
                if (metadata.VisibleFor == ElympicsPlayer.All || metadata.VisibleFor == Player)
                    continue;
                data ??= new Dictionary<int, byte[]>(recorded.Data);
                _ = data.Remove(metadata.NetworkId);
            }
            return data == null
                ? recorded
                : new ElympicsSnapshot(recorded.Tick, recorded.TickStartUtc, recorded.Factory, data, null);
        }

        private long FloorSnapshotTick(long tick)
        {
            tick = Math.Max(tick, FirstTick);
            var index = Array.BinarySearch(_snapshotTicks, tick);
            if (index < 0)
                index = Math.Max(0, ~index - 1);
            return _snapshotTicks[index];
        }

        private void DeliverRecordedSnapshot(long tick)
        {
            var recorded = _data.Snapshots[tick];
            if (_sentIdsByTick == null)
            {
                SnapshotReceived?.Invoke(FilterVisible(recorded));
                return;
            }

            if (!_sentIdsByTick.TryGetValue(tick, out var ids))
                return;

            var data = new Dictionary<int, byte[]>(ids.Length);
            if (recorded.Data != null)
                foreach (var id in ids)
                    if (recorded.Data.TryGetValue(id, out var state))
                        data[id] = state;
            SnapshotReceived?.Invoke(new ElympicsSnapshot(tick, recorded.TickStartUtc, recorded.Factory, data, null));
        }

        private static Dictionary<long, int[]>? IndexSentSnapshots(IReadOnlyList<SentSnapshotRecord>? records, int player)
        {
            if (records == null)
                return null;
            var byTick = new Dictionary<long, int[]>();
            foreach (var record in records)
                if (record.Player == player)
                    byTick[record.Tick] = record.GetNetworkIds();
            // A file without sent-snapshot records for this player: its whole snapshots are all there is.
            return byTick.Count == 0 ? null : byTick;
        }

        private void IndexRpcs(IReadOnlyList<SentRpcRecord>? records)
        {
            if (records == null)
                return;
            var channels = new Dictionary<long, List<(ElympicsRpcMessage Message, ReplayChannel Channel, bool Matched)>>();
            foreach (var record in records)
            {
                if (!channels.TryGetValue(record.Tick, out var entries))
                    channels[record.Tick] = entries = new();
                foreach (var message in record.Messages)
                {
                    if (!TryMatchOtherChannel(entries, message, record.Channel))
                        entries.Add((message, record.Channel, false));
                }
            }
            foreach (var (tick, entries) in channels)
            {
                var list = new ElympicsRpcMessageList();
                foreach (var entry in entries)
                    list.Messages.Add(entry.Message);
                _rpcsByTick[tick] = list;
            }
        }

        /// <summary>A message the server sent on both channels is one RPC.</summary>
        private static bool TryMatchOtherChannel(List<(ElympicsRpcMessage Message, ReplayChannel Channel, bool Matched)> entries, ElympicsRpcMessage message, ReplayChannel channel)
        {
            for (var i = 0; i < entries.Count; i++)
            {
                var entry = entries[i];
                if (entry.Matched || entry.Channel == channel || !AreSameRpc(entry.Message, message))
                    continue;
                entries[i] = (entry.Message, entry.Channel, true);
                return true;
            }
            return false;
        }

        private static bool AreSameRpc(ElympicsRpcMessage a, ElympicsRpcMessage b) =>
            a.NetworkId == b.NetworkId
            && a.MethodId == b.MethodId
            && a.Sender == b.Sender
            && a.SentOnTick == b.SentOnTick
            && a.ExecuteNotBeforeTick == b.ExecuteNotBeforeTick
            && StructuralComparisons.StructuralEqualityComparer.Equals(a.Arguments, b.Arguments);

        public void AddInputToSendBuffer(ElympicsInput input) => DiscardedSendCount++;
        public void SendRpcMessageList(ElympicsRpcMessageList rpcMessageList, bool reliable) => DiscardedSendCount++;
        public void SendBufferInput(long tick) { }
        public void SendReady(long? tick) { }
        public void SendClientHello(string prefabRegistryHash) { }
        public void SetLastReceivedSnapshot(long tick) { }
        public void Dispose() { }
    }
}
