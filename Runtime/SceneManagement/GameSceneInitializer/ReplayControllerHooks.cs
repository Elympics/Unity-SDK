#nullable enable

using System;
using Elympics.SnapshotAnalysis;

namespace Elympics
{
    /// <summary>What the Editor's Replay Controller window registers for the next replay. Always unset outside the Editor.</summary>
    internal static class ReplayControllerHooks
    {
        public static Func<IReplayManipulator?>? GetManipulator;

        /// <summary>Whether to re-simulate in the server role instead of replaying in the client role.</summary>
        public static Func<bool>? UseServerView;
    }
}
