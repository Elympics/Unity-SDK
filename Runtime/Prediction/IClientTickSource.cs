using System;

namespace Elympics
{
    /// <summary>Decides which tick a client predicts next.</summary>
    internal interface IClientTickSource
    {
        ClientTickCalculatorNetworkDetails Results { get; }

        /// <summary>Called at the start of every client update, before the received snapshot is reconciled.</summary>
        void PrepareTick(long previousTick);

        void CalculateNextTick(long lastReceivedTick, long previousTick, long lastDelayInputTick, DateTime receivedTickStartUtc, DateTime clientTickStartUtc, ReconciliationResult reconciliation);
    }
}
