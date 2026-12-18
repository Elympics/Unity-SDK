#nullable enable

using System;
using Elympics.SnapshotAnalysis;

namespace Elympics
{
    /// <summary>The state of the replay being played, reached through <see cref="IElympics.Replay"/>.</summary>
    public sealed class ReplayParams
    {
        /// <value>The current speed, 1 being the recorded speed. In a server-role replay it stays 1.</value>
        public double Speed { get; private set; } = 1;

        /// <summary>Raised on the main thread with the new <see cref="Speed"/> after each actual change of it.</summary>
        public event Action<double>? SpeedChanged;

        /// <summary>
        /// Raised on the main thread after a seek has installed the recorded state, with the tick now shown (the recorded snapshot at or before the requested tick).
        /// Only client-role replays raise it, and not for a seek made before the replay starts, which only picks the start tick.
        /// </summary>
        public event Action<long>? Seeked;

        internal ReplayParams()
        { }

        internal void RaiseSeeked(long tick) => ReplayController.RaiseSafely(() => Seeked?.Invoke(tick));

        internal void SetSpeed(double speed)
        {
            if (Speed.Equals(speed))
                return;
            Speed = speed;
            ReplayController.RaiseSafely(() => SpeedChanged?.Invoke(speed));
        }
    }
}
