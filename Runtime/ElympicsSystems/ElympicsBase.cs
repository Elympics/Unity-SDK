using System;
using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using Elympics.Communication.Models.Public;
using Elympics.Core;
using Elympics.Core.Logger;
using Elympics.Cysharp.Threading.Tasks;
using Elympics.SnapshotAnalysis;
using MatchTcpClients.Synchronizer;
using UnityEngine;

namespace Elympics
{
    public abstract class ElympicsBase : MonoBehaviour, IElympics
    {
        internal ElympicsBehavioursManager ElympicsBehavioursManager;
        /// <summary>Cancelled when <see cref="ElympicsMatchLauncher"/> tears the match down. None if the scene is not launcher-driven.</summary>
        internal CancellationToken MatchToken { get; set; }

        [Tooltip("Attach GameObjects that you want to be destroyed together with this system")]
        [SerializeField]
        private GameObject[] linkedLogic;

        internal readonly ElympicsRpcMessageList RpcMessagesToSendReliable = new();
        internal readonly ElympicsRpcMessageList RpcMessagesToSendUnreliable = new();

        private static readonly object RpcMessagesToInvokeLock = new();
        internal readonly ElympicsRpcMessageList RpcMessagesToInvoke = new();
        private readonly List<ElympicsRpcMessage> _rpcMessagesToInvokeInCurrentTick = new();
        private readonly ConcurrentQueue<Action> _tickCallbacks = new();

        private readonly Stopwatch _elympicsUpdateStopwatch = new();
        private double _timer;
        private protected bool IsRenderSnapPending { get; private set; }

        private DateTime _previousUtcForDeltaTime = DateTime.UtcNow;
        private double MaxDeltaTime => 3 * TickDuration;

        protected virtual double MaxUpdateTimeWarningThreshold => ElympicsUpdateDuration;
        internal DateTime TickStartUtc { get; set; }
        internal DateTime TickEndUtc { get; set; }

        private long _lastSeenTick = long.MinValue;
        /// <summary>When an update last saw <see cref="Tick"/> change. Stays behind while ticks keep failing.</summary>
        internal DateTime TickLastAdvancedUtc { get; private set; }
        internal ElympicsGameConfig Config { get; private set; }

        private ElympicsPrefabRegistry _prefabRegistry;

        /// <summary>The prefabs this match can instantiate. Loaded on first use, unless set before.</summary>
        internal ElympicsPrefabRegistry PrefabRegistry
        {
            get => _prefabRegistry ? _prefabRegistry : _prefabRegistry = ElympicsPrefabRegistry.LoadOrCreateEmpty();
            set => _prefabRegistry = value;
        }

        internal CallContext CurrentCallContext { get; private set; } = CallContext.None;
        internal double ElympicsUpdateDuration { get; private protected set; }

        internal bool Initialized { get; private set; }

        protected void SetInitialized()
        {
            Initialized = true;
            ElympicsLogger.LogInfo($"{nameof(ElympicsBase)} ({GetType().Name}) initialized successfully for player ID: {Player}");
        }

        protected void SetDeInitialized()
        {
            Initialized = false;
            ElympicsLogger.LogInfo($"{nameof(ElympicsBase)} ({GetType().Name}) DeInitialized for player ID: {Player}");
        }

        internal void InitializeInternal(ElympicsGameConfig elympicsGameConfig, ElympicsBehavioursManager elympicsBehavioursManager)
        {
            ElympicsLogger.LogInfo($"Initializing {nameof(ElympicsBase)} ({GetType().Name})...");
            ElympicsBehavioursManager = elympicsBehavioursManager;
            Config = elympicsGameConfig;
            ElympicsUpdateDuration = TickDuration;
            _previousUtcForDeltaTime = DateTime.UtcNow;
        }

        internal void SetPermanentCallContext(CallContext callContext) => CurrentCallContext = callContext;
        internal TemporaryCallContext SetTemporaryCallContext(CallContext callContext) => new(callContext, this);

        public void Destroy()
        {
            foreach (var linkedLogicObject in linkedLogic)
                DestroyImmediate(linkedLogicObject);
            DestroyImmediate(gameObject);
        }

        private void Update()
        {
            if (!ShouldDoElympicsUpdate())
            {
                if (ShouldDispatchWhileIdle())
                    DispatchTickCallbacks();
                return;
            }

            var currentUtc = DateTime.UtcNow;
            if (Tick != _lastSeenTick)
            {
                _lastSeenTick = Tick;
                TickLastAdvancedUtc = currentUtc;
            }
            _timer += CalculateDeltaBasedOnUtcNow(currentUtc);

            _elympicsUpdateStopwatch.Stop();
            LogFixedUpdateThrottle();

            var elympicsUpdateCalled = false;
            while (_timer >= ElympicsUpdateDuration && ShouldContinueElympicsUpdates())
            {
                _timer -= ElympicsUpdateDuration;

                _elympicsUpdateStopwatch.Reset();
                _elympicsUpdateStopwatch.Start();

                // Calculate ideal tick start time based on what's left in timer
                TickStartUtc = currentUtc.Subtract(TimeSpan.FromSeconds(_timer));
                ElympicsFixedUpdate();

                _elympicsUpdateStopwatch.Stop();
                TickEndUtc = TickStartUtc + _elympicsUpdateStopwatch.Elapsed;
                LogElympicsTickThrottle();

                ElympicsLateFixedUpdate();
                elympicsUpdateCalled = true;
            }
            var alpha = _timer / ElympicsUpdateDuration;
            var renderData = new RenderData
            {
                Alpha = Convert.ToSingle(alpha),
                FirstFrame = elympicsUpdateCalled,
                Snap = IsRenderSnapPending,
            };
            ElympicsRenderUpdate(renderData);
            IsRenderSnapPending = false;
            _elympicsUpdateStopwatch.Reset();
            _elympicsUpdateStopwatch.Start();
        }

        private double CalculateDeltaBasedOnUtcNow(DateTime currentUtc)
        {
            var deltaTime = (currentUtc - _previousUtcForDeltaTime).TotalSeconds;
            deltaTime = Math.Min(deltaTime, MaxDeltaTime);
            _previousUtcForDeltaTime = currentUtc;
            return deltaTime;
        }

        internal void InvokeQueuedRpcMessages()
        {
            _rpcMessagesToInvokeInCurrentTick.Clear();
            lock (RpcMessagesToInvokeLock)
                for (var i = RpcMessagesToInvoke.Count - 1; i >= 0; i--)
                {
                    if (RpcMessagesToInvoke[i].ExecuteNotBeforeTick > Tick || ShouldHoldPlayerRpc(RpcMessagesToInvoke[i]))
                        continue;
                    _rpcMessagesToInvokeInCurrentTick.Insert(0, RpcMessagesToInvoke[i]);
                    RpcMessagesToInvoke.RemoveAt(i);
                }
            foreach (var rpcMessage in _rpcMessagesToInvokeInCurrentTick)
            {
                // Online, only player RPCs have a player as their sender.
                // In local mode, the sender doesn't show the direction, so player RPCs are filtered when captured (ElympicsBehaviour.OnRpcCaptured).
                if (IsLocalMode || rpcMessage.Sender < 0 || !ShouldIgnorePlayerRpc(rpcMessage))
                {
                    if (TryGetBehaviour(rpcMessage.NetworkId, out var behaviour))
                    {
                        ReplayRecorder?.RecordRpcInvoked(Tick, rpcMessage, RpcInvokeOutcome.Invoked);
                        behaviour.OnRpcInvoked(ElympicsPlayer.FromIndexExtended(rpcMessage.Sender), rpcMessage.MethodId, rpcMessage.Arguments);
                    }
                    else
                        ReplayRecorder?.RecordRpcInvoked(Tick, rpcMessage, RpcInvokeOutcome.BehaviourMissing);
                }
                else
                    ReplayRecorder?.RecordRpcInvoked(Tick, rpcMessage, RpcInvokeOutcome.Ignored);
            }
        }

        /// <summary>Set by the server to record what happens for the replay.</summary>
        internal SnapshotAnalysisCollector? ReplayRecorder { get; set; }

        internal virtual bool ShouldIgnorePlayerRpc(ElympicsRpcMessage rpcMessage) => false;

        /// <summary>Keeps the RPC queued, because <see cref="ShouldIgnorePlayerRpc"/> can't decide on it yet.</summary>
        internal virtual bool ShouldHoldPlayerRpc(ElympicsRpcMessage rpcMessage) => false;

        internal void DiscardQueuedRpcMessages()
        {
            RpcMessagesToSendReliable.Clear();
            RpcMessagesToSendUnreliable.Clear();
        }

        internal void SendQueuedRpcMessages()
        {
            var totalRpcs = RpcMessagesToSendReliable.Count + RpcMessagesToSendUnreliable.Count;
            if (totalRpcs == 0)
            {
                ElympicsLogger.LogTrace($"No RPCs to send for Player: {Player} Tick: {Tick}, skipping...");
                return;
            }

            ElympicsLogger.LogTrace($"Sending {totalRpcs} RPCs for Player: {Player} Tick: {Tick}");
            if (RpcMessagesToSendReliable.Count > 0)
            {
                ReplayRecorder?.RecordSentRpcs(Tick, true, RpcMessagesToSendReliable);
                SendRpcMessageList(RpcMessagesToSendReliable, true);
                RpcMessagesToSendReliable.Clear();
            }

            if (RpcMessagesToSendUnreliable.Count > 0)
            {
                ReplayRecorder?.RecordSentRpcs(Tick, false, RpcMessagesToSendUnreliable);
                SendRpcMessageList(RpcMessagesToSendUnreliable, false);
                RpcMessagesToSendUnreliable.Clear();
            }
        }

        [Serializable]
        private struct FixedUpdateThrottle
        {
            public long tick;
            public float tickDurationMs;
            public float dynamicTickDurationMs;
            public float totalFixedUpdateMs;
            public float totalFixedUpdatePercent;
            public int percentThreshold;
        }

        private void LogFixedUpdateThrottle()
        {
            if (!ScriptingSymbols.IsElympicsDebug && !Config.DetailedNetworkLog)
                return;
            if (_elympicsUpdateStopwatch.Elapsed.TotalSeconds > MaxUpdateTimeWarningThreshold * 1.9)
            {
                var message = GetFixedUpdateThrottleMessage(_elympicsUpdateStopwatch.Elapsed.TotalMilliseconds, 190, out var fixedUpdateThrottle);
                if (Config.DetailedNetworkLog)
                    ElympicsLogger.LogError(message);
                ElympicsLogger.WithMonitoringEnabled()
                    .WithConsoleDisabled()
                    .WithExtraContextEntry(nameof(fixedUpdateThrottle), JsonUtility.ToJson(fixedUpdateThrottle))
                    .LogDebug(message);
            }
            else if (_elympicsUpdateStopwatch.Elapsed.TotalSeconds > MaxUpdateTimeWarningThreshold * 1.2)
            {
                var message = GetFixedUpdateThrottleMessage(_elympicsUpdateStopwatch.Elapsed.TotalMilliseconds, 120, out var fixedUpdateThrottle);
                if (Config.DetailedNetworkLog)
                    ElympicsLogger.LogWarning(message);
                ElympicsLogger.WithMonitoringEnabled()
                    .WithConsoleDisabled()
                    .WithExtraContextEntry(nameof(fixedUpdateThrottle), JsonUtility.ToJson(fixedUpdateThrottle))
                    .LogDebug(message);
            }
        }

        private string GetFixedUpdateThrottleMessage(double elapsedMs, int percent, out FixedUpdateThrottle fixedUpdateThrottle)
        {
            var tickDurationMs = Config.TickDuration * 1000;
            var dynamicTickDurationMs = (float)MaxUpdateTimeWarningThreshold * 1000;
            fixedUpdateThrottle = new FixedUpdateThrottle
            {
                tick = Tick,
                tickDurationMs = tickDurationMs,
                dynamicTickDurationMs = dynamicTickDurationMs,
                totalFixedUpdateMs = (float)elapsedMs,
                totalFixedUpdatePercent = (float)(elapsedMs / dynamicTickDurationMs),
                percentThreshold = percent,
            };
            return $"Throttle on tick {Tick}! Total fixed update time {elapsedMs:F} ms, more than {percent}% time of {tickDurationMs:F} ms tick";
        }

        [Serializable]
        private struct TickThrottle
        {
            public long tick;
            public float tickDurationMs;
            public float dynamicTickDurationMs;
            public float actualTickDurationMs;
            public float actualTickDurationPercent;
            public int percentThreshold;
        }

        private void LogElympicsTickThrottle()
        {
            if (!ScriptingSymbols.IsElympicsDebug && !Config.DetailedNetworkLog)
                return;
            if (_elympicsUpdateStopwatch.Elapsed.TotalSeconds > MaxUpdateTimeWarningThreshold)
            {
                var message = GetElympicsTickThrottleMessage(_elympicsUpdateStopwatch.Elapsed.TotalMilliseconds, 100, out var tickThrottle);
                ElympicsLogger.LogError(message);
                ElympicsLogger.WithMonitoringEnabled()
                    .WithConsoleDisabled()
                    .WithExtraContextEntry(nameof(tickThrottle), JsonUtility.ToJson(tickThrottle))
                    .LogDebug(message);
            }
            else if (_elympicsUpdateStopwatch.Elapsed.TotalSeconds > MaxUpdateTimeWarningThreshold * 0.66)
            {
                var message = GetElympicsTickThrottleMessage(_elympicsUpdateStopwatch.Elapsed.TotalMilliseconds, 66, out var tickThrottle);
                ElympicsLogger.LogWarning(message);
                ElympicsLogger.WithMonitoringEnabled()
                    .WithConsoleDisabled()
                    .WithExtraContextEntry(nameof(tickThrottle), JsonUtility.ToJson(tickThrottle))
                    .LogDebug(message);
            }
        }

        private string GetElympicsTickThrottleMessage(double elapsedMs, int percent, out TickThrottle tickThrottle)
        {
            var tickDurationMs = Config.TickDuration * 1000;
            var dynamicTickDurationMs = (float)MaxUpdateTimeWarningThreshold * 1000;
            tickThrottle = new TickThrottle
            {
                tick = Tick,
                tickDurationMs = tickDurationMs,
                dynamicTickDurationMs = dynamicTickDurationMs,
                actualTickDurationMs = (float)elapsedMs,
                actualTickDurationPercent = (float)(elapsedMs / dynamicTickDurationMs),
                percentThreshold = percent,
            };
            return $"Throttle on tick {Tick}! Total elympics tick time {elapsedMs:F} ms, more than {percent}% time of {tickDurationMs:F} ms tick";
        }

        public bool TryGetBehaviour(int networkId, out ElympicsBehaviour elympicsBehaviour) =>
            ElympicsBehavioursManager.TryGetBehaviour(networkId, out elympicsBehaviour);

        protected virtual bool ShouldDoElympicsUpdate() => true;
        /// <summary>Checked before each tick of a frame.</summary>
        private protected virtual bool ShouldContinueElympicsUpdates() => true;
        internal abstract void ElympicsFixedUpdate();

        internal void QueueRpcMessageToSend(ElympicsRpcMessage rpcMessage, bool reliable) => (reliable ? RpcMessagesToSendReliable : RpcMessagesToSendUnreliable).Add(rpcMessage);
        internal abstract void SendRpcMessageList(ElympicsRpcMessageList rpcMessageList, bool reliable);

        internal void QueueRpcMessagesFromServerToInvoke(ElympicsRpcMessageList rpcMessageList) =>
            QueueRpcMessagesToInvoke(rpcMessageList);
        internal void QueueRpcMessageFromServerToInvoke(ElympicsRpcMessage rpcMessage) =>
            QueueRpcMessageToInvoke(rpcMessage);
        protected void QueueRpcMessagesToInvoke(ElympicsRpcMessageList rpcMessageList)
        {
            lock (RpcMessagesToInvokeLock)
                RpcMessagesToInvoke.AddRange(rpcMessageList);
        }
        protected void QueueRpcMessageToInvoke(ElympicsRpcMessage rpcMessage)
        {
            lock (RpcMessagesToInvokeLock)
                RpcMessagesToInvoke.Add(rpcMessage);
        }

        protected virtual void ElympicsLateFixedUpdate()
        { }

        protected virtual void ElympicsRenderUpdate(in RenderData renderData) { }

        private protected void RequestRenderSnap() => IsRenderSnapPending = true;

        private protected void ClearRenderSnap() => IsRenderSnapPending = false;

        #region ClientCallbacks

        protected void OnStandaloneClientInit(InitialMatchPlayerDataGuid data) => QueueTickCallback(() => ElympicsBehavioursManager.OnStandaloneClientInit(data));
        protected void OnSynchronized(TimeSynchronizationData data) => QueueTickCallback(() => ElympicsBehavioursManager.OnSynchronized(data));
        protected void OnDisconnectedByServer() => QueueTickCallback(ElympicsBehavioursManager.OnDisconnectedByServer);
        protected void OnDisconnectedByClient() => QueueTickCallback(ElympicsBehavioursManager.OnDisconnectedByClient);
        protected void OnConnected(TimeSynchronizationData data) => QueueTickCallback(() => ElympicsBehavioursManager.OnConnected(data));
        protected void OnConnectingFailed() => QueueTickCallback(ElympicsBehavioursManager.OnConnectingFailed);
        protected void OnAuthenticated(Guid userId) => QueueTickCallback(() => ElympicsBehavioursManager.OnAuthenticated(userId));
        protected void OnAuthenticatedFailed(string errorMessage) => QueueTickCallback(() => ElympicsBehavioursManager.OnAuthenticatedFailed(errorMessage));
        protected void OnMatchJoinedWithInitData(MatchInitialData matchInitData) => QueueTickCallback(() => ElympicsBehavioursManager.OnMatchJoinedWithInitData(matchInitData));
        protected void OnMatchEnded(Guid matchId) => QueueTickCallback(() => ElympicsBehavioursManager.OnMatchEnded(matchId));
        protected void OnMatchJoinedFailed(string errorMessage) => QueueTickCallback(() => ElympicsBehavioursManager.OnMatchJoinedFailed(errorMessage));

        #endregion

        /// <summary>Called from network threads. Runs <paramref name="action"/> on the main thread in the next Update, before any script's Update.</summary>
        /// <remarks>For SDK state only. Game callbacks go through <see cref="QueueTickCallback"/>.</remarks>
        protected void Enqueue(Action action) => MainThread.Post(action, MatchToken, this);

        /// <summary>Called from any thread. Runs <paramref name="callback"/> at the dispatch point of the next tick, before its RPCs (a client tick with blocked prediction dispatches too, but runs no RPCs), or in the next frame without ticks (see <see cref="ShouldDispatchWhileIdle"/>).</summary>
        protected void QueueTickCallback(Action callback) => _tickCallbacks.Enqueue(callback);

        /// <summary>The dispatch point: runs the game callbacks queued so far. Called once per tick, never while reconciling.</summary>
        /// <remarks>Callbacks queued meanwhile wait for the next dispatch. A throwing callback doesn't stop the next one; a cancelled match drops them.</remarks>
        internal void DispatchTickCallbacks()
        {
            var token = MatchToken;
            for (var count = _tickCallbacks.Count; count > 0 && _tickCallbacks.TryDequeue(out var callback); count--)
            {
                if (token.IsCancellationRequested)
                    continue;
                try
                {
                    callback();
                }
                catch (Exception e)
                {
                    ElympicsLogger.LogException(e);
                }
            }
        }

        /// <summary>Whether a frame without ticks runs the queued callbacks.</summary>
        protected virtual bool ShouldDispatchWhileIdle() => false;

        /// <summary>Resets the time accumulator so the next ElympicsFixedUpdate fires fresh after reconnect.</summary>
        internal void ResetTimer()
        {
            _timer = 0;
            _previousUtcForDeltaTime = DateTime.UtcNow;
        }

        /// <summary>Discards all pending and queued RPC messages. Called during reconnect reset.</summary>
        internal void ResetRpcQueues()
        {
            RpcMessagesToSendReliable.Clear();
            RpcMessagesToSendUnreliable.Clear();
            lock (RpcMessagesToInvokeLock)
                RpcMessagesToInvoke.Clear();
        }

        #region IElympics

        public virtual ElympicsPlayer Player => ElympicsPlayer.Invalid;

        public virtual bool IsBot => false;
        public virtual bool IsServer => false;
        public virtual bool IsClient => false;

        public virtual bool IsReplay => false;
        public virtual double ReplaySpeed => 1;
        public virtual event Action<double> ReplaySpeedChanged
        {
            add { }
            remove { }
        }
        public bool IsClientOrBot => IsClient || IsBot;
        internal bool IsLocalMode => IsServer && IsClient; // assuming there is only one client (and Unlimited Bots Work)
        internal bool IsBotOnServer => IsServer && IsBot;

        public float TickDuration => Config.TickDuration;
        public int TicksPerSecond => Config.TicksPerSecond;

        public abstract long Tick { get; }

        #region Game start

        public virtual void MarkReady() { }

        public virtual long? GameStartTick => null;

        public bool IsGameStarted => IsGameStartedAt(Tick);

        internal bool IsGameStartedAt(long tick) => GameStartTick is { } startTick && tick >= startTick;

        /// <summary>Latched once the start tick has run, unlike <see cref="IsGameStarted"/>, which compares against the already advanced <see cref="Tick"/>.</summary>
        internal bool GameStartReached { get; private set; }

        internal void ResetGameStartReached() => GameStartReached = false;

        /// <summary>Calls <see cref="IGameStartHandler.OnGameStarted"/> once per instance, on the first tick from <see cref="GameStartTick"/> on.</summary>
        internal void NotifyGameStartedIfReached()
        {
            if (GameStartReached || !IsGameStarted)
                return;
            GameStartReached = true;
            OnGameStarted(GameStartTick!.Value);
        }

        private protected virtual void OnGameStarted(long startTick) => ElympicsBehavioursManager.OnGameStarted(startTick);

        #endregion

        #region Client

        public virtual UniTask ConnectAndJoinAsPlayerAsync(CancellationToken ct) => throw new SupportedOnlyByClientException(ElympicsClient.NoClientConnectionMessage);
        public virtual UniTask ConnectAndJoinAsSpectatorAsync(CancellationToken ct) => throw new SupportedOnlyByClientException(ElympicsClient.NoClientConnectionMessage);

        public virtual IEnumerator ConnectAndJoinAsPlayer(Action<bool> connectedCallback, CancellationToken ct) =>
            WrapConnectTask(ConnectAndJoinAsPlayerAsync(ct), connectedCallback).ToCoroutine();

        public virtual IEnumerator ConnectAndJoinAsSpectator(Action<bool> connectedCallback, CancellationToken ct) =>
            WrapConnectTask(ConnectAndJoinAsSpectatorAsync(ct), connectedCallback).ToCoroutine();

        private static async UniTask WrapConnectTask(UniTask connectTask, Action<bool> callback)
        {
            try
            {
                await connectTask;
                callback?.Invoke(true);
            }
            catch (OperationCanceledException)
            {
                ElympicsLogger.LogInfo("Connect and join was cancelled.");
                callback?.Invoke(false);
            }
            catch (Exception e)
            {
                ElympicsLogger.LogException(e);
                callback?.Invoke(false);
            }
        }

        public virtual void Disconnect() => throw new SupportedOnlyByClientException();

        #endregion

        #region Server

        public virtual ElympicsScore Score => throw new SupportedOnlyByServerException();

        public virtual DateTime? GameStartUtc => throw new SupportedOnlyByServerException();

        public virtual void EndGame(ResultMatchPlayerDatas result = null) => throw new SupportedOnlyByServerException();

        #endregion

        #endregion

        internal enum CallContext
        {
            None,
            RpcInvoking,
            ValueChanged,
            ElympicsUpdate,
            Initialize,
        }

        internal readonly ref struct TemporaryCallContext
        {
            private readonly CallContext _originalCallContext;
            private readonly ElympicsBase _elympicsBase;

            public TemporaryCallContext(CallContext temporaryCallContext, ElympicsBase elympicsBase)
            {
                _elympicsBase = elympicsBase;
                _originalCallContext = _elympicsBase.CurrentCallContext;
                _elympicsBase.CurrentCallContext = temporaryCallContext;
            }

            public void Dispose() => _elympicsBase.CurrentCallContext = _originalCallContext;
        }
    }
}
