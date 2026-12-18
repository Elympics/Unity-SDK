#nullable enable

using System;
using Elympics.Core.Logger;
using UnityEngine;

namespace Elympics.SnapshotAnalysis
{
    internal enum ReplayEndReason
    {
        /// <summary>The recorded end of the match.</summary>
        Last,
        /// <summary>The end of a file that stops before the match end was recorded.</summary>
        Cut,
    }

    /// <summary>What the replay file says about the match. A value the file doesn't hold is an empty string.</summary>
    internal readonly struct ReplayFacts
    {
        /// <summary>From the recording's init data (<c>GameId</c>).</summary>
        public string GameId { get; }
        /// <summary>From the recording's collector match data; empty when it has none.</summary>
        public string MatchId { get; }
        /// <summary>Not recorded: always empty.</summary>
        public string VersionId { get; }
        /// <summary>From the recording's init data (<c>GameVersion</c>).</summary>
        public string VersionName { get; }
        /// <summary>The user ID of the player the replay is watched as.</summary>
        public string ShownUserId { get; }

        public ReplayFacts(string gameId, string matchId, string versionId, string versionName, string shownUserId)
        {
            GameId = gameId;
            MatchId = matchId;
            VersionId = versionId;
            VersionName = versionName;
            ShownUserId = shownUserId;
        }
    }

    /// <summary>
    /// What a host drives a client-role replay with: opening tick, play, stop, speed and seeking, plus the state to report back.
    /// One instance per replay run, reachable through <see cref="Current"/> and <see cref="Started"/>. Main thread only.
    /// </summary>
    /// <remarks>Commands return null when done, else why they were refused.</remarks>
    internal sealed class ReplayController
    {
        private static readonly double[] AllowedSpeeds = { 0.25, 0.5, 1, 2, 4, 8 };

        internal static ReplayController? Current { get; private set; }

        /// <summary>Raised once the controller exists and the opening tick is requested.</summary>
        /// <remarks>A launch raises at most one of <see cref="Started"/> and <see cref="FailedToStart"/>. A failure after this event releases the controller instead, so <see cref="Current"/> becomes null.</remarks>
        internal static event Action<ReplayController>? Started;

        /// <summary>Raised with the reason when a replay from the launch mode parameter can't be started.</summary>
        /// <remarks>Never raised for a launch that already raised <see cref="Started"/>.</remarks>
        internal static event Action<string>? FailedToStart;

        private readonly ReplayTickSource _tickSource;
        private readonly ReplayMatchClient _matchClient;
        private readonly long _start;
        private bool _hasInstalled;
        private bool _hasMoved;
        private bool _hasRaisedEnded;
        private bool _closed;

        /// <summary>The first tick the player's live client received.</summary>
        internal long FirstTick { get; }
        /// <summary>The recorded end tick, or the last snapshot tick when the file has no end record.</summary>
        internal long LastTick { get; }
        /// <summary>Set to <see cref="LastTick"/> when the file has no end record, else null.</summary>
        internal long? CutTick { get; }
        /// <summary>The recorded game start tick before the end, null when the file has none or the game never started in the recording.</summary>
        internal long? MarkTick { get; }
        /// <summary>Duration of a tick in the recording, in milliseconds.</summary>
        internal double TickMs { get; }
        internal ReplayFacts Facts { get; }
        /// <summary>The progress of <see cref="FirstTick"/>: zero or less.</summary>
        internal double FirstProgress { get; }

        internal long EndTick => CutTick ?? LastTick;
        /// <summary>The tick the client last executed or installed, within [first, end].</summary>
        internal long At { get; private set; }
        internal bool IsPlaying => _tickSource.IsPlaying;
        internal double Speed => _tickSource.Speed;
        /// <summary>False until the first snapshot is installed, and from a move until the next render after it.</summary>
        internal bool IsDrawing { get; private set; }
        internal double Progress => CalculateProgress(At);
        internal bool HasEnded { get; private set; }

        /// <summary>Raised once per controller, when playback first reaches the end. The tick is <see cref="At"/>.</summary>
        internal event Action<ReplayEndReason, long>? Ended;

        private ReplayController(ReplayTickSource tickSource, ReplayMatchClient matchClient, SnapshotReplayData data, Guid shownUserId)
        {
            _tickSource = tickSource;
            _matchClient = matchClient;

            FirstTick = matchClient.FirstTick;
            LastTick = Math.Max(matchClient.LastTick, FirstTick);
            CutTick = data.End == null ? LastTick : null;
            MarkTick = data.GameStartTick is { } mark && Math.Clamp(mark, FirstTick, EndTick) is var clamped && clamped < EndTick ? clamped : null;
            TickMs = data.InitData.TickDuration * 1000d;

            _start = MarkTick ?? FirstTick;
            FirstProgress = CalculateProgress(FirstTick);
            At = _start;

            var match = data.InitData.CollectorMatchData;
            Facts = new ReplayFacts(
                data.InitData.GameId ?? string.Empty,
                match.MatchId?.ToString() ?? string.Empty,
                string.Empty,
                data.InitData.GameVersion ?? string.Empty,
                shownUserId.ToString());
        }

        /// <summary>Opens the replay at <see cref="MarkTick"/> (else <see cref="FirstTick"/>), paused or playing, and makes it the current one.</summary>
        /// <param name="keepOpeningTick">The opening tick and pause were already set (by an Editor manipulator): don't jump to the mark.</param>
        internal static ReplayController Start(ReplayTickSource tickSource, ReplayMatchClient matchClient, SnapshotReplayData data, Guid shownUserId, bool startPaused, bool keepOpeningTick = false)
        {
            Release();
            var controller = new ReplayController(tickSource, matchClient, data, shownUserId);
            controller.Attach(startPaused, keepOpeningTick);
            Current = controller;
            RaiseSafely(() => Started?.Invoke(controller));
            return controller;
        }

        internal static void RaiseFailedToStart(string reason) => RaiseSafely(() => FailedToStart?.Invoke(reason));

        /// <summary>A launch failed: raises <see cref="FailedToStart"/>, or releases the controller when <see cref="Started"/> was already raised.</summary>
        internal static void ReportLaunchFailure(string reason)
        {
            if (Current != null)
                Release();
            else
                RaiseFailedToStart(reason);
        }

        /// <summary>Drops the current controller. Called when the match is torn down, when a launch fails after <see cref="Started"/>, and before a new replay starts.</summary>
        internal static void Release()
        {
            Current?.Detach();
            Current = null;
        }

        /// <summary>Releases the current controller only when it was started for <paramref name="tickSource"/>, so a newer replay's controller survives.</summary>
        internal static void ReleaseIfOwnedBy(ReplayTickSource tickSource)
        {
            if (Current != null && Current._tickSource == tickSource)
                Release();
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        internal static void ResetStatics()
        {
            Current = null;
            Started = null;
            FailedToStart = null;
        }

        private const string ClosedMessage = "replay closed";

        internal string? Play()
        {
            if (_closed)
                return ClosedMessage;
            if (At >= EndTick)
                return "at the end; move back first";
            _tickSource.SetIsPlaying(true);
            return null;
        }

        internal string? Stop()
        {
            if (_closed)
                return ClosedMessage;
            _tickSource.SetIsPlaying(false);
            return null;
        }

        internal string? SetSpeed(double speed)
        {
            if (_closed)
                return ClosedMessage;
            if (Array.IndexOf(AllowedSpeeds, speed) < 0)
                return $"speed {speed} is not one of 0.25, 0.5, 1, 2, 4, 8";
            _tickSource.SetSpeed(speed);
            return null;
        }

        /// <remarks>Doesn't change whether the replay is playing. The replay lands on the snapshot at or before <paramref name="tick"/>.</remarks>
        internal string? MoveTo(long tick)
        {
            if (_closed)
                return ClosedMessage;
            if (tick < FirstTick || tick > EndTick)
                return $"tick {tick} is outside {FirstTick}..{EndTick}";
            _tickSource.JumpToTick(tick);
            if (!_matchClient.HasStarted)
                return null;
            _hasMoved = true;
            IsDrawing = false;
            return null;
        }

        /// <summary>Clamps <paramref name="progress"/> to [<see cref="FirstProgress"/>, 1], then moves to the nearest tick.</summary>
        internal string? MoveToProgress(double progress)
        {
            if (_closed)
                return ClosedMessage;
            if (double.IsNaN(progress) || double.IsInfinity(progress))
                return "progress is not a finite number";
            progress = Math.Clamp(progress, FirstProgress, 1);
            var tick = _start + (long)Math.Round(progress * (EndTick - _start), MidpointRounding.AwayFromZero);
            return MoveTo(Math.Clamp(tick, FirstTick, EndTick));
        }

        /// <summary>True once after each move that ran.</summary>
        internal bool ConsumeMoved()
        {
            var moved = _hasMoved && !_closed;
            _hasMoved = false;
            return moved;
        }

        private void Attach(bool startPaused, bool keepOpeningTick)
        {
            _matchClient.Installed += OnInstalled;
            _matchClient.MatchEnded += OnMatchEnded;
            _tickSource.TickExecuted += OnTickExecuted;
            _tickSource.Rendered += OnRendered;
            if (_matchClient.HasStarted)
                OnInstalled(_matchClient.InstalledTick);
            if (keepOpeningTick)
            {
                if (!_hasInstalled)
                    At = FirstTick;
                return;
            }
            _tickSource.JumpToTick(_start);
            if (startPaused)
                _tickSource.SetIsPlaying(false);
        }

        private void Detach()
        {
            _closed = true;
            _matchClient.Installed -= OnInstalled;
            _matchClient.MatchEnded -= OnMatchEnded;
            _tickSource.TickExecuted -= OnTickExecuted;
            _tickSource.Rendered -= OnRendered;
        }

        private void OnInstalled(long tick)
        {
            At = ClampToRange(tick);
            _hasInstalled = true;
            HasEnded = false;
            IsDrawing = true;
        }

        private void OnTickExecuted(long tick) => At = ClampToRange(tick);

        private void OnRendered() => IsDrawing = _hasInstalled;

        private void OnMatchEnded(Guid matchId)
        {
            HasEnded = true;
            _tickSource.SetIsPlaying(false);
            if (_hasRaisedEnded)
                return;
            _hasRaisedEnded = true;
            var reason = CutTick != null ? ReplayEndReason.Cut : ReplayEndReason.Last;
            var at = At;
            RaiseSafely(() => Ended?.Invoke(reason, at));
        }

        private long ClampToRange(long tick) => Math.Clamp(tick, FirstTick, EndTick);

        private double CalculateProgress(long tick)
        {
            var end = EndTick;
            return end == _start ? 0 : (double)(tick - _start) / (end - _start);
        }

        internal static void RaiseSafely<T>(Action<T>? handler, T arg)
        {
            if (handler == null)
                return;
            try
            {
                handler(arg);
            }
            catch (Exception e)
            {
                ElympicsLogger.LogException(e);
            }
        }

        internal static void RaiseSafely(Action raise)
        {
            try
            {
                raise();
            }
            catch (Exception e)
            {
                ElympicsLogger.LogException(e);
            }
        }
    }
}
