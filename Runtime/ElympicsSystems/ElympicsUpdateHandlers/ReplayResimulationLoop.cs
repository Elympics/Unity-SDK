#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Elympics.Core.Logger;
using Elympics.SnapshotAnalysis;
using UnityEngine;

namespace Elympics.ElympicsSystems
{
    /// <summary>
    /// Runs the game's server code over a recorded match: the recorded inputs, RPCs and connection callbacks go in,
    /// and each tick's result is compared with the recorded snapshot. Every tick then continues from the recorded state, so one divergence doesn't cascade.
    /// </summary>
    internal sealed class ReplayResimulationLoop : IServerElympicsUpdateLoop, IReplayManipulatorClient
    {
        private readonly struct TimedRpc
        {
            public readonly long Tick;
            public readonly ElympicsRpcMessage Message;

            public TimedRpc(long tick, ElympicsRpcMessage message)
            {
                Tick = tick;
                Message = message;
            }
        }

        private readonly ElympicsServer _server;
        private readonly ElympicsBehavioursManager _behavioursManager;
        private readonly SnapshotReplayData _replay;
        private readonly IReplayManipulator? _manipulator;
        private readonly IElympicsMatchLifecycleSink? _lifecycleSink;
        private readonly string? _configuredReportPath;
        private readonly string? _replayPath;
        private readonly Guid _matchId;
        private readonly List<ElympicsInput> _inputs = new();
        private readonly List<StateDifference> _differences = new();
        private readonly int[] _players;
        private readonly ElympicsInput?[] _lastInputs;
        private readonly DispatchedCallbackRecord[] _callbacks;
        private readonly TimedRpc[] _rpcs;
        private readonly long _firstTick;
        private readonly long _lastTick;

        private int _callbackCursor;
        private int _rpcCursor;
        private bool _isPlaying = true;
        private bool _isStarted;
        private long? _pendingSeek;
        private bool _isReportWritten;
        private bool _isStopped;
        private bool _isIgnoredJumpReported;

        internal Action? BeforeReportWrite;

        public long Tick { get; private set; }

        public long? GameStartTick => _replay.GameStartTick;

        public bool Finished { get; private set; }

        public bool IsRunning => _isPlaying && !Finished;

        internal ReplayDivergenceReport Report { get; } = new();

        internal string? ReportPath { get; private set; }

        public ReplayResimulationLoop(
            ElympicsServer server,
            ElympicsBehavioursManager behavioursManager,
            SnapshotReplayData replay,
            IReplayManipulator? manipulator,
            IElympicsMatchLifecycleSink? lifecycleSink,
            string? configuredReportPath,
            string? replayPath)
        {
            _server = server;
            _behavioursManager = behavioursManager;
            _replay = replay;
            _manipulator = manipulator;
            _lifecycleSink = lifecycleSink;
            _configuredReportPath = configuredReportPath;
            _replayPath = replayPath;
            _matchId = replay.InitData.CollectorMatchData.MatchId ?? Guid.Empty;

            if (replay.Snapshots.Count == 0)
                throw new ElympicsException("The replay has no snapshots to play.");
            _firstTick = replay.Snapshots.Keys.Min();
            _lastTick = replay.Snapshots.Keys.Max();
            Tick = _firstTick == 0 ? 0 : _firstTick + 1;

            _players = replay.InitData.PlayerData.Select(x => (int)x.Player).ToArray();
            _lastInputs = new ElympicsInput?[_players.Length];
            _callbacks = (replay.DispatchedCallbacks ?? Array.Empty<DispatchedCallbackRecord>()).OrderBy(x => x.Tick).ToArray();
            _rpcs = CreateRpcTimeline(replay);
        }

        public void RecordEndGameCall(long tick, MatchEndReason reason) => Report.NoteGameCodeEndGame(tick, reason);

        public void SetIsPlaying(bool isPlaying)
        {
            if (isPlaying && !_isPlaying)
                _server.ResetTimer();
            _isPlaying = isPlaying;
        }

        public void SetSpeed(double speed) => _server.SetReplaySpeed(speed);

        public void JumpToTick(long tick)
        {
            if (_isStopped)
            {
                if (!_isIgnoredJumpReported)
                {
                    _isIgnoredJumpReported = true;
                    ElympicsLogger.LogWarning("The replay stopped on a state it could not install or serialize, so it ignores jumps.");
                }
                return;
            }
            if (!_isStarted && tick <= _firstTick)
            {
                _pendingSeek = null;
                return;
            }
            tick = Math.Clamp(tick, _firstTick, _lastTick);
            if (!_server.Initialized)
            {
                _pendingSeek = tick;
                return;
            }
            if (!_isStarted)
            {
                _pendingSeek = null;
                if (!Begin())
                    return;
            }
            _ = Install(tick);
        }

        public ElympicsSnapshot GenerateSnapshot()
        {
            if (!_isStarted && !Begin())
                return CreateStoppedSnapshot();
            if (_pendingSeek is { } seek)
            {
                _pendingSeek = null;
                if (!Install(seek))
                    return CreateStoppedSnapshot();
            }

            var hasThrown = false;
            try
            {
                SetBoundaryConditions();

                using (ElympicsMarkers.Elympics_ElympicsUpdateMarker.Auto())
                    _behavioursManager.ElympicsUpdate();
            }
            catch (Exception e)
            {
                hasThrown = true;
                if (Report.RecordException(Tick, e))
                    ElympicsLogger.LogException(e);
            }

            ElympicsSnapshot snapshot;
            try
            {
                snapshot = _behavioursManager.GetLocalSnapshot();
            }
            catch (Exception e)
            {
                Stop(Tick, e, ReplayDivergenceReport.SnapshotField, $"The re-simulated state at tick {Tick} could not be serialized.");
                return CreateStoppedSnapshot();
            }
            snapshot.Tick = Tick;
            if (!hasThrown)
                CompareWithRecording(snapshot);
            Report.NoteTickSimulated();
            return snapshot;
        }

        public void FinalizeTick(ElympicsSnapshot fullSnapshot)
        {
            if (_isStopped)
                return;
            var simulatedTick = Tick;
            try
            {
                ApplyRecorded(simulatedTick);
            }
            catch (Exception e)
            {
                Stop(simulatedTick, e);
                return;
            }
            Tick++;
            _manipulator?.SetCurrentTick(simulatedTick);
            if (Tick > _lastTick)
                Complete();
        }

        public void HandleRenderFrame(in RenderData renderData)
        { }

        private ElympicsSnapshot CreateStoppedSnapshot()
        {
            var snapshot = ElympicsSnapshot.CreateEmpty();
            snapshot.Tick = Tick;
            return snapshot;
        }

        private bool Begin()
        {
            _isStarted = true;
            if (_firstTick == 0)
            {
                ResetCursors(0);
                return true;
            }
            var pendingSeek = _pendingSeek;
            if (!Install(_firstTick))
                return false;
            return pendingSeek is not { } seek || Install(seek);
        }

        private bool Install(long tick)
        {
            _pendingSeek = null;
            var wasFinished = Finished;
            try
            {
                _server.ResetTimer();
                ApplyRecorded(tick);
                _behavioursManager.CommitVars();
            }
            catch (Exception e)
            {
                Stop(tick, e);
                return false;
            }
            Tick = tick + 1;
            Finished = false;
            Array.Clear(_lastInputs, 0, _lastInputs.Length);
            ResetCursors(Tick);
            if (GameStartTick is { } startTick && Tick <= startTick)
                _server.ResetGameStartReached();
            _manipulator?.SetCurrentTick(tick);
            if (Tick <= _lastTick)
                return true;
            if (wasFinished)
                Finished = true;
            else
                Complete();
            return true;
        }

        private void Stop(long tick, Exception exception) =>
            Stop(tick, exception, ReplayDivergenceReport.InstallField, $"The replay's recorded state at tick {tick} could not be installed.");

        private void Stop(long tick, Exception exception, string field, string reason)
        {
            _isStopped = true;
            _ = Report.RecordDivergence(tick, -1, string.Empty, exception.GetType().Name, -1, field, exception.Message, string.Empty, exception.ToString());
            Complete(reason);
        }

        private void ApplyRecorded(long tick)
        {
            if (!_replay.Snapshots.TryGetValue(tick, out var recorded))
                return;
            _behavioursManager.ApplySnapshot(recorded, ignoreTolerance: true);
            Physics.SyncTransforms();
#if UNITY_SERVER || UNITY_EDITOR
            Physics2D.SyncTransforms();
#endif
        }

        private void ResetCursors(long fromTick)
        {
            _callbackCursor = 0;
            while (_callbackCursor < _callbacks.Length && _callbacks[_callbackCursor].Tick < fromTick)
                _callbackCursor++;
            _rpcCursor = 0;
            while (_rpcCursor < _rpcs.Length && _rpcs[_rpcCursor].Tick < fromTick)
                _rpcCursor++;
        }

        private void SetBoundaryConditions()
        {
            _inputs.Clear();
            if (_server.IsGameStartedAt(Tick))
                CollectInputs();

            using (ElympicsMarkers.Elympics_ApplyingInputMarker.Auto())
                _behavioursManager.SetCurrentInputs(_inputs);

            while (_callbackCursor < _callbacks.Length && _callbacks[_callbackCursor].Tick == Tick)
            {
                var callback = _callbacks[_callbackCursor++];
                _server.QueueRecordedPlayerCallback(callback.Kind, ElympicsPlayer.FromIndex(callback.Player));
            }
            while (_rpcCursor < _rpcs.Length && _rpcs[_rpcCursor].Tick == Tick)
                _server.QueueRpcMessageFromServerToInvoke(_rpcs[_rpcCursor++].Message);

            _server.DispatchTickCallbacks();
            _server.NotifyGameStartedIfReached();
            _server.InvokeQueuedRpcMessages();
            _behavioursManager.CommitVars();
        }

        private void CollectInputs()
        {
            // Without an applied-input log (format 0.2.0), a tick without a recorded input repeats the last one, as the live server did.
            var isLegacy = _replay.AppliedInputsByTick == null;
            for (var i = 0; i < _players.Length; i++)
            {
                if (_replay.TryGetAppliedInput(Tick, _players[i], out var applied))
                {
                    _lastInputs[i] = applied.Input;
                    _inputs.Add(applied.Input);
                }
                else if (isLegacy && _lastInputs[i] is { } last)
                    _inputs.Add(last);
            }
        }

        private void CompareWithRecording(ElympicsSnapshot local)
        {
            if (!_replay.Snapshots.TryGetValue(Tick, out var recorded))
                return;

            if (!Report.IsReported(-1, -1, ReplayDivergenceReport.FactoryField) && !local.Factory.Equals(recorded.Factory))
                _ = Report.RecordDivergence(Tick, -1, "factory", string.Empty, -1, ReplayDivergenceReport.FactoryField, "differs", "recorded");

            var localData = local.Data;
            var recordedData = recorded.Data;
            if (localData == null || recordedData == null)
                return;

            foreach (var entry in localData)
            {
                if (!recordedData.TryGetValue(entry.Key, out var recordedBytes))
                {
                    ReportMissing(entry.Key, "present", "absent");
                    continue;
                }
                if (((ReadOnlySpan<byte>)entry.Value).SequenceEqual(recordedBytes))
                    continue;
                ReportDifferences(entry.Key, entry.Value, recordedBytes);
            }
            foreach (var id in recordedData.Keys)
                if (!localData.ContainsKey(id))
                    ReportMissing(id, "absent", "present");
        }

        private void ReportDifferences(int networkId, byte[] resimulated, byte[] recorded)
        {
            if (!_behavioursManager.TryGetBehaviour(networkId, out var behaviour))
            {
                ReportMissing(networkId, "present", "unknown behaviour");
                return;
            }
            _differences.Clear();
            try
            {
                if (behaviour.CollectStateDifferences(resimulated, recorded, _differences))
                    return;
            }
            catch (Exception e)
            {
                if (!Report.IsReported(networkId, -1, ReplayDivergenceReport.LayoutField))
                {
                    var detail = e is EndOfStreamException or ReadNotEnoughException ? null : e.ToString();
                    _ = Report.RecordDivergence(Tick, networkId, behaviour.gameObject.name, string.Empty, -1, ReplayDivergenceReport.LayoutField, $"{resimulated.Length} bytes", $"{recorded.Length} bytes", detail);
                }
                return;
            }
            foreach (var difference in _differences)
                if (!Report.IsReported(networkId, difference.ComponentIndex, difference.Field))
                    _ = Report.RecordDivergence(Tick, networkId, behaviour.gameObject.name, difference.Component, difference.ComponentIndex, difference.Field, difference.Value1, difference.Value2);
        }

        private void ReportMissing(int networkId, string resimulated, string recorded)
        {
            if (Report.IsReported(networkId, -1, ReplayDivergenceReport.MissingField))
                return;
            var name = _behavioursManager.TryGetBehaviour(networkId, out var behaviour) ? behaviour.gameObject.name : "unknown";
            _ = Report.RecordDivergence(Tick, networkId, name, string.Empty, -1, ReplayDivergenceReport.MissingField, resimulated, recorded);
        }

        private void Complete(string? failure = null)
        {
            if (Finished)
                return;
            Finished = true;
            if (!_isReportWritten)
            {
                _isReportWritten = true;
                ElympicsLogger.LogInfo(Report.FormatSummary());
                try
                {
                    BeforeReportWrite?.Invoke();
                    ReportPath = ReplayDivergenceReport.ResolvePath(_configuredReportPath, _replayPath, _matchId);
                    if (!Report.TryWrite(ReportPath, Report.FormatReport(_replay, _replayPath, _firstTick, _lastTick)))
                        failure ??= "The replay divergence report could not be written.";
                }
                catch (Exception e)
                {
                    ElympicsLogger.LogException(e);
                    failure ??= "The replay divergence report could not be written.";
                }
                if (failure != null)
                    _lifecycleSink?.MatchFailed(failure);
            }
            _lifecycleSink?.MatchEnded(_matchId);
        }

        private static TimedRpc[] CreateRpcTimeline(SnapshotReplayData replay)
        {
            if (replay.InvokedRpcs == null || replay.ReceivedRpcPackets == null)
                return Array.Empty<TimedRpc>();

            var packets = new Dictionary<(int Player, int Connection, ReplayChannel Channel, int Ordinal), ReceivedRpcPacketRecord>();
            foreach (var packet in replay.ReceivedRpcPackets)
                packets[(packet.Player, packet.Connection, packet.Channel, packet.Ordinal)] = packet;

            var timeline = new List<TimedRpc>();
            foreach (var invoked in replay.InvokedRpcs)
            {
                if (invoked.Outcome != RpcInvokeOutcome.Invoked
                    || !packets.TryGetValue((invoked.Player, invoked.Connection, invoked.Channel, invoked.Ordinal), out var packet)
                    || invoked.IndexInPacket < 0
                    || invoked.IndexInPacket >= packet.Messages.Length)
                    continue;
                timeline.Add(new TimedRpc(invoked.Tick, packet.Messages[invoked.IndexInPacket]));
            }
            return timeline.OrderBy(x => x.Tick).ToArray();
        }
    }
}
