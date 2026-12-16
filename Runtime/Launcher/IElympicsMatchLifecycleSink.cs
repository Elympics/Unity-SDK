#nullable enable

using System;

namespace Elympics
{
    internal interface IElympicsMatchLifecycleSink
    {
        void SceneInitializationFailed(ElympicsLaunchErrorCode code, string message);
        void MatchJoined();
        void JoinFailed(string message);
        void MatchEnded(Guid matchId);
        void Disconnected(bool byServer);

        /// <summary>An error after the match started; the process should exit with an error.</summary>
        void MatchFailed(string message);
    }
}
