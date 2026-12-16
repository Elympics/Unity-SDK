#nullable enable

using System;

namespace Elympics.SnapshotAnalysis
{
    /// <summary>
    /// Steps a client through a recorded match one tick at a time, with no input lag and no waiting for the network.
    /// Also the control a replay UI drives: pause, speed and seeking.
    /// </summary>
    internal sealed class ReplayTickSource : IClientTickSource, IReplayManipulatorClient
    {
        public ClientTickCalculatorNetworkDetails Results { get; }

        private readonly ReplayMatchClient _replay;
        private readonly double _ticksPerSecond;
        private Action<long>? _seek;
        private IReplayManipulator? _manipulator;

        public ReplayTickSource(ReplayMatchClient replay, ElympicsGameConfig config)
        {
            _replay = replay;
            _ticksPerSecond = config.TicksPerSecond;
            Results = new ClientTickCalculatorNetworkDetails(config);
        }

        internal void Connect(Action<long> seek) => _seek = seek;

        internal void SetManipulator(IReplayManipulator? manipulator) => _manipulator = manipulator;

        internal event Action<long>? TickExecuted;
        internal event Action? Rendered;

        internal void ReportTick(long tick)
        {
            TickExecuted?.Invoke(tick);
            _manipulator?.SetCurrentTick(tick);
        }

        internal void ReportRender() => Rendered?.Invoke();

        public bool IsPlaying { get; private set; } = true;

        public void SetIsPlaying(bool isPlaying) => IsPlaying = isPlaying;

        public double Speed { get; private set; } = 1;

        /// <summary>Plays <paramref name="speed"/> times faster; 1 is the recorded speed.</summary>
        public void SetSpeed(double speed) => Speed = Math.Max(speed, 0.01);

        public void JumpToTick(long tick) => _seek?.Invoke(tick);

        public void PrepareTick(long previousTick) => _replay.Advance(previousTick);

        public void CalculateNextTick(long lastReceivedTick, long previousTick, long lastDelayInputTick, DateTime receivedTickStartUtc, DateTime clientTickStartUtc, ReconciliationResult reconciliation)
        {
            Results.Reset();
            Results.ReconciliationPerformed = reconciliation.Performed;
            var nextTick = previousTick + 1;
            Results.PreviousTick = previousTick;
            Results.LastReceivedTick = lastReceivedTick;
            Results.CurrentTick = nextTick;
            Results.DelayedInputTick = nextTick;
            Results.InputLagTicks = 0;
            Results.RttTicks = 0;
            Results.LcoTicks = 0;
            Results.ElympicsUpdateTickRate = _ticksPerSecond * Speed;
            Results.CanPredict = IsPlaying && nextTick <= _replay.LastTick;
        }
    }
}
