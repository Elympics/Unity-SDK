#nullable enable

using System.Collections.Generic;

namespace Elympics.SnapshotAnalysis
{
    /// <summary>The input a player's simulation used on a tick.</summary>
    public readonly struct AppliedInput
    {
        public ElympicsInput Input { get; init; }
        /// <summary>No input arrived in time, so the last applied one was used again.</summary>
        public bool IsRepeated { get; init; }
    }

    public readonly struct SnapshotReplayData
    {
        public SnapshotSaverInitData InitData { get; init; }
        public Dictionary<long, ElympicsSnapshotWithMetadata> Snapshots { get; init; }
        public long? GameStartTick { get; init; }

        /// <summary>Format 0.3.0 and newer only; empty for older files.</summary>
        public IReadOnlyList<AppliedInputRecord> AppliedInputs { get; init; }
        public IReadOnlyList<ReceivedInputPacketRecord> ReceivedInputPackets { get; init; }
        public IReadOnlyList<ReceivedRpcPacketRecord> ReceivedRpcPackets { get; init; }
        public IReadOnlyList<RpcInvokeRecord> InvokedRpcs { get; init; }
        public IReadOnlyList<SentRpcRecord> SentRpcs { get; init; }
        public IReadOnlyList<DispatchedCallbackRecord> DispatchedCallbacks { get; init; }
        public IReadOnlyList<SentSnapshotRecord> SentSnapshots { get; init; }
        /// <summary>Null when the file ends before the match end was written (a truncated file), and for format 0.2.0.</summary>
        public ReplayEndRecord? End { get; init; }
        /// <summary>Whether a 0.3.0 file ends without its end record.</summary>
        public bool IsTruncated { get; init; }

        /// <summary>Format 0.3.0: the input of each tick and player from the applied-input log, repeated inputs resolved. Null for 0.2.0.</summary>
        internal Dictionary<(long Tick, int Player), AppliedInput>? AppliedInputsByTick { get; init; }

        public bool TryGetAppliedInput(long tick, int player, out AppliedInput input)
        {
            if (AppliedInputsByTick != null)
                return AppliedInputsByTick.TryGetValue((tick, player), out input);

            // 0.2.0: every snapshot carries the input window of each player.
            if (Snapshots.TryGetValue(tick, out var snapshot)
                && snapshot.TickToPlayersInputData != null
                && snapshot.TickToPlayersInputData.TryGetValue(player, out var window)
                && window.Data.TryGetValue(tick, out var windowInput))
            {
                input = new AppliedInput { Input = new ElympicsInput { Tick = tick, Player = ElympicsPlayer.FromIndex(player), Data = windowInput.Data }, IsRepeated = false };
                return true;
            }
            input = default;
            return false;
        }
    }
}
