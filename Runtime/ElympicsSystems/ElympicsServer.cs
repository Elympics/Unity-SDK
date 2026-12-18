#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Elympics.Core;
using Elympics.Core.Logger;
using Elympics.ElympicsSystems;
using Elympics.SnapshotAnalysis;
using Elympics.SnapshotAnalysis.Serialization;
using UnityEngine;

namespace Elympics
{
    [DefaultExecutionOrder(ElympicsExecutionOrder.ElympicsServer)]
    public class ElympicsServer : ElympicsBase
    {
        private static readonly ElympicsPlayer ServerPlayer = ElympicsPlayer.World;

        private ElympicsPlayer _currentPlayer = ElympicsPlayer.Invalid;
        private bool _currentIsBot;

        public override ElympicsPlayer Player => _currentPlayer;
        public override bool IsServer => true;
        public override bool IsBot => _currentIsBot;
        public override bool IsClient => HandlingClientsInServer;
        public override long Tick => _serverElympicsUpdate.Tick;

        public override ReplayParams? Replay => _replayParams;
        private ReplayParams? _replayParams;

        private bool HandlingClientsInServer { get; set; }

        private ReplayResimulationLoop? _replayLoop;

        private bool _endGameRequested;
        private MatchEndReason _endReason;
        private bool _gameEnded;
        private ResultMatchPlayerDatas? _matchResult;
        private GameEngineAdapter? _gameEngineAdapter;
        private InitialMatchPlayerDatasGuid? _playerData;

        private SnapshotAnalysisCollector? _snapshotCollector;
        private IServerPlayerHandler _serverPlayerHandler = null!;
        private IServerElympicsUpdateLoop _serverElympicsUpdate = null!;
        private ElympicsSnapshotWithMetadata _currentSnapshot = null!;
        private ElympicsSnapshotWithMetadata? _previousSnapshot;
        private ElympicsScore? _score;
        private LoggerConfig _logger = ElympicsLogger.WithClass(typeof(ElympicsServer));

        private long? _gameStartTick;
        private DateTime? _gameStartUtc;
        private bool _clientsInServerReady;
        private ElympicsPlayer? _lastReadyPlayer;
        private long? _lastReadyTick;
        /// <summary>The start that the last ready player's ready message asked for, if the server moved it later because the message arrived late.</summary>
        private long? _movedRequestedStartTick;
        private bool _movedStartRpcIgnored;
        /// <summary>Players that got the start (delay) message since they last connected.</summary>
        private readonly HashSet<ElympicsPlayer> _gameStartSentTo = new();
        private readonly HashSet<ElympicsPlayer> _startDelaySentTo = new();
        private readonly List<ElympicsPlayer> _gameStartRecipients = new();
        private long? _rejoinDeadlineTick;
        private bool _preStartRpcIgnored;

        internal DateTime InitializedUtc { get; set; }
        internal DateTime? FirstHumanConnectedUtc { get; set; }
        internal HashSet<ElympicsPlayer> HumanPlayers { get; } = new();
        internal HashSet<ElympicsPlayer> ReadyPlayers { get; } = new();
        internal HashSet<ElympicsPlayer> ConnectedHumans { get; } = new();
        private readonly HashSet<ElympicsPlayer> _playersGreeted = new();

        internal void InitializeInternal(
            ElympicsGameConfig elympicsGameConfig,
            GameEngineAdapter gameEngineAdapter,
            ElympicsBehavioursManager elympicsBehavioursManager,
            IServerPlayerHandler playerHandler,
            SnapshotAnalysisCollector snapshotAnalysisCollector,
            IServerElympicsUpdateLoop serverElympicsUpdate,
            bool handlingClientsOverride = false)
        {
            _serverPlayerHandler = playerHandler;
            _snapshotCollector = snapshotAnalysisCollector;
            _serverElympicsUpdate = serverElympicsUpdate;
            _replayLoop = _serverElympicsUpdate as ReplayResimulationLoop;
            if (_replayLoop != null)
            {
                _replayParams = new ReplayParams();
                _gameStartTick = _replayLoop.GameStartTick;
            }
            InitializeInternal(elympicsGameConfig, elympicsBehavioursManager);
            SwitchBehaviourToServer();
            HandlingClientsInServer = handlingClientsOverride;
            _gameEngineAdapter = gameEngineAdapter;
            if (!IsReplay && snapshotAnalysisCollector is { IsRecording: true })
            {
                ReplayRecorder = snapshotAnalysisCollector;
                if (_gameEngineAdapter != null)
                    _gameEngineAdapter.ReplayRecorder = snapshotAnalysisCollector;
            }
            SetupCallbacks();
        }

        private void SetupCallbacks()
        {
            if (_gameEngineAdapter is null)
                return;
            _gameEngineAdapter.PlayerConnected += OnPlayerConnected;
            _gameEngineAdapter.PlayerDisconnected += OnPlayerDisconnected;
            _gameEngineAdapter.PlayerReadyReceived += OnPlayerReadyReceived;
            _gameEngineAdapter.ClientHelloReceived += OnClientHelloReceived;
            _gameEngineAdapter.ReceivedInitialMatchPlayerDatas += args => Enqueue(() =>
            {
                _playerData = args.Data;
                CreateScore(args.Data.Count);
                HumanPlayers.UnionWith(args.Data.Where(data => !data.IsBot).Select(data => data.Player));
                InitializedUtc = DateTime.UtcNow;
                if (!IsReplay)
                    LogMatchData(args.Data);
                _snapshotCollector?.Initialize(
                    Config,
                    _playerData,
                    new LatestMessagePackSerializer()
                );
                _logger.WithMethodName(nameof(_gameEngineAdapter.ReceivedInitialMatchPlayerDatas))
                    .LogDebug($"Received server seed: {args.Data.Seed?.ToString() ?? "none"}");
                ElympicsBehavioursManager.OnServerInit(args.Data);
                InitializeBotsAndClientInServer(args.Data);
                SetInitialized();
                args.OnInitialized();
            });
            _gameEngineAdapter.RpcMessageListReceived += QueueRpcMessagesToInvoke;
        }

        private void InitializeBotsAndClientInServer(InitialMatchPlayerDatasGuid data) => _serverPlayerHandler.InitializePlayersOnServer(data);

        protected override double MaxUpdateTimeWarningThreshold => IsReplay ? TickDuration : base.MaxUpdateTimeWarningThreshold;

        protected override bool ShouldDoElympicsUpdate() => Initialized && (_replayLoop?.IsRunning ?? true);

        private protected override bool ShouldContinueElympicsUpdates() => _replayLoop?.IsRunning ?? true;

        /// <remarks>Callbacks wait for the first tick. Once the game has ended, the rest run every frame.</remarks>
        protected override bool ShouldDispatchWhileIdle() => _gameEnded;

        internal override void ElympicsFixedUpdate()
        {
            ReplayRecorder?.DrainReceivedPackets(Tick);
            using (ElympicsMarkers.Elympics_GatheringClientInputMarker.Auto())
                _serverPlayerHandler.RetrieveInput(Tick);

            if (!IsReplay)
            {
                UpdateGameStart();
                SendStartMessages();
            }

            var snapshot = _serverElympicsUpdate.GenerateSnapshot();
            if (!IsReplay)
                TerminateIfPlayersLeft();
            _currentSnapshot = ElympicsBehavioursManager.AddMetadataToSnapshot(snapshot);
        }

        protected override void ElympicsRenderUpdate(in RenderData renderData) => _serverElympicsUpdate.HandleRenderFrame(renderData);

        protected override void ElympicsLateFixedUpdate()
        {
            // TickEndUtc is set only once ElympicsFixedUpdate has returned: stamp and capture the snapshot here,
            // or it carries the end time of the previous tick.
            _currentSnapshot.TickEndUtc = TickEndUtc;
            using (ElympicsMarkers.Elympics_SnapshotCollector.Auto())
                _snapshotCollector?.CaptureSnapshot(_previousSnapshot, _currentSnapshot);
            _previousSnapshot = _currentSnapshot;

            if (IsReplay)
                DiscardQueuedRpcMessages();
            else
            {
                SendQueuedRpcMessages();
                _score?.SubmitIfEnabled(forceSend: _endGameRequested);
            }
            _serverElympicsUpdate.FinalizeTick(_currentSnapshot);
            if (_endGameRequested)
            {
                _endGameRequested = false;
                _gameEnded = true;
                SetDeInitialized();
                _snapshotCollector?.RecordMatchEnd(_endReason);
                _snapshotCollector?.Dispose();
                _gameEngineAdapter?.EndGame(ResolveMatchResult(_matchResult));
            }

            if (_gameEngineAdapter is null)
                return;
            foreach (var (_, inputBuffer) in _gameEngineAdapter.PlayerInputBuffers)
                inputBuffer.UpdateMinTick(Tick);
        }

        private void UpdateGameStart()
        {
            if (_gameStartTick.HasValue || _endGameRequested)
                return;

            if (_clientsInServerReady)
                ScheduleGameStart(Tick + Config.GameStartDelayTicks);
            else if (ReadyPlayers.Count == HumanPlayers.Count)
                ScheduleGameStart(CalculateStartTickFromLastReady());
            else if (FirstHumanConnectedUtc is { } firstConnectedUtc)
                EndGameIfReadyTimedOut(firstConnectedUtc);
            else
                EndGameIfNoPlayerTimedOut();
        }

        /// <summary>
        /// Counts from the tick of the last ready message, so that its sender can predict the start (see <see cref="ElympicsStartDelayMessage"/>).
        /// Never earlier than the delay from the current tick, so that a late message doesn't start the game in the past.
        /// Never later than that plus <see cref="ElympicsGameConfig.PredictionHorizonTicks"/>, which bounds a far-future tick.
        /// </summary>
        private long CalculateStartTickFromLastReady()
        {
            var delay = Config.GetStartDelayTicks(HumanPlayers.Count, _lastReadyTick.HasValue);
            var earliest = Tick + delay;
            if (_lastReadyTick is not { } readyTick)
                return earliest;
            var requested = readyTick + delay;
            if (requested < earliest)
            {
                _logger.LogInfo($"The last ready message (tick {readyTick}) arrived {Tick - readyTick} ticks late. Starting the game at tick {earliest} instead of {requested}.");
                _movedRequestedStartTick = requested;
                return earliest;
            }
            return Math.Min(requested, earliest + Config.PredictionHorizonTicks);
        }

        /// <summary>The one human player who isn't ready, while its client can still predict the start; null otherwise.</summary>
        private ElympicsPlayer? FindLastNotReadyPlayer()
        {
            if (_gameStartTick.HasValue || IsLocalMode || !Config.IsGameStartPredictable || HumanPlayers.Count - ReadyPlayers.Count != 1)
                return null;
            foreach (var player in HumanPlayers)
                if (!ReadyPlayers.Contains(player))
                    return player;
            return null;
        }

        /// <remarks>Local modes have no remote clients: their clients read <see cref="GameStartTick"/> from this instance.</remarks>
        private void SendStartMessages()
        {
            if (_gameEngineAdapter is null || HandlingClientsInServer)
                return;
            if (_gameStartTick is { } startTick)
            {
                _gameStartRecipients.Clear();
                foreach (var player in ConnectedHumans)
                    if (_gameStartSentTo.Add(player))
                        _gameStartRecipients.Add(player);
                if (_gameStartRecipients.Count > 0)
                    _gameEngineAdapter.SendGameStartToPlayers(new ElympicsGameStartMessage { StartTick = startTick }, _gameStartRecipients);
            }
            else if (FindLastNotReadyPlayer() is { } lastNotReadyPlayer && ConnectedHumans.Contains(lastNotReadyPlayer) && _startDelaySentTo.Add(lastNotReadyPlayer))
            {
                var delayTicks = Config.GetStartDelayTicks(HumanPlayers.Count, true);
                _gameEngineAdapter.SendStartDelayToPlayer(new ElympicsStartDelayMessage { DelayTicks = delayTicks }, lastNotReadyPlayer);
            }
        }

        private void ScheduleGameStart(long startTick)
        {
            _gameStartTick = startTick;
            if (_snapshotCollector != null)
                _snapshotCollector.GameStartTick = startTick;
            _logger.LogInfo($"All players are ready. The game starts at tick {_gameStartTick} (current tick: {Tick}).");
        }

        private void EndGameIfNoPlayerTimedOut()
        {
            if (!HasElapsed(InitializedUtc, Config.NoPlayerTimeoutSeconds))
                return;
            _logger.LogError($"Ending the match without a result, because no player connected within {Config.NoPlayerTimeoutSeconds} s "
                + $"(see {nameof(ElympicsGameConfig)}.{nameof(ElympicsGameConfig.NoPlayerTimeoutSeconds)}).");
            RequestEndGame(null, MatchEndReason.NoPlayerJoined);
        }

        private void EndGameIfReadyTimedOut(DateTime firstConnectedUtc)
        {
            if (!HasElapsed(firstConnectedUtc, Config.ReadyTimeoutSeconds))
                return;
            var notReady = string.Join(", ", HumanPlayers.Where(player => !ReadyPlayers.Contains(player)));
            var localModeHint = HandlingClientsInServer
                ? $" In single player, {nameof(IInitializable)}.{nameof(IInitializable.InitializedByServer)}() never runs (no client receives snapshots), "
                + "so a call placed only there never happens."
                : "";
            _logger.LogError($"Ending the match without a result, because not all players were ready within {Config.ReadyTimeoutSeconds} s from the first connection. "
                + $"Not ready: {notReady}. Fix: call {nameof(IElympics)}.{nameof(MarkReady)}() on every player client from a player action.{localModeHint}");
            RequestEndGame(null, MatchEndReason.ReadyTimeout);
        }

        private static bool HasElapsed(DateTime sinceUtc, float seconds) => (DateTime.UtcNow - sinceUtc).TotalSeconds >= seconds;

        private protected override void OnGameStarted(long startTick)
        {
            _logger.LogInfo($"Game started at tick {startTick}.");
            var gameStartUtc = TickStartUtc - TimeSpan.FromSeconds((Tick - startTick) * (double)TickDuration);
            _gameStartUtc = gameStartUtc;
            _score?.Start(gameStartUtc);
            base.OnGameStarted(startTick);
        }

        /// <remarks>
        /// The last ready player's client predicts the start, so its RPCs from the start tick on can arrive before (or with) its ready message.
        /// A start scheduled later is after the current tick, so only RPCs sent after it are held, and only within a client's prediction lead.
        /// </remarks>
        internal override bool ShouldHoldPlayerRpc(ElympicsRpcMessage rpcMessage) =>
            !IsReplay && !IsLocalMode && rpcMessage.Sender >= 0 && !_gameStartTick.HasValue
            && rpcMessage.SentOnTick > Tick && rpcMessage.SentOnTick <= Tick + Config.PredictionHorizonTicks;

        internal override bool ShouldIgnorePlayerRpc(ElympicsRpcMessage rpcMessage)
        {
            if (IsReplay || IsGameStartedAt(rpcMessage.SentOnTick))
                return false;
            if (IsSentFromMovedRequestedStart(rpcMessage))
            {
                if (!_movedStartRpcIgnored)
                {
                    _movedStartRpcIgnored = true;
                    _logger.LogInfo($"Ignoring RPCs of player {_lastReadyPlayer} sent from tick {_movedRequestedStartTick}, the start its late ready message asked for, "
                        + $"until the actual start (tick {GameStartTick}), which that message moved later.");
                }
                return true;
            }
            if (!_preStartRpcIgnored)
            {
                _preStartRpcIgnored = true;
                _logger.LogWarning($"Ignoring player RPCs sent before the game start (first: player {ElympicsPlayer.FromIndexExtended(rpcMessage.Sender)}, tick {rpcMessage.SentOnTick}). "
                    + $"Check {nameof(IElympics)}.{nameof(IElympics.IsGameStarted)} before calling them.");
            }
            return true;
        }

        private bool IsSentFromMovedRequestedStart(ElympicsRpcMessage rpcMessage) =>
            _movedRequestedStartTick is { } requestedStartTick && _lastReadyPlayer is { } player
            && rpcMessage.Sender == (int)player && rpcMessage.SentOnTick >= requestedStartTick;

        internal ResultMatchPlayerDatas? ResolveMatchResult(ResultMatchPlayerDatas? result)
        {
            if (!GameStartReached)
            {
                if (result != null)
                    _logger.LogWarning("The match result was ignored, because the match ended before it started. Sending no result.");
                return null;
            }
            if (result != null || _score == null)
                return result;

            result = new ResultMatchPlayerDatas();
            for (var i = 0; i < _playerData!.Count; i++)
                result.Add(new ResultMatchPlayerData { MatchmakerData = new[] { _score.GetScore(i) }, GameEngineData = Array.Empty<byte>() });
            return result;
        }

        /// <summary>Sets how many recorded ticks run per tick duration of wall time.</summary>
        internal void SetReplaySpeed(double speed) => ElympicsUpdateDuration = TickDuration / Math.Max(speed, 0.01);

        /// <summary>Runs a recorded connection callback at the dispatch point of the next tick, as the live one did.</summary>
        internal void QueueRecordedPlayerCallback(ReplayCallbackKind kind, ElympicsPlayer player)
        {
            if (kind == ReplayCallbackKind.PlayerConnected)
                QueueTickCallback(() => ElympicsBehavioursManager.OnPlayerConnected(player));
            else
                QueueTickCallback(() => ElympicsBehavioursManager.OnPlayerDisconnected(player));
        }

        private void OnPlayerReadyReceived(ElympicsPlayer player, long? tick) => Enqueue(() => AddReadyPlayer(player, tick));

        internal void AddReadyPlayer(ElympicsPlayer player, long? tick)
        {
            if (!HumanPlayers.Contains(player) || !ReadyPlayers.Add(player))
                return;
            _lastReadyPlayer = player;
            _lastReadyTick = tick;
            _logger.LogInfo(tick.HasValue
                ? $"Player {player} is ready (tick {tick})."
                : $"Player {player} is ready (no tick: its client doesn't predict the game start, hadn't received the start delay yet, or resent it after a reconnect).");
        }

        /// <remarks>Answered once per connection, so a client can't flood the log or the channel.</remarks>
        private void OnClientHelloReceived(ElympicsPlayer player, ElympicsClientHelloMessage clientHello) => Enqueue(() =>
        {
            if (!_playersGreeted.Add(player))
                return;
            var serverHash = PrefabRegistry.Hash.ToString();
            var clientHash = clientHello.PrefabRegistryHash;
            if (clientHash != serverHash)
                _logger.LogError($"The prefab registry of player {player} ({(IsHash128String(clientHash) ? $"hash {clientHash}" : "an invalid hash")}) "
                    + $"differs from the server's (hash {serverHash}), so spawning a prefab that player doesn't know throws an \"unknown prefab ID\" exception "
                    + $"on their client. {PrefabRegistryLookup.RebuildFix}");
            _gameEngineAdapter!.SendServerHelloToPlayer(new ElympicsServerHelloMessage { PrefabRegistryHash = serverHash }, player);
        });

        private static bool IsHash128String(string? value)
        {
            if (value is not { Length: 32 })
                return false;
            foreach (var character in value)
                if (!Uri.IsHexDigit(character))
                    return false;
            return true;
        }

        private void OnPlayerConnected(ElympicsPlayer player)
        {
            QueueTickCallback(() =>
            {
                ReplayRecorder?.RecordDispatchedCallback(Tick, ReplayCallbackKind.PlayerConnected, (int)player);
                ElympicsBehavioursManager.OnPlayerConnected(player);
            });
            Enqueue(() =>
            {
                // A rejoin from another client (e.g. a refreshed browser tab) can arrive without a disconnect.
                _ = _playersGreeted.Remove(player);
                if (!HumanPlayers.Contains(player))
                    return;
                _ = ConnectedHumans.Add(player);
                // A rejoin can replace a connection whose disconnect is never reported, so a new connection gets the start messages again.
                _ = _gameStartSentTo.Remove(player);
                _ = _startDelaySentTo.Remove(player);
                FirstHumanConnectedUtc ??= DateTime.UtcNow;
            });
        }

        private void OnPlayerDisconnected(ElympicsPlayer player)
        {
            QueueTickCallback(() =>
            {
                ReplayRecorder?.RecordDispatchedCallback(Tick, ReplayCallbackKind.PlayerDisconnected, (int)player);
                ElympicsBehavioursManager.OnPlayerDisconnected(player);
            });
            Enqueue(() =>
            {
                _ = ConnectedHumans.Remove(player);
                _ = _playersGreeted.Remove(player);
                _ = _gameStartSentTo.Remove(player);
                _ = _startDelaySentTo.Remove(player);
            });
        }

        /// <summary>Ends the match once players have left (see <see cref="ElympicsGameConfig.TerminateWhenPlayersLeave"/>) and haven't rejoined in time.</summary>
        private void TerminateIfPlayersLeft()
        {
            if (HandlingClientsInServer || !GameStartReached || _endGameRequested)
                return;

            var havePlayersLeft = HumanPlayers.Count > 0 && Config.TerminateWhenPlayersLeave switch
            {
                TerminationOption.Any => ConnectedHumans.Count < HumanPlayers.Count,
                TerminationOption.All => ConnectedHumans.Count == 0,
                _ => false,
            };

            if (havePlayersLeft)
                EndGameIfRejoinTimedOut();
            else
                CancelRejoinDeadline();
        }

        private void EndGameIfRejoinTimedOut()
        {
            if (_rejoinDeadlineTick is null)
            {
                _rejoinDeadlineTick = Tick + Config.RejoinTimeoutTicks;
                if (Config.RejoinTimeoutTicks > 0)
                    _logger.LogWarning($"{Config.TerminateWhenPlayersLeave} players left. The match ends in {Config.RejoinTimeoutSeconds} s unless they rejoin.");
            }
            if (Tick < _rejoinDeadlineTick)
                return;
            _logger.LogWarning($"Ending the match, because {Config.TerminateWhenPlayersLeave} players left "
                + $"(see {nameof(ElympicsGameConfig)}.{nameof(ElympicsGameConfig.TerminateWhenPlayersLeave)}).");
            RequestEndGame(null, Config.RejoinTimeoutTicks > 0 ? MatchEndReason.RejoinTimeout : MatchEndReason.PlayersLeft);
        }

        private void CancelRejoinDeadline()
        {
            if (_rejoinDeadlineTick is null)
                return;
            _rejoinDeadlineTick = null;
            _logger.LogInfo("Players rejoined, so the match goes on.");
        }

        private static void LogMatchData(InitialMatchPlayerDatasGuid data)
        {
            var humans = data.Count(x => !x.IsBot);
            var sb = new StringBuilder()
                .AppendLine($"Game initialized for {data.Count} players (including {data.Count - humans} bots).");
            foreach (var playerData in data)
                _ = sb.AppendLine($"Player {playerData.UserId} {(playerData.IsBot ? "Bot" : "Human")} room {playerData.RoomId} teamIndex {playerData.TeamIndex}");
            ElympicsLogger.LogInfo(sb.ToString());
        }

        private protected void CreateScore(int playerCount)
        {
            _score = new ElympicsScore(playerCount, GetGameplayTime);
            _score.PlayerScoreUpdated += SubmitIntermediateScore;
        }

        private TimeSpan GetGameplayTime(int playerIndex, DateTime currentTime) =>
            currentTime - (GameStartUtc ?? throw new InvalidOperationException("The game has not started yet"));

        private void SubmitIntermediateScore(int playerIndex, float score, string metadata, DateTime utcTime, TimeSpan gameplayTime)
        {
            if (!IsReplay)
                _gameEngineAdapter?.SubmitIntermediateScore(score, ElympicsPlayer.FromIndex(playerIndex), metadata, utcTime, gameplayTime);
        }

        internal override void SendRpcMessageList(ElympicsRpcMessageList rpcMessageList, bool reliable) =>
            _gameEngineAdapter?.BroadcastDataToPlayers(rpcMessageList, reliable);

        //TODO refactor this.... ~kpieta 2025-02-27
        internal void SwitchBehaviourToServer()
        {
            _currentPlayer = ServerPlayer;
            _currentIsBot = true;
        }

        internal void SwitchBehaviourToBot(ElympicsPlayer player)
        {
            _currentPlayer = player;
            _currentIsBot = true;
        }

        internal void SwitchBehaviourToClient(ElympicsPlayer player)
        {
            _currentPlayer = player;
            _currentIsBot = false;
        }

        #region IElympics

        public override void EndGame(ResultMatchPlayerDatas? result = null) => RequestEndGame(result, MatchEndReason.GameCode);

        private void RequestEndGame(ResultMatchPlayerDatas? result, MatchEndReason reason)
        {
            if (_replayLoop != null)
            {
                _replayLoop.RecordEndGameCall(Tick, reason);
                return;
            }
            if (_gameEnded)
            {
                _logger.LogWarning("EndGame was called after the game had ended. Ignored.");
                return;
            }
            _endGameRequested = true;
            _matchResult = result;
            _endReason = reason;
        }

        public override ElympicsScore Score => Initialized ? _score! : throw new InvalidOperationException("Not initialized");

        public override DateTime? GameStartUtc => _gameStartUtc;

        public override long? GameStartTick => _gameStartTick;

        /// <remarks>Only in local modes, where the server simulates the clients: marks all players ready, even before server init. Otherwise a no-op.</remarks>
        public override void MarkReady()
        {
            if (HandlingClientsInServer)
                _clientsInServerReady = true;
        }

        #endregion

        private void OnDestroy()
        {
            // Also on an aborted match, where EndGame (the other place disposing it) never runs.
            _snapshotCollector?.Dispose();
            if (_score != null)
                _score.PlayerScoreUpdated -= SubmitIntermediateScore;
            if (_gameEngineAdapter == null)
                return;
            _gameEngineAdapter.PlayerConnected -= OnPlayerConnected;
            _gameEngineAdapter.PlayerDisconnected -= OnPlayerDisconnected;
            _gameEngineAdapter.PlayerReadyReceived -= OnPlayerReadyReceived;
            _gameEngineAdapter.ClientHelloReceived -= OnClientHelloReceived;
            _gameEngineAdapter.RpcMessageListReceived -= QueueRpcMessagesToInvoke;
        }
    }
}
