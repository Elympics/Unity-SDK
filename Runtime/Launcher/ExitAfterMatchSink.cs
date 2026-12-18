#nullable enable

using System;
using Elympics.Core.Logger;

namespace Elympics
{
    internal sealed class ExitAfterMatchSink : IElympicsMatchLifecycleSink
    {
        private readonly Action<string, bool> _exit;
        private readonly IElympicsMatchLifecycleSink? _notifiedFirst;
        private readonly bool _exitOnMatchEnd;
        private bool _exited;
        private bool _failed;

        public ExitAfterMatchSink(Action<string, bool> exit, IElympicsMatchLifecycleSink? notifiedFirst = null, bool exitOnMatchEnd = true)
        {
            _exit = exit;
            _notifiedFirst = notifiedFirst;
            _exitOnMatchEnd = exitOnMatchEnd;
        }

        public void SceneInitializationFailed(ElympicsLaunchErrorCode code, string message)
        {
            _notifiedFirst?.SceneInitializationFailed(code, message);
            Exit($"The match could not start: {code}: {message}", true);
        }

        public void MatchJoined() => _notifiedFirst?.MatchJoined();

        public void JoinFailed(string message)
        {
            _notifiedFirst?.JoinFailed(message);
            Exit($"Joining the match failed: {message}", true);
        }

        public void MatchEnded(Guid matchId)
        {
            _notifiedFirst?.MatchEnded(matchId);
            if (_exitOnMatchEnd)
                Exit($"Match {matchId} ended.", _failed);
        }

        public void MatchFailed(string message)
        {
            _notifiedFirst?.MatchFailed(message);
            _failed = true;
        }

        public void Disconnected(bool byServer)
        {
            _notifiedFirst?.Disconnected(byServer);
            Exit($"Disconnected by {(byServer ? "server" : "client")}.", true);
        }

        private void Exit(string reason, bool isError)
        {
            if (_exited)
                return;
            _exited = true;
            var message = $"{reason} This process runs only the match set by ELYMPICS_LAUNCH_MODE, so it quits.";
            if (isError)
                ElympicsLogger.LogError(message);
            else
                ElympicsLogger.LogInfo(message);
            _exit(reason, isError);
        }
    }
}
