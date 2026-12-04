using System.Diagnostics;

namespace Elympics
{
    internal interface IRegionPingClock
    {
        double GetTimestampMs();
    }

    internal class StopwatchRegionPingClock : IRegionPingClock
    {
        public double GetTimestampMs() => Stopwatch.GetTimestamp() * 1000.0 / Stopwatch.Frequency;
    }
}
