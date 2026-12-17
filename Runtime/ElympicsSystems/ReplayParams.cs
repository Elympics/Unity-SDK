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

        internal ReplayParams()
        { }

        internal void SetSpeed(double speed)
        {
            if (Speed.Equals(speed))
                return;
            Speed = speed;
            ReplayController.RaiseSafely(() => SpeedChanged?.Invoke(speed));
        }
    }
}
