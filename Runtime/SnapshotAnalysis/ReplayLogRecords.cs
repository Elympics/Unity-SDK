#nullable enable

using MessagePack;

namespace Elympics.SnapshotAnalysis
{
    // Players are stored as int indices: ElympicsPlayer is not serialized with its index.

    public enum ReplayChannel : byte
    {
        Reliable = 0,
        Unreliable = 1,
    }

    public enum ReceivedInputOutcome : byte
    {
        Buffered = 0,
        Duplicate = 1,
        OutsideBuffer = 2,
        NoBuffer = 3,
    }

    public enum ReceivedRpcOutcome : byte
    {
        Queued = 0,
        SenderMismatch = 1,
    }

    public enum RpcInvokeOutcome : byte
    {
        Invoked = 0,
        Ignored = 1,
        BehaviourMissing = 2,
    }

    public enum ReplayCallbackKind : byte
    {
        PlayerConnected = 0,
        PlayerDisconnected = 1,
    }

    public enum MatchEndReason : byte
    {
        GameCode = 0,
        NoPlayerJoined = 1,
        ReadyTimeout = 2,
        RejoinTimeout = 3,
        PlayersLeft = 4,
        /// <summary>The server was destroyed without the match being ended.</summary>
        Aborted = 5,
    }

    /// <summary>The input a player's simulation used on a tick. <see cref="Repeated"/> inputs are the last applied one, because none arrived in time.</summary>
    [MessagePackObject]
    public struct AppliedInputRecord
    {
        [Key(0)] public long Tick;
        [Key(1)] public int Player;
        /// <summary>Null when <see cref="Repeated"/> in the file; the reader fills in the repeated input.</summary>
        [Key(2)] public ElympicsInput? Input;
        [Key(3)] public bool Repeated;
    }

    [MessagePackObject]
    public struct ReceivedInputRecord
    {
        [Key(0)] public long Tick;
        [Key(1)] public ReceivedInputOutcome Outcome;
        /// <summary>Kept for an input that is never applied (<see cref="ReceivedInputOutcome.OutsideBuffer"/>, <see cref="ReceivedInputOutcome.NoBuffer"/>, or <see cref="ReceivedInputOutcome.Buffered"/> for a tick that had already passed) and for every input drained at dispose.
        /// Dropped for <see cref="ReceivedInputOutcome.Duplicate"/> and for inputs still to be applied.</summary>
        [Key(2)] public ElympicsInput? Input;
    }

    [MessagePackObject]
    public class ReceivedInputPacketRecord
    {
        [Key(0)] public int Player;
        /// <summary>How many times the player joined before this packet.</summary>
        [Key(1)] public int Connection;
        [Key(2)] public ReplayChannel Channel;
        /// <summary>Counted per player, connection and channel.</summary>
        [Key(3)] public int Ordinal;
        [Key(4)] public long ArrivalTick;
        [Key(5)] public long LastReceivedSnapshot;
        [Key(6)] public ReceivedInputRecord[] Inputs = System.Array.Empty<ReceivedInputRecord>();
    }

    [MessagePackObject]
    public class ReceivedRpcPacketRecord
    {
        [Key(0)] public int Player;
        [Key(1)] public int Connection;
        [Key(2)] public ReplayChannel Channel;
        [Key(3)] public int Ordinal;
        [Key(4)] public long ArrivalTick;
        [Key(5)] public ElympicsRpcMessage[] Messages = System.Array.Empty<ElympicsRpcMessage>();
        /// <summary>One per message.</summary>
        [Key(6)] public ReceivedRpcOutcome[] Outcomes = System.Array.Empty<ReceivedRpcOutcome>();
    }

    /// <summary>What happened to a received RPC message when its tick came. A message is identified by its packet (player, connection, channel, ordinal) and its index in the packet.</summary>
    [MessagePackObject]
    public struct RpcInvokeRecord
    {
        [Key(0)] public long Tick;
        [Key(1)] public int Player;
        [Key(2)] public int Connection;
        [Key(3)] public ReplayChannel Channel;
        [Key(4)] public int Ordinal;
        [Key(5)] public int IndexInPacket;
        [Key(6)] public RpcInvokeOutcome Outcome;
    }

    [MessagePackObject]
    public class SentRpcRecord
    {
        [Key(0)] public long Tick;
        [Key(1)] public ReplayChannel Channel;
        [Key(2)] public ElympicsRpcMessage[] Messages = System.Array.Empty<ElympicsRpcMessage>();
    }

    [MessagePackObject]
    public struct DispatchedCallbackRecord
    {
        [Key(0)] public long Tick;
        [Key(1)] public ReplayCallbackKind Kind;
        [Key(2)] public int Player;
    }

    /// <summary>The network IDs of the objects in the snapshot sent to a player, ascending, each stored as the difference from the previous one.</summary>
    [MessagePackObject]
    public class SentSnapshotRecord
    {
        [Key(0)] public long Tick;
        [Key(1)] public int Player;
        [Key(2)] public int[] IdGaps = System.Array.Empty<int>();

        public int[] GetNetworkIds()
        {
            var ids = new int[IdGaps.Length];
            var id = 0;
            for (var i = 0; i < ids.Length; i++)
            {
                id += IdGaps[i];
                ids[i] = id;
            }
            return ids;
        }
    }

    [MessagePackObject]
    public class ReplayEndRecord
    {
        /// <summary>The last simulated tick.</summary>
        [Key(0)] public long EndTick;
        [Key(1)] public MatchEndReason Reason;
        /// <summary>The number of packages in the file, this one included.</summary>
        [Key(2)] public int PackageCount;
    }
}
