#nullable enable

using MessagePack;

namespace Elympics.SnapshotAnalysis.Serialization
{
    /// <summary>One chunk of a replay: up to a thousand snapshots, and the logs recorded while the server was producing them.</summary>
    [MessagePackObject]
    public class SnapshotSerializationPackage
    {
        [Key(0)] public ElympicsSnapshotWithMetadata[] Snapshots = System.Array.Empty<ElympicsSnapshotWithMetadata>();
        /// <summary>The tick the game starts at, once it is scheduled.</summary>
        [Key(1)] public long? GameStartTick;
        // Keys 2 and up are the tick-tagged logs of format 0.3.0. A tick's entries can land in a later chunk than its snapshot; the reader appends chunks in order.
        [Key(2)] public AppliedInputRecord[]? AppliedInputs;
        [Key(3)] public ReceivedInputPacketRecord[]? ReceivedInputPackets;
        [Key(4)] public ReceivedRpcPacketRecord[]? ReceivedRpcPackets;
        [Key(5)] public RpcInvokeRecord[]? InvokedRpcs;
        [Key(6)] public SentRpcRecord[]? SentRpcs;
        [Key(7)] public DispatchedCallbackRecord[]? DispatchedCallbacks;
        [Key(8)] public SentSnapshotRecord[]? SentSnapshots;
        /// <summary>Only in the last package of a replay.</summary>
        [Key(9)] public ReplayEndRecord? End;
    }
}
