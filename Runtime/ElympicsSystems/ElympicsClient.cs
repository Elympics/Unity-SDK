#nullable enable
using System;
using System.Collections.Generic;
using System.Threading;
using Elympics.AssemblyCommunicator;
using Elympics.AssemblyCommunicator.Events;
using Elympics.Core.Logger;
using Elympics.Cysharp.Threading.Tasks;
using Elympics.ElympicsSystems;
using Elympics.SnapshotAnalysis;
using MatchTcpClients.Synchronizer;
using UnityEngine;

namespace Elympics
{
    [DefaultExecutionOrder(ElympicsExecutionOrder.ElympicsClient)]
    public partial class ElympicsClient : ElympicsBase
    {
        [SerializeField] private bool connectOnStart = true;

        [SerializeField, Range(0, 60), Tooltip("In seconds")]
        private int networkConditionsLogInterval = 5;

        private const uint PredictionBlockedThreshold = 10;
        private ElympicsPlayer _player;
        public override ElympicsPlayer Player => _player;
        public override bool IsClient => true;
        public override bool IsReplay => _replay != null;
        public override double ReplaySpeed => ReplayControl?.Speed ?? 1;
        private Action<double>? _replaySpeedChanged;
        public override event Action<double> ReplaySpeedChanged
        {
            add => _replaySpeedChanged += value;
            remove => _replaySpeedChanged -= value;
        }

        private long _tick;
        public override long Tick => _tick;

        private volatile bool _started;
        private volatile bool _wasEverStarted;
        private volatile bool _reconnectResetPending;
        private Action? _onAuthenticatedAsSpectator;
        private ClientTickCalculatorNetworkDetailsToFile? _logToFile;
        internal IMatchConnectClient MatchConnectClient => _matchConnectClient ?? throw new ElympicsException("Elympics not initialized! Did you change ScriptExecutionOrder?");
        private IMatchConnectClient _matchConnectClient;

        internal const string ConnectOnStartFix = "Fix: connect only once. If Connect On Start is on, ElympicsClient already connects by itself: "
            + "remove the game's own connect call or turn Connect On Start off on the ElympicsClient.";

        internal const string NoClientConnectionMessage = "This Elympics instance has no client connection to open: "
            + "single player and game servers run the match without one. Fix: skip the connect call when this instance has no client connection, "
            + "or leave connecting to Connect On Start on the ElympicsClient.";

        private IMatchConnectClient GetMatchConnectClientToConnect() => _matchConnectClient ?? throw new ElympicsException(NoClientConnectionMessage);

        /// <summary>Disposes the match connection even if initialization did not finish. Safe to use in teardown, unlike <see cref="MatchConnectClient"/>.</summary>
        internal void DisposeMatchConnectClient() => _matchConnectClient?.Dispose();
        private IMatchClient _matchClient;

        // Prediction
        private IRoundTripTimeCalculator _roundTripTimeCalculator;
        private IClientTickSource _tickSource;
        private ReplayMatchClient? _replay;
        private long _lastMissingIdCheckTick = -1;
        private PredictionBuffer _predictionBuffer;

        private static readonly object LastReceivedSnapshotLock = new();
        private ElympicsSnapshot? _lastReceivedSnapshot;
        private long _latestReconciliationBaseSnapshotTick;
        private bool _hasReconciliationBase;
        private int _reanchoredCount;
        private int _replayedCount;
        private readonly ReconciliationRecord[] _recentReconciliations = new ReconciliationRecord[ClientDiagnostics.RecentReconciliationCapacity];
        private int _recordedReconciliationCount;

        /// <summary>The pause, speed and seek control of a replay played by this client. Null for a live match.</summary>
        internal ReplayTickSource? ReplayControl { get; private set; }

        internal ClientDiagnostics Diagnostics
        {
            get
            {
                var results = _tickSource?.Results;
                var rttTicks = results?.RttTicks ?? 0;
                var lastSnapshotTick = _hasReconciliationBase ? _latestReconciliationBaseSnapshotTick : -1;
                return new ClientDiagnostics(
                    rttTicks,
                    rttTicks * Config.TickDuration * 1000,
                    results?.CanPredict ?? false,
                    lastSnapshotTick,
                    lastSnapshotTick >= 0 ? Tick - lastSnapshotTick : null,
                    _reanchoredCount,
                    _replayedCount,
                    CopyRecentReconciliations());
            }
        }

        /// <returns>The recorded reconciliations, oldest first.</returns>
        private ReconciliationRecord[] CopyRecentReconciliations()
        {
            var capacity = _recentReconciliations.Length;
            var count = Math.Min(_recordedReconciliationCount, capacity);
            var records = new ReconciliationRecord[count];
            for (var i = 0; i < count; i++)
                records[i] = _recentReconciliations[(_recordedReconciliationCount - count + i) % capacity];
            return records;
        }

        private void RecordReconciliation(in ReconciliationRecord record)
        {
            _recentReconciliations[_recordedReconciliationCount % _recentReconciliations.Length] = record;
            _recordedReconciliationCount++;
        }
        private readonly ElympicsSnapshot _serverWorldState = ElympicsSnapshot.CreateEmpty();

        private enum ReadyState
        {
            NotRequested,
            Pending,
            Sent,
            /// <summary>Sent before a reconnect. The server may already have it, so it's resent without a tick.</summary>
            Resend,
        }

        private ReadyState _readyState;
        private bool _isClientHelloPending;
        private string _prefabRegistryHash = string.Empty;
        private long? _predictedGameStartTick;
        /// <summary>Set on the main thread from the server's messages. Fixed per match, so kept across <see cref="ResetForReconnect"/>.</summary>
        private long? _serverGameStartTick;
        private long? _startDelayTicks;

        private DateTime? _lastClientPrintNetworkConditions;
        private uint _currentTicksWithoutPrediction;
        private long _previousTick;
        private long _lastDelayedInputTick;

        private List<ElympicsInput> _inputList;

        private ElympicsBehaviourFirstSnapshotTracker _snapshotTracker;

        private readonly RxSnapshotTicksTracker _rxSnapshotTicksTracker = new(TimeSpan.FromSeconds(5));

        protected override double MaxUpdateTimeWarningThreshold => 1 / Config.MaxTickRate;

        private readonly LoggerConfig _logger = ElympicsLogger.WithElympicsGameService()
            .WithClass(typeof(ElympicsClient))
            .WithMonitoringEnabled();

        internal void InitializeInternal(
            ElympicsGameConfig elympicsGameConfig,
            IMatchConnectClient matchConnectClient,
            IMatchClient matchClient,
            InitialMatchPlayerDataGuid initialMatchPlayerData,
            ElympicsBehavioursManager elympicsBehavioursManager,
            int maxPlayerCount)
        {
            InitializeInternal(elympicsGameConfig, elympicsBehavioursManager);
            _rxSnapshotTicksTracker.Initialize(elympicsGameConfig.TicksPerSecond);
            _player = initialMatchPlayerData.Player;
            _matchConnectClient = matchConnectClient;
            _matchClient = matchClient;
            _replay = matchClient as ReplayMatchClient;
            _prefabRegistryHash = PrefabRegistry.Hash.ToString();
            _isClientHelloPending = (int)_player >= 0;
            elympicsBehavioursManager.InitializeInternal(this, maxPlayerCount);
            _roundTripTimeCalculator = new RoundTripTimeCalculator();
            _logToFile = new ClientTickCalculatorNetworkDetailsToFile();
            if (_replay != null)
            {
                ReplayPlayback.IsActive = true;
                _tick = -1;
                _serverWorldState.ResetToEmpty();
                _latestReconciliationBaseSnapshotTick = -1;
                ReplayControl = new ReplayTickSource(_replay, elympicsGameConfig);
                ReplayControl.Connect(JumpToReplayTick);
                ReplayControl.SpeedChanged += RaiseReplaySpeedChanged;
                _tickSource = ReplayControl;
            }
            else
                _tickSource = new ClientTickCalculator(_roundTripTimeCalculator, elympicsGameConfig);
            _predictionBuffer = new PredictionBuffer(elympicsGameConfig);
            _snapshotTracker = new ElympicsBehaviourFirstSnapshotTracker(elympicsBehavioursManager);

            SetupCallbacks();
            OnStandaloneClientInit(initialMatchPlayerData);

            _inputList = new List<ElympicsInput>(1);

            SetInitialized();

            if (connectOnStart)
                RunConnectAndJoinAsPlayer().Forget();
        }

        private async UniTaskVoid RunConnectAndJoinAsPlayer()
        {
            var logger = _logger.WithMethodName();
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(MatchToken, this.GetCancellationTokenOnDestroy());
            try
            {
                await UniTask.Yield(cts.Token);
                await ConnectAndJoinAsPlayerAsync(cts.Token);
                logger.LogInfo("Successfully connected to the game server.");
            }
            catch (OperationCanceledException)
            {
                logger.LogInfo("Connect and join was cancelled.");
            }
            catch (Exception) when (cts.IsCancellationRequested)
            {
                logger.LogInfo("Connect and join was interrupted by match teardown.");
            }
            catch (Exception e)
            {
                logger.LogException(new ElympicsException("Could not connect to the game server.", e));
            }
        }

        private void SetupCallbacks()
        {
            _matchClient.SnapshotReceived += OnSnapshotReceived;
            _matchClient.Synchronized += OnMatchClientSynchronized;
            _matchClient.RpcMessageListReceived += QueueRpcMessagesFromServerToInvoke;
            _matchClient.ServerHelloReceived += OnServerHelloReceived;
            _matchClient.GameStartReceived += OnGameStartReceived;
            _matchClient.StartDelayReceived += OnStartDelayReceived;
            _matchConnectClient.DisconnectedByServer += OnDisconnectedByServerHandler;
            _matchConnectClient.DisconnectedByClient += OnDisconnectedByClientHandler;
            _matchConnectClient.ConnectedWithSynchronizationData += OnConnectedWithSynchronizationData;
            _matchConnectClient.ConnectingFailed += OnConnectingFailed;
            _matchConnectClient.AuthenticatedUserMatchWithUserId += OnAuthenticated;
            _matchConnectClient.AuthenticatedUserMatchFailedWithError += OnAuthenticatedFailed;
            _onAuthenticatedAsSpectator = () => OnAuthenticated(Guid.Empty);
            _matchConnectClient.AuthenticatedAsSpectator += _onAuthenticatedAsSpectator;
            _matchConnectClient.AuthenticatedAsSpectatorWithError += OnAuthenticatedFailed;
            _matchConnectClient.MatchJoinedWithMatchInitData += OnMatchJoinedWithInitData;
            _matchConnectClient.MatchJoinedWithError += OnMatchJoinedFailed;
            _matchConnectClient.MatchEndedWithMatchId += OnMatchEnded;
        }

        private void OnConnectedWithSynchronizationData(TimeSynchronizationData data)
        {
            _roundTripTimeCalculator.OnSynchronized(data);
            RaiseRttReceived(data);
            RaiseReceivedStatsUpdated();
            OnConnected(data);
        }

        private void OnMatchClientSynchronized(TimeSynchronizationData data)
        {
            _roundTripTimeCalculator.OnSynchronized(data);
            OnSynchronized(data);
            RaiseRttReceived(data);
            RaiseReceivedStatsUpdated();
        }

        private void RaiseRttReceived(TimeSynchronizationData data) => CrossAssemblyEventBroadcaster.RaiseEvent(new RttReceived
        {
            rtt = (float)data.RoundTripDelay.TotalMilliseconds,
            tick = Tick,
        });

        private void RaiseReceivedStatsUpdated() => CrossAssemblyEventBroadcaster.RaiseEvent(_rxSnapshotTicksTracker.CurrentState);

        private void RaiseReplaySpeedChanged(double speed) => ReplayController.RaiseSafely(() => _replaySpeedChanged?.Invoke(speed));

        private void OnDestroy()
        {
            ReplayPlayback.RestoreTimeScale();

            if (_matchConnectClient != null)
            {
                _matchConnectClient.DisconnectedByServer -= OnDisconnectedByServerHandler;
                _matchConnectClient.DisconnectedByClient -= OnDisconnectedByClientHandler;
                _matchConnectClient.ConnectedWithSynchronizationData -= OnConnectedWithSynchronizationData;
                _matchConnectClient.ConnectingFailed -= OnConnectingFailed;
                _matchConnectClient.AuthenticatedUserMatchWithUserId -= OnAuthenticated;
                _matchConnectClient.AuthenticatedUserMatchFailedWithError -= OnAuthenticatedFailed;
                _matchConnectClient.AuthenticatedAsSpectator -= _onAuthenticatedAsSpectator;
                _matchConnectClient.AuthenticatedAsSpectatorWithError -= OnAuthenticatedFailed;
                _matchConnectClient.MatchJoinedWithMatchInitData -= OnMatchJoinedWithInitData;
                _matchConnectClient.MatchJoinedWithError -= OnMatchJoinedFailed;
                _matchConnectClient.MatchEndedWithMatchId -= OnMatchEnded;
            }

            if (_matchClient != null)
            {
                _matchClient.SnapshotReceived -= OnSnapshotReceived;
                _matchClient.Synchronized -= OnMatchClientSynchronized;
                _matchClient.RpcMessageListReceived -= QueueRpcMessagesFromServerToInvoke;
                _matchClient.ServerHelloReceived -= OnServerHelloReceived;
                _matchClient.GameStartReceived -= OnGameStartReceived;
                _matchClient.StartDelayReceived -= OnStartDelayReceived;
                _matchClient.Dispose();
            }

            _logToFile?.DeInit();
        }

        private void OnSnapshotReceived(ElympicsSnapshot elympicsSnapshot)
        {
            lock (LastReceivedSnapshotLock)
            {
                if (_replay == null || elympicsSnapshot.Tick > 0)
                    _rxSnapshotTicksTracker.Update(elympicsSnapshot.Tick);
                if (_lastReceivedSnapshot == null || _lastReceivedSnapshot.Tick < elympicsSnapshot.Tick)
                {
                    _lastReceivedSnapshot = elympicsSnapshot;
                    _matchClient.SetLastReceivedSnapshot(elympicsSnapshot.Tick);
                }
                if (_started || _reconnectResetPending)
                    return;
                if (_wasEverStarted)
                {
                    _reconnectResetPending = true;
                    Enqueue(() =>
                    {
                        if (this == null)
                            return; // MonoBehaviour destroyed during scene unload
                        _reconnectResetPending = false;
                        if (_started)
                            return;
                        ResetForReconnect();
                        StartClient();
                    });
                }
                else
                    StartClient();
            }
        }

        /// <remarks>Raised on the network thread. Handled on the main thread, in order, even before the client starts.</remarks>
        private void OnGameStartReceived(ElympicsGameStartMessage message) => Enqueue(() => ApplyServerGameStart(message.StartTick));

        /// <remarks>Only the first message can move a prediction: later ones are resends after a reconnect.</remarks>
        private void ApplyServerGameStart(long startTick)
        {
            var predictedStartTick = _serverGameStartTick is null ? _predictedGameStartTick : null;
            _serverGameStartTick = startTick;
            if (predictedStartTick is not { } predicted || predicted == startTick)
                return;
            _logger.WithMethodName().LogInfo($"The server moved the game start from the predicted tick {predicted} to {startTick}.");
            QueueTickCallback(() => ElympicsBehavioursManager.OnGameStartMoved(predicted, startTick));
        }

        private void OnStartDelayReceived(ElympicsStartDelayMessage message) => Enqueue(() => _startDelayTicks = message.DelayTicks);

        private void StartClient()
        {
            _started = true;
            _wasEverStarted = true;
            RequestRenderSnap();
        }

        private void StopClient() => _started = false;

        private void JumpToReplayTick(long tick)
        {
            if (_replay == null)
                return;
            if (!_replay.HasStarted)
            {
                _replay.RequestStartTick(tick);
                return;
            }
            var tickBeforeSeek = Tick;
            var snapWasPending = IsRenderSnapPending;
            ResetForReconnect();
            var delivered = _replay.SeekTo(tick);
            if (GameStartTick is { } startTick && Math.Min(tick, delivered) < startTick)
                ResetGameStartReached();
            _ = MergeAndReconcile(_lastReceivedSnapshot);
            if (!snapWasPending && delivered - tickBeforeSeek is 0 or 1)
                ClearRenderSnap();
            _started = true;
        }

        /// <summary>Logs once per network id a recorded snapshot holds state for, but the scene has no behaviour with. The scene differs from the one recorded.</summary>
        private void LogReplayedIdsMissingFromScene(ElympicsSnapshot? received)
        {
            if (_replay == null || received?.Data == null || received.Tick <= _lastMissingIdCheckTick)
                return;
            _lastMissingIdCheckTick = received.Tick;
            foreach (var (networkId, _) in received.Data)
            {
                if (ElympicsBehavioursManager.TryGetBehaviour(networkId, out _))
                    continue;
                var hasMetadata = _replay.TryGetMetadata(received.Tick, networkId, out var metadata);
                if (hasMetadata && !string.IsNullOrEmpty(metadata.PrefabName))
                    continue;
                if (!_replay.TryMarkMissingIdLogged(networkId))
                    continue;
                var name = hasMetadata ? $"\"{metadata.Name}\" " : string.Empty;
                _logger.WithMethodName().LogWarning($"The replay has state for the behaviour {name}with network ID {networkId}, but the scene has no such behaviour, so its state is not played. "
                    + "Fix: replay in the scene and game version the match was recorded with.");
            }
        }

        private void OnDisconnectedByServerHandler()
        {
            StopClient();
            OnDisconnectedByServer();
        }

        private void OnDisconnectedByClientHandler()
        {
            StopClient();
            OnDisconnectedByClient();
        }

        private void ResetForReconnect()
        {
            RequestRenderSnap();
            var log = _logger.WithMethodName();
            log.LogInfo("Resetting for reconnect...");

            ElympicsBehavioursManager.DestroyAllDynamicInstances();
            ElympicsBehavioursManager.ResetWorldAndReRegisterSceneObjects();

            _tick = -1;
            _lastReceivedSnapshot = null;
            _rxSnapshotTicksTracker.Clear();
            _latestReconciliationBaseSnapshotTick = -1;
            _hasReconciliationBase = false;
            _lastMissingIdCheckTick = -1;
            _reanchoredCount = 0;
            _replayedCount = 0;
            Array.Clear(_recentReconciliations, 0, _recentReconciliations.Length);
            _recordedReconciliationCount = 0;
            _serverWorldState.ResetToEmpty();
            if (_readyState == ReadyState.Sent)
                _readyState = ReadyState.Resend;
            _isClientHelloPending = (int)Player >= 0;
            // Once the predicted start has run, it stays the start tick until the server's arrives, which is reported as moved if it differs.
            if (!GameStartReached)
                _predictedGameStartTick = null;
            _currentTicksWithoutPrediction = 0;
            _previousTick = 0;
            _lastDelayedInputTick = 0;
            _lastClientPrintNetworkConditions = null;
            _inputList.Clear();

            _roundTripTimeCalculator = new RoundTripTimeCalculator();
            if (_replay == null)
                _tickSource = new ClientTickCalculator(_roundTripTimeCalculator, Config);
            _predictionBuffer = new PredictionBuffer(Config);
            _snapshotTracker = new ElympicsBehaviourFirstSnapshotTracker(ElympicsBehavioursManager);

            ResetRpcQueues();
            ResetTimer();

            log.LogInfo("Reconnect reset complete.");
        }

        protected override bool ShouldDoElympicsUpdate() => Initialized && _started;

        /// <remarks>
        /// Callbacks raised before the first snapshot run in the frame after they arrive, at "tick 0":
        /// a game may connect from one of them, and no tick can run before it connects.
        /// A started client whose prediction is blocked dispatches in its ticks.
        /// After a disconnect, they run every frame until the client restarts.
        /// </remarks>
        protected override bool ShouldDispatchWhileIdle() => true;

        private ReconciliationResult MergeAndReconcile(ElympicsSnapshot? receivedSnapshot)
        {
            _serverWorldState.MergeWithSnapshot(receivedSnapshot);

            _predictionBuffer.UpdateMinTick(_serverWorldState.Tick);

            ReconciliationResult reconciliationResult;
            using (ElympicsMarkers.Elympics_ReconcileLoopMarker.Auto())
                reconciliationResult = ReconcileIfRequired(_latestReconciliationBaseSnapshotTick == _serverWorldState.Tick
                    ? null
                    : _serverWorldState);
            _latestReconciliationBaseSnapshotTick = _serverWorldState.Tick;
            _hasReconciliationBase |= receivedSnapshot != null;
            if (reconciliationResult.Kind == ReconciliationResult.Outcome.Reanchored)
                _reanchoredCount++;
            else if (reconciliationResult.Kind == ReconciliationResult.Outcome.Replayed)
                _replayedCount++;
            return reconciliationResult;
        }

        internal override void ElympicsFixedUpdate()
        {
            // Before applying snapshots: a failing spawn mustn't keep the server from reporting a registry mismatch.
            SendClientHelloIfPending();
            _tickSource.PrepareTick(_previousTick);
            var receivedSnapshot = _lastReceivedSnapshot;
            var reconciliationResult = MergeAndReconcile(receivedSnapshot);

            _tickSource.CalculateNextTick(_serverWorldState.Tick, _previousTick, _lastDelayedInputTick, _serverWorldState.TickStartUtc, TickStartUtc, reconciliationResult);


            if (_tickSource.Results.CanPredict)
                using (ElympicsMarkers.Elympics_ProcessingInputMarker.Auto())
                    ProcessInput();

            SendBufferInput(Tick);
            if (_tickSource.Results.CanPredict)
                SendReadyIfPending(_tickSource.Results.CurrentTick);

            _snapshotTracker.ProcessNewSnapshot(_serverWorldState);

            if (_replay == null)
                CheckIfPredictionIsBlocked();


            using (ElympicsMarkers.Elympics_PredictionMarker.Auto())
                if (_tickSource.Results.CanPredict)
                {
                    _tick = _tickSource.Results.CurrentTick;

                    using (ElympicsMarkers.Elympics_ApplyUnpredictablePartOfSnapshotMarker.Auto())
                        ApplyUnpredictablePartOfSnapshot(_serverWorldState);

                    _snapshotTracker.InitializeNewBehaviours();

                    DispatchTickCallbacks();
                    InvokeQueuedRpcMessages();

                    using (ElympicsMarkers.Elympics_ApplyingInputMarker.Auto())
                        ApplyPredictedInput();

                    NotifyGameStartedIfReached();
                    ElympicsBehavioursManager.CommitVars();

                    using (ElympicsMarkers.Elympics_ElympicsUpdateMarker.Auto())
                        ElympicsBehavioursManager.ElympicsUpdate();

                    using (ElympicsMarkers.Elympics_ProcessSnapshotMarker.Auto())
                        ProcessSnapshot(Tick);

                    _previousTick = Tick;
                    ReplayControl?.ReportTick(Tick);
                }
                else
                    DispatchTickCallbacks();

            LogReplayedIdsMissingFromScene(receivedSnapshot);

            ElympicsUpdateDuration = 1 / _tickSource.Results.ElympicsUpdateTickRate;

            SendQueuedRpcMessages();

            LogNetworkConditionsInInterval();
            if (Config.DetailedNetworkLog)
                _logToFile?.LogNetworkDetailsToFile(_tickSource.Results);
        }

        protected override void ElympicsRenderUpdate(in RenderData renderData)
        {
            ElympicsBehavioursManager.Render(renderData);
            ReplayControl?.ReportRender();
        }

        private void CheckIfPredictionIsBlocked()
        {
            var rttMs = _tickSource.Results.RttTicks * Config.TickDuration * 1000;
            var lcoMs = _tickSource.Results.LcoTicks * Config.TickDuration * 1000;

            if (_tickSource.Results.CanPredict)
            {
                if (_currentTicksWithoutPrediction >= PredictionBlockedThreshold)
                {
                    ElympicsLogger.LogWarning($"Prediction unblocked after {_currentTicksWithoutPrediction} ticks. "
                        + $"Check your Internet connection. Current RTT: {rttMs} ms, LCO: {lcoMs} ms");
                    PredictionStateChanged(false, _tickSource.Results);
                }

                _currentTicksWithoutPrediction = 0;
                return;
            }

            if (++_currentTicksWithoutPrediction != PredictionBlockedThreshold)
                return;

            ElympicsLogger.LogWarning("Prediction is blocked, probably due to a lag spike. "
                + $"Check your Internet connection. Current RTT: {rttMs} ms, LCO: {lcoMs} ms");
            PredictionStateChanged(true, _tickSource.Results);
        }

        private void LogNetworkConditionsInInterval()
        {
            if (!ScriptingSymbols.IsElympicsDebug && !Config.DetailedNetworkLog)
                return;
            _lastClientPrintNetworkConditions ??= TickStartUtc;
            if (!((TickStartUtc - _lastClientPrintNetworkConditions.Value).TotalSeconds > networkConditionsLogInterval))
                return;
            var message = _tickSource.Results.ToString();
            var networkConditions = _tickSource.Results.ToJson();
            _lastClientPrintNetworkConditions = TickStartUtc;
            ElympicsLogger.WithMonitoringEnabled()
                .WithConsoleDisabled()
                .WithExtraContextEntry(nameof(networkConditions), networkConditions)
                .LogDebug(message);
            if (Config.DetailedNetworkLog)
                ElympicsLogger.LogInfo(message);
        }

        private void ProcessSnapshot(long predictionTick)
        {
            var snapshot = ElympicsBehavioursManager.GetLocalSnapshot();
            snapshot.Tick = predictionTick;
            _ = _predictionBuffer.AddSnapshotToBuffer(snapshot);
        }

        private void ProcessInput()
        {
            // A replay reads the recorded inputs in ApplyPredictedInput.
            if (_replay != null)
                return;

            ElympicsInput input;

            using (ElympicsMarkers.Elympics_GatheringClientInputMarker.Auto())
                input = ElympicsBehavioursManager.OnInputForClient();

            AddMetadataToInput(input);
            _lastDelayedInputTick = _tickSource.Results.DelayedInputTick;
            AddInputToSendBuffer(input);
            _ = _predictionBuffer.AddInputToBuffer(input);
        }

        private void AddMetadataToInput(ElympicsInput input)
        {
            input.Tick = _tickSource.Results.DelayedInputTick;
            input.Player = Player;
        }

        public override long? GameStartTick => _serverGameStartTick ?? _predictedGameStartTick;

        /// <remarks>Sent reliably on the next predicted tick, and again (without a tick) after each reconnect.</remarks>
        public override void MarkReady()
        {
            if ((int)Player >= 0 && _readyState == ReadyState.NotRequested)
                _readyState = ReadyState.Pending;
        }

        /// <summary>
        /// Sends the ready message with <paramref name="tick"/>, the tick being predicted, and predicts the start from it.
        /// With no tick if this client's reconciliation is set to Never, it hasn't received the start delay from the server yet,
        /// or it's a resend after a reconnect (a prediction from a later tick could start the game before the server does).
        /// </summary>
        internal void SendReadyIfPending(long tick)
        {
            switch (_readyState)
            {
                case ReadyState.Pending when Config.IsGameStartPredictable && _startDelayTicks is { } startDelay:
                    _matchClient.SendReady(tick);
                    _predictedGameStartTick = tick + startDelay;
                    break;
                case ReadyState.Pending:
                case ReadyState.Resend:
                    _matchClient.SendReady(null);
                    break;
                case ReadyState.NotRequested:
                case ReadyState.Sent:
                default:
                    return;
            }
            _readyState = ReadyState.Sent;
        }

        /// <remarks>Sent reliably once the tick loop runs, and again after each reconnect, so the server always gets to reply.</remarks>
        internal void SendClientHelloIfPending()
        {
            if (!_isClientHelloPending)
                return;
            _matchClient.SendClientHello(_prefabRegistryHash);
            _isClientHelloPending = false;
        }

        private void OnServerHelloReceived(ElympicsServerHelloMessage serverHello)
        {
            if (serverHello.PrefabRegistryHash != _prefabRegistryHash)
                _logger.WithMethodName().LogError($"The server's prefab registry (hash {serverHello.PrefabRegistryHash}) differs from this client's "
                    + $"(hash {_prefabRegistryHash}), so spawning a prefab the server doesn't know throws an \"unknown prefab ID\" exception. "
                    + PrefabRegistryLookup.RebuildFix);
        }

        private void AddInputToSendBuffer(ElympicsInput input) => _matchClient.AddInputToSendBuffer(input);

        private void SendBufferInput(long tick) => _matchClient.SendBufferInput(tick);

        internal override void SendRpcMessageList(ElympicsRpcMessageList rpcMessageList, bool reliable) =>
            _matchClient.SendRpcMessageList(rpcMessageList, reliable);

        private void ApplyPredictedInput()
        {
            _inputList.Clear();
            var currentTick = _tickSource.Results.CurrentTick;
            if (IsGameStartedAt(currentTick) && TryGetPredictedInput(currentTick, out var predictedInput))
                _inputList.Add(predictedInput);
            ElympicsBehavioursManager.SetCurrentInputs(_inputList);
        }

        private bool TryGetPredictedInput(long tick, out ElympicsInput input) =>
            _replay != null ? _replay.TryGetInput(tick, out input) : _predictionBuffer.TryGetInputFromBuffer(tick, out input);

        private void ApplyUnpredictablePartOfSnapshot(ElympicsSnapshot snapshot) => ElympicsBehavioursManager.ApplySnapshot(snapshot, ElympicsBehavioursManager.StatePredictability.Unpredictable);

        private ReconciliationResult ReconcileIfRequired(ElympicsSnapshot? receivedSnapshot)
        {
            if (receivedSnapshot == null)
                return ReconciliationResult.None;

            if (Config.ReconciliationFrequency == ElympicsGameConfig.ReconciliationFrequencyEnum.Never && _replay == null)
                return ReconciliationResult.None;

            var clientWasBehind = receivedSnapshot.Tick > Tick;
            var clientTick = Tick;

            ElympicsSnapshot? historySnapshot = null;
            ElympicsSnapshot newSnapshot;
            PredictionMismatch mismatch = default;

            switch (clientWasBehind)
            {
                case false when !_predictionBuffer.TryGetSnapshotFromBuffer(receivedSnapshot.Tick, out historySnapshot):
                    _logger.WithMethodName()
                        .LogWarning(
                            $"Snapshot for {receivedSnapshot.Tick} was already dropped from the prediction buffer. Skipping reconciliation check.\nPrediction buffer size: {Config.PredictionBufferSize}\nTotal prediction limit: {Config.TotalPredictionLimitInTicks}.");
                    return ReconciliationResult.None;
                case false
                    when ElympicsBehavioursManager.AreSnapshotsEqualOnPredictableBehaviours(historySnapshot, receivedSnapshot, out mismatch)
                         && Config.ReconciliationFrequency != ElympicsGameConfig.ReconciliationFrequencyEnum.OnEverySnapshot:
                    return ReconciliationResult.None;
                case true:
                    //TO DO: Forcing should be triggered by server which should send a full snapshot when forcing jump forward
                    //Not all snapshots sent by server contain data about all objects, so current implementation will only correctly set
                    //data for objects that happen to be in this snapshot
                    historySnapshot = receivedSnapshot;
                    newSnapshot = receivedSnapshot;
                    _previousTick = receivedSnapshot.Tick;
                    if (_replay == null)
                        _logger.WithMethodName().LogWarning($"Forcing reconciliation to tick {receivedSnapshot.Tick} as it is higher than current tick {Tick}.");
                    break;
                default:
                    newSnapshot = receivedSnapshot;
                    break;
            }

            ElympicsBehavioursManager.OnPreReconcile();

            _tick = receivedSnapshot.Tick;

            ElympicsBehavioursManager.ApplySnapshot(newSnapshot, ElympicsBehavioursManager.StatePredictability.Predictable, true);
            ElympicsBehavioursManager.ApplySnapshot(historySnapshot, ElympicsBehavioursManager.StatePredictability.Unpredictable, true);

            var startResimulation = receivedSnapshot.Tick + 1;
            var endResimulation = _previousTick;
            _tick = startResimulation;
            _snapshotTracker.ProcessNewSnapshot(receivedSnapshot);
            _snapshotTracker.InitializeNewBehaviours();
            ElympicsBehavioursManager.CommitVars();

            var currentSnapshot = ElympicsBehavioursManager.GetLocalSnapshot();
            currentSnapshot.Tick = receivedSnapshot.Tick;
            _ = _predictionBuffer.AddOrReplaceSnapshotInBuffer(currentSnapshot);

            using (ElympicsMarkers.Elympics_ResimulationkMarker.Auto())
                for (var resimulationTick = startResimulation; resimulationTick <= endResimulation; resimulationTick++)
                {
                    _tick = resimulationTick;
                    if (_predictionBuffer.TryGetSnapshotFromBuffer(resimulationTick, out historySnapshot))
                        ElympicsBehavioursManager.ApplySnapshot(historySnapshot, ElympicsBehavioursManager.StatePredictability.Unpredictable, true);
                    ElympicsBehavioursManager.CommitVars();

                    _inputList.Clear();
                    if (IsGameStartedAt(resimulationTick) && TryGetPredictedInput(resimulationTick, out var resimulatedInput))
                        _inputList.Add(resimulatedInput);
                    ElympicsBehavioursManager.SetCurrentInputs(_inputList);

                    using (ElympicsMarkers.Elympics_ElympicsUpdateMarker.Auto())
                        ElympicsBehavioursManager.ElympicsUpdate();

                    var newResimulatedSnapshot = ElympicsBehavioursManager.GetLocalSnapshot();
                    newResimulatedSnapshot.Tick = resimulationTick;
                    _ = _predictionBuffer.AddOrReplaceSnapshotInBuffer(newResimulatedSnapshot);
                }

            if (_replay != null)
                _tick = Math.Max(receivedSnapshot.Tick, endResimulation);
            ElympicsBehavioursManager.OnPostReconcile();
            if (clientWasBehind || mismatch.Cause != ReconciliationCause.None)
                RequestRenderSnap();
            var result = clientWasBehind
                ? ReconciliationResult.Reanchored(receivedSnapshot.Tick)
                : ReconciliationResult.Replayed();
            if (clientWasBehind)
                mismatch = new PredictionMismatch(ReconciliationCause.ClientBehind, null, null);
            else if (mismatch.Cause == ReconciliationCause.None)
                mismatch = new PredictionMismatch(ReconciliationCause.EverySnapshot, null, null);
            RecordReconciliation(new ReconciliationRecord(clientTick, receivedSnapshot.Tick, result.Kind, mismatch));
            return result;
        }

        private void PredictionStateChanged(bool isBlocked, ClientTickCalculatorNetworkDetails results) => ElympicsBehavioursManager.OnPredictionStatusChanged(isBlocked, results);

        private void ApplyFullSnapshot(ElympicsSnapshot receivedSnapshot)
        {
            _tick = receivedSnapshot.Tick;
            ElympicsBehavioursManager.ApplySnapshot(receivedSnapshot);
        }

        #region IElympics

        public override UniTask ConnectAndJoinAsPlayerAsync(CancellationToken ct) => GetMatchConnectClientToConnect().ConnectAndJoinAsPlayerAsync(ct);
        public override UniTask ConnectAndJoinAsSpectatorAsync(CancellationToken ct) => GetMatchConnectClientToConnect().ConnectAndJoinAsSpectatorAsync(ct);
        public override void Disconnect() => MatchConnectClient.Disconnect();

        #endregion
    }
}
