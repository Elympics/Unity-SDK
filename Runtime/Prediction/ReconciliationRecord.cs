#nullable enable

namespace Elympics
{
    internal enum ReconciliationCause
    {
        None,
        StateMismatch,
        FactoryMismatch,
        ClientBehind,
        EverySnapshot,
    }

    /// <summary>The first difference found between a predicted and a received snapshot.</summary>
    internal readonly struct PredictionMismatch
    {
        public readonly ReconciliationCause Cause;
        /// <summary>The network ID of the behaviour whose state differs; null for a factory mismatch.</summary>
        public readonly int? NetworkId;
        /// <summary>What differs; may be null in ELYMPICS_PRODUCTION builds.</summary>
        public readonly string? Detail;

        public PredictionMismatch(ReconciliationCause cause, int? networkId, string? detail)
        {
            Cause = cause;
            NetworkId = networkId;
            Detail = detail;
        }
    }

    internal readonly struct ReconciliationRecord
    {
        public readonly long ClientTick;
        public readonly long SnapshotTick;
        public readonly ReconciliationResult.Outcome Kind;
        public readonly PredictionMismatch Mismatch;

        public ReconciliationRecord(long clientTick, long snapshotTick, ReconciliationResult.Outcome kind, PredictionMismatch mismatch)
        {
            ClientTick = clientTick;
            SnapshotTick = snapshotTick;
            Kind = kind;
            Mismatch = mismatch;
        }
    }
}
