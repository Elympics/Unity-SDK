#nullable enable

using Elympics.SnapshotAnalysis;

namespace Elympics
{
    /// <summary>What the Editor's Replay Controller window offers to a replay. Always unset outside the Editor.</summary>
    internal interface IReplayEditorHost
    {
        IReplayManipulator? GetManipulator();

        /// <summary>Whether to re-simulate in the server role instead of replaying in the client role.</summary>
        bool UseServerView { get; }
    }

    internal static class ReplayControllerHooks
    {
        public static IReplayEditorHost? Host;
    }
}
