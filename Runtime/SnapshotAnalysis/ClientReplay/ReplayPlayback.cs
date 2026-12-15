#nullable enable

using UnityEngine;

namespace Elympics.SnapshotAnalysis
{
    /// <summary>
    /// True from the start of a client-role replay until the launcher tears it down.
    /// A replay started from the launch mode parameter keeps it until the process quits, so a game that leaves the gameplay scene first still sees it.
    /// </summary>
    internal static class ReplayPlayback
    {
        internal static bool IsActive { get; set; }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics() => IsActive = false;
    }
}
