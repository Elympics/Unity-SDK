#nullable enable

using System.Collections.Generic;
using Elympics.SnapshotAnalysis.Serialization;

namespace Elympics.SnapshotAnalysis
{
    internal struct ReplayRpcOrigin
    {
        public bool IsSet;
        public int Connection;
        public ReplayChannel Channel;
        public int Ordinal;
        public int IndexInPacket;
    }

    /// <summary>The logs recorded for one chunk.</summary>
    internal sealed class ReplayLogs
    {
        public readonly List<AppliedInputRecord> AppliedInputs = new();
        public readonly List<ReceivedInputPacketRecord> ReceivedInputPackets = new();
        public readonly List<ReceivedRpcPacketRecord> ReceivedRpcPackets = new();
        public readonly List<RpcInvokeRecord> InvokedRpcs = new();
        public readonly List<SentRpcRecord> SentRpcs = new();
        public readonly List<DispatchedCallbackRecord> DispatchedCallbacks = new();
        public readonly List<SentSnapshotRecord> SentSnapshots = new();

        public void CopyTo(SnapshotSerializationPackage package)
        {
            package.AppliedInputs = ToArrayOrNull(AppliedInputs);
            package.ReceivedInputPackets = ToArrayOrNull(ReceivedInputPackets);
            package.ReceivedRpcPackets = ToArrayOrNull(ReceivedRpcPackets);
            package.InvokedRpcs = ToArrayOrNull(InvokedRpcs);
            package.SentRpcs = ToArrayOrNull(SentRpcs);
            package.DispatchedCallbacks = ToArrayOrNull(DispatchedCallbacks);
            package.SentSnapshots = ToArrayOrNull(SentSnapshots);
        }

        private static T[]? ToArrayOrNull<T>(List<T> list) => list.Count == 0 ? null : list.ToArray();
    }
}
