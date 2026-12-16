using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using Elympics.Communication.Models.Public;
using Elympics.Core.Logger;
using Elympics.Mappers;
using Elympics.Replication;
using JetBrains.Annotations;
using MatchTcpClients.Synchronizer;
using UnityEngine;

namespace Elympics
{
    /// <summary>
    /// Used for object state synchronization. Allows scripts attached to the object to implement interfaces inheriting from <see cref="IObservable"/>.
    /// </summary>
    [ExecuteInEditMode]
    public sealed class ElympicsBehaviour : MonoBehaviour, IEquatable<ElympicsBehaviour>
    {
        internal const int UndefinedNetworkId = -1;
        private const int DefaultAbsenceTickParameter = 0;

        internal static readonly string NetworkIdPropertyName = nameof(networkId);
        [SerializeField] private int networkId = UndefinedNetworkId;
        [SerializeField] internal ElympicsPlayer predictableFor = ElympicsPlayer.World;
        [SerializeField] internal bool isUpdatableForNonOwners;
        [SerializeField] internal ElympicsPlayer visibleFor = ElympicsPlayer.All;
        [SerializeField] internal ReplicationPriority replicationPriority = ReplicationPriority.Normal;
        [SerializeField] internal int netUpdateIntervalInTicks = 1;
        [SerializeField] internal bool instantiable;

        private ElympicsComponentsContainer _componentsContainer;

        internal RpcMethodsContainer RpcMethods { get; } = new();
        private bool _isReconciling;
        private bool _isInvokingRpc;

        private List<ElympicsVar> _backingFields;
        private Dictionary<ElympicsVar, string> _backingFieldsNames;
        private List<(string, List<ElympicsVar>)> _backingFieldsByComponents;

        internal bool HasAnyState => _componentsContainer.Observables.Length > 0;
        internal bool HasAnyInput => _componentsContainer.InputHandler != null;

        public int NetworkId
        {
            get => networkId;
            internal set => networkId = value;
        }

        /// Decides if the RPC should be invoked instantly in the current instance instead of requesting it over network.
        /// <param name="properties">Configuration of the RPC method.</param>
        /// <param name="methodInfo">The RPC method called.</param>
        /// <remarks>Called from IL code injected by Elympics Weaver into RPC methods.</remarks>
        [UsedImplicitly(ImplicitUseKindFlags.Access)]
#pragma warning disable IDE0060
        public bool ShouldRpcBeInvokedInstantly(ElympicsRpcProperties properties, MethodInfo methodInfo)
#pragma warning restore IDE0060
        {
            if (_isReconciling)
            {
                ElympicsLogger.LogWarning($"RPC {methodInfo.Name} will not be invoked during reconciliation.");
                return false;
            }

            if (!_isInvokingRpc)
                return false;
            _isInvokingRpc = false;
            return true;
        }

        private bool ShouldRpcBeCapturedToInvoke(ElympicsRpcProperties properties) =>
            ElympicsBase.IsLocalMode
            || (ElympicsBase.IsBotOnServer && properties.Direction == ElympicsRpcDirection.PlayerToServer);

        /// Decides if the RPC should be captured and queued to be requested over network or invoked later locally.
        /// <param name="properties">Configuration of the RPC method.</param>
        /// <param name="methodInfo">The RPC method called.</param>
        /// <remarks>Called from IL code injected by Elympics Weaver into RPC methods.</remarks>
        [UsedImplicitly(ImplicitUseKindFlags.Access)]
#pragma warning disable IDE0060
        public bool ShouldRpcBeCaptured(ElympicsRpcProperties properties, MethodInfo methodInfo)
#pragma warning restore IDE0060
        {
            if (_isReconciling)
            {
                ElympicsLogger.LogWarning($"RPC {methodInfo.Name} will not be captured during reconciliation.");
                return false;
            }

            if (_isInvokingRpc)
                return false;
            if (ShouldRpcBeCapturedToInvoke(properties))
                return true;
            if ((properties.Direction == ElympicsRpcDirection.PlayerToServer
                    && !(ElympicsBase.IsClient || ElympicsBase.IsBot))
                || (properties.Direction == ElympicsRpcDirection.ServerToPlayers && !ElympicsBase.IsServer))
                throw new RpcDirectionMismatchException(properties, methodInfo);
            return true;
        }

        /// Captures the RPC and queues it to be requested over network or invoked later locally.
        /// <param name="properties">Configuration of the RPC method.</param>
        /// <param name="methodInfo">The RPC method called.</param>
        /// <param name="target">The object that owns the RPC method.</param>
        /// <param name="arguments">Call arguments.</param>
        /// <remarks>Called from IL code injected by Elympics Weaver into RPC methods.</remarks>
        [UsedImplicitly(ImplicitUseKindFlags.Access)]
#pragma warning disable IDE0060
        public void OnRpcCaptured(ElympicsRpcProperties properties, MethodInfo methodInfo, object target, params object[] arguments)
#pragma warning restore IDE0060
        {
            var rpcMethod = new RpcMethod(methodInfo, target);
            var methodId = RpcMethods.GetIdOf(rpcMethod);
            var scheduledTick = properties.WaitForTick ? ElympicsBase.Tick : 0;
            var rpcMessage = new ElympicsRpcMessage
            {
                NetworkId = NetworkId,
                MethodId = methodId,
                Arguments = arguments,
                Sender = (int)Elympics.Player,
                SentOnTick = ElympicsBase.Tick,
                ExecuteNotBeforeTick = scheduledTick,
            };
            if (ShouldRpcBeCapturedToInvoke(properties))
            {
                if (ElympicsBase.IsLocalMode && properties.Direction == ElympicsRpcDirection.PlayerToServer && ElympicsBase.ShouldIgnorePlayerRpc(rpcMessage))
                    return;
                ElympicsBase.QueueRpcMessageFromServerToInvoke(rpcMessage);
            }
            else
                ElympicsBase.QueueRpcMessageToSend(rpcMessage, properties.Reliable);

        }

        /// Invokes the RPC.
        /// <param name="sender">The player that sent the RPC. <see cref="ElympicsPlayer.World"/> in case of server-to-player RPCs.</param>
        /// <param name="methodId">The ID of the RPC method called.</param>
        /// <param name="arguments">Call arguments.</param>
        /// <remarks>This is NOT called from IL code injected by Elympics Weaver into RPC methods.</remarks>
        internal void OnRpcInvoked(ElympicsPlayer sender, ushort methodId, params object[] arguments)
        {
            var (rpcMethod, rpcMethodDetails) = RpcMethods[methodId];
            _isInvokingRpc = true;
            try
            {
                using (ElympicsBase.SetTemporaryCallContext(ElympicsBase.CallContext.RpcInvoking))
                    rpcMethod.Call(rpcMethodDetails, arguments, new RpcMetadata(sender));
            }
            finally
            {
                _isInvokingRpc = false;
            }
        }

        public string PrefabName { get; internal set; }

        public ElympicsPlayer PredictableFor
        {
            get => predictableFor;
            internal set => predictableFor = value;
        }

        /// <summary>
        /// Provides Elympics-specific game instance data and methods.
        /// </summary>
        [PublicAPI]
        public IElympics Elympics => ElympicsBase;

        internal ElympicsBase ElympicsBase { get; private set; }
        public bool IsPredictableTo(ElympicsPlayer player) => predictableFor == ElympicsPlayer.All || player == predictableFor || player == ElympicsPlayer.World;
        public bool IsOwnedBy(ElympicsPlayer player) => IsPredictableTo(player);
        internal bool IsVisibleTo(ElympicsPlayer player)
        {
            // World (server) can always see everything
            if (player == ElympicsPlayer.World)
                return true;

            // If replication world is initialized and entity is registered, use bitmask
            var world = ElympicsWorld.Current;
            if (world != null)
            {
                var playerIdx = (int)player;
                if (playerIdx >= 0)
                {
                    var d = world.GetDenseIndex(networkId);
                    if (d >= 0)
                        return (world.InterestMask[d] & (1u << playerIdx)) != 0;
                }
            }

            // Fallback: original logic
            return visibleFor == ElympicsPlayer.All || player == visibleFor;
        }

        private MemoryStream _memoryStream1;
        private MemoryStream _memoryStream2;
        private BinaryReader _binaryReader1;
        private BinaryReader _binaryReader2;
        private BinaryWriter _binaryWriter1;
        private BinaryInputReader _inputReader;

        private Dictionary<ElympicsPlayer, (long Tick, byte[] Data)> _tickBasedInputByPlayer;

        internal void ClearInputs() => _tickBasedInputByPlayer.Clear();

        /// <summary>
        /// Retrieves received input for a player.
        /// </summary>
        /// <param name="player">Identifier of a player that the input is retrieved for.</param>
        /// <param name="inputReader">Input deserializer. Use its <c>Read</c> methods to parse data from the received input.</param>
        /// <param name="absenceTick"> How many ticks will be predicted due to lack of input from player.</param>
        /// <returns>If there is any input to retrieve for the given player.</returns>
        /// <seealso cref="IInputHandler.OnInputForClient"/>
        /// <seealso cref="IInputHandler.OnInputForBot"/>
        public bool TryGetInput(ElympicsPlayer player, out IInputReader inputReader, int absenceTick = DefaultAbsenceTickParameter)
        {
            if (ElympicsBase.CurrentCallContext != ElympicsBase.CallContext.ElympicsUpdate)
                throw new ElympicsException($"You cannot use {nameof(TryGetInput)} outside of {nameof(ElympicsBase.ElympicsBehavioursManager.ElympicsUpdate)}");
            if (!HasAnyInput)
                throw new ElympicsException($"{nameof(TryGetInput)} can be called only in classes implementing {nameof(IInputHandler)} interface");
            if (!_inputReader.AllBytesRead())
                throw new ReadNotEnoughException(this);

            inputReader = null;
            if (_tickBasedInputByPlayer.TryGetValue(player, out var tickBasedInput)
                && ElympicsBase.Tick - tickBasedInput.Tick <= absenceTick)
            {
                _inputReader.FeedDataForReading(tickBasedInput.Data);
                inputReader = _inputReader;
                return true;
            }

            return false;
        }

        internal void InitializeInternal(ElympicsBase elympicsBase)
        {
            _memoryStream1 = new MemoryStream();
            _memoryStream2 = new MemoryStream();
            _binaryReader1 = new BinaryReader(_memoryStream1);
            _binaryReader2 = new BinaryReader(_memoryStream2);
            _binaryWriter1 = new BinaryWriter(_memoryStream1);

            ElympicsBase = elympicsBase;

            _componentsContainer = new ElympicsComponentsContainer(this);

            foreach (var observable in _componentsContainer.Observables)
                RpcMethods.CollectFrom(observable);

            using (ElympicsBase.SetTemporaryCallContext(ElympicsBase.CallContext.Initialize))
                foreach (var initializable in _componentsContainer.Initializables)
                    initializable.Initialize();

            var elympicsVarType = typeof(ElympicsVar);
            _backingFields = new List<ElympicsVar>();
            _backingFieldsNames = new Dictionary<ElympicsVar, string>();
            _backingFieldsByComponents = new List<(string, List<ElympicsVar>)>();
            foreach (var observable in _componentsContainer.Observables)
            {
                var componentVars = new List<ElympicsVar>();
                foreach (var field in observable.GetType().GetFields(BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public))
                    if (elympicsVarType.IsAssignableFrom(field.FieldType))
                    {
                        if (field.GetValue(observable) is ElympicsVar value)
                        {
                            using (ElympicsBase.SetTemporaryCallContext(ElympicsBase.CallContext.Initialize))
                                value.Initialize(elympicsBase);

                            if (value.EnabledSynchronization)
                            {
                                _backingFields.Add(value);
                                _backingFieldsNames.Add(value, field.Name);
                                componentVars.Add(value);
                            }
                        }
                        else
                            ElympicsLogger.LogError($"Cannot synchronize {nameof(ElympicsVar)} {field.Name} "
                                                    + $"in {field.DeclaringType}, because it hasn't been initialized "
                                                    + "(its value is null).");
                    }

                if (componentVars.Count > 0)
                    _backingFieldsByComponents.Add((observable.GetType().Name, componentVars));
            }

            _inputReader = new BinaryInputReader();
            _tickBasedInputByPlayer = new Dictionary<ElympicsPlayer, (long Tick, byte[] Data)>();
        }

        private void OnDestroy()
        {
            _inputReader?.Dispose();
            _binaryWriter1?.Dispose();
            _binaryReader1?.Dispose();
            _binaryReader2?.Dispose();
            _memoryStream1?.Dispose();
            _memoryStream2?.Dispose();
        }

        internal byte[] GetState()
        {
            foreach (var synchronizable in _componentsContainer.SerializationHandlers)
                synchronizable.OnPreStateSerialize();

            foreach (var backingField in _backingFields)
                backingField.Serialize(_binaryWriter1);

            var bytes = _memoryStream1.ToArray();
            _ = _memoryStream1.Seek(0, SeekOrigin.Begin);
            return bytes;
        }

#if UNITY_EDITOR
        internal void AppendStateValues(System.Text.StringBuilder builder)
        {
            foreach (var (componentName, vars) in _backingFieldsByComponents)
            {
                if (_backingFieldsByComponents.Count > 1)
                    _ = builder.Append(' ').Append(componentName).AppendLine(":");

                foreach (var elympicsVar in vars)
                    _ = builder.Append("    - ").Append(_backingFieldsNames[elympicsVar]).Append(" = ").Append(elympicsVar).AppendLine();
            }
        }
#endif

        internal void ApplyState(byte[] data, bool ignoreTolerance = false)
        {
            _memoryStream1.Write(data, 0, data.Length);
            _ = _memoryStream1.Seek(0, SeekOrigin.Begin);
            foreach (var backingField in _backingFields)
                backingField.Deserialize(_binaryReader1, ignoreTolerance);
            _ = _memoryStream1.Seek(0, SeekOrigin.Begin);

            foreach (var synchronizable in _componentsContainer.SerializationHandlers)
                synchronizable.OnPostStateDeserialize();
        }

        /// <param name="mismatchDetail">What differs, or null if the states are equal or this is an ELYMPICS_PRODUCTION build.</param>
        internal bool AreStatesEqual(byte[] data1, byte[] data2, long tick, out string mismatchDetail)
        {
            mismatchDetail = null;
            if (AreStatesEqual(data1, data2, out var componentName, out var fieldName, out var difference1, out var difference2))
                return true;
#if !ELYMPICS_PRODUCTION
            mismatchDetail = $"State not equal on field {fieldName} of {componentName} component "
                + $"attached to {gameObject.name} game object with network ID: {networkId} in history tick {tick}. "
                + $"Last simulated tick: {Elympics.Tick}. State in history: '{difference1}' received state: '{difference2}'.";
            if (!ElympicsBase.IsServer)
                ElympicsLogger.WithUnityContext(this).LogWarning(mismatchDetail);
#endif
            return false;
        }

        /// <summary>Stops at the first differing field, which it names with its component.</summary>
        internal bool AreStatesEqual(byte[] data1, byte[] data2, out string componentName, out string fieldName, out string difference1, out string difference2)
        {
            var areEqual = CompareStates(data1, data2, null, out var first);
            componentName = first.Component;
            fieldName = first.Field;
            difference1 = first.Value1;
            difference2 = first.Value2;
            return areEqual;
        }

        /// <summary>Adds every differing field to <paramref name="differences"/>.</summary>
        internal bool CollectStateDifferences(byte[] data1, byte[] data2, List<StateDifference> differences) =>
            CompareStates(data1, data2, differences, out _);

        private bool CompareStates(byte[] data1, byte[] data2, List<StateDifference> differences, out StateDifference first)
        {
            first = default;
            _memoryStream1.Write(data1, 0, data1.Length);
            _ = _memoryStream1.Seek(0, SeekOrigin.Begin);
            _memoryStream2.Write(data2, 0, data2.Length);
            _ = _memoryStream2.Seek(0, SeekOrigin.Begin);

            var areEqual = true;
            try
            {
                for (var componentIndex = 0; componentIndex < _backingFieldsByComponents.Count; componentIndex++)
                {
                    var (component, backingFields) = _backingFieldsByComponents[componentIndex];
                    foreach (var backingField in backingFields)
                    {
                        if (backingField.Equals(_binaryReader1, _binaryReader2, out var difference1, out var difference2))
                            continue;
                        var difference = new StateDifference(component, componentIndex, _backingFieldsNames[backingField], difference1, difference2);
                        if (areEqual)
                            first = difference;
                        areEqual = false;
                        if (differences == null)
                            break;
                        differences.Add(difference);
                        if (backingField is IPartiallyReadingVar)
                            return false;
                    }

                    if (!areEqual && differences == null)
                        break;
                }
            }
            finally
            {
                _ = _memoryStream1.Seek(0, SeekOrigin.Begin);
                _ = _memoryStream2.Seek(0, SeekOrigin.Begin);
            }
            return areEqual;
        }

        internal void OnInputForClient(BinaryInputWriter inputWriter) =>
            _componentsContainer.InputHandler?.OnInputForClient(inputWriter);

        internal void OnInputForBot(BinaryInputWriter inputWriter) =>
            _componentsContainer.InputHandler?.OnInputForBot(inputWriter);

        internal void SetCurrentInput(ElympicsPlayer player, long inputTick, byte[] rawInput) =>
            _tickBasedInputByPlayer[player] = (inputTick, rawInput);

        internal void CommitVars()
        {
            using (ElympicsBase.SetTemporaryCallContext(ElympicsBase.CallContext.ValueChanged))
                foreach (var backingField in _backingFields)
                    backingField.Commit();
        }

        internal void ElympicsUpdate()
        {
            if (!isUpdatableForNonOwners
                && !IsPredictableTo(ElympicsBase.Player))
                return;

            using (ElympicsBase.SetTemporaryCallContext(ElympicsBase.CallContext.ElympicsUpdate))
                foreach (var updatable in _componentsContainer.Updatables)
                    try
                    {
                        updatable.ElympicsUpdate();
                    }
                    catch (Exception e) when (e is EndOfStreamException or ReadNotEnoughException)
                    {
                        ElympicsLogger.LogException(new ElympicsException("An exception occured when applying inputs", e));
                    }
        }

        internal void OnRender(in RenderData data)
        {
            foreach (var render in _componentsContainer.Renderers)
                render.Render(data);
        }

        internal void OnPreReconcile()
        {
            _isReconciling = true;
            foreach (var reconciliationHandler in _componentsContainer.ReconciliationHandlers)
                reconciliationHandler.OnPreReconcile();
        }

        internal void OnPostReconcile()
        {
            foreach (var reconciliationHandler in _componentsContainer.ReconciliationHandlers)
                reconciliationHandler.OnPostReconcile();
            _isReconciling = false;
        }

        internal void OnPredictionStatsChanged(bool isBlocked, ClientTickCalculatorNetworkDetails results)
        {
            var networkCondition = results.MapToNetworkNetworkCondition();
            foreach (var reconciliationHandler in _componentsContainer.Updatables)
                reconciliationHandler.PredictionStatusChanged(isBlocked, networkCondition);
        }

        #region ClientCallbacks

        internal void InitializedByServer()
        {
            using (ElympicsBase.SetTemporaryCallContext(ElympicsBase.CallContext.Initialize))
                foreach (var initializable in _componentsContainer.Initializables)
                    initializable.InitializedByServer();
        }

        internal void OnStandaloneClientInit(InitialMatchPlayerDataGuid data)
        {
            foreach (var handler in _componentsContainer.ClientHandlersGuid)
                handler.OnStandaloneClientInit(data);
        }

        internal void OnClientsOnServerInit(InitialMatchPlayerDatasGuid data)
        {
            foreach (var handler in _componentsContainer.ClientHandlersGuid)
                handler.OnClientsOnServerInit(data);
        }

        internal void OnConnected(TimeSynchronizationData data)
        {
            foreach (var handler in _componentsContainer.ClientHandlersGuid)
                handler.OnConnected(data);
        }

        internal void OnConnectingFailed()
        {
            foreach (var handler in _componentsContainer.ClientHandlersGuid)
                handler.OnConnectingFailed();
        }

        internal void OnDisconnectedByServer()
        {
            foreach (var handler in _componentsContainer.ClientHandlersGuid)
                handler.OnDisconnectedByServer();
        }

        internal void OnDisconnectedByClient()
        {
            foreach (var handler in _componentsContainer.ClientHandlersGuid)
                handler.OnDisconnectedByClient();
        }

        internal void OnSynchronized(TimeSynchronizationData data)
        {
            foreach (var handler in _componentsContainer.ClientHandlersGuid)
                handler.OnSynchronized(data);
        }

        internal void OnAuthenticated(Guid userId)
        {
            foreach (var handler in _componentsContainer.ClientHandlersGuid)
                handler.OnAuthenticated(userId);
        }

        internal void OnAuthenticatedFailed(string errorMessage)
        {
            foreach (var handler in _componentsContainer.ClientHandlersGuid)
                handler.OnAuthenticatedFailed(errorMessage);
        }

        public void OnMatchJoinedWithInitData(MatchInitialData matchInitData)
        {
            foreach (var handler in _componentsContainer.ClientHandlersGuid)
                handler.OnMatchJoined(matchInitData);
        }

        internal void OnMatchJoinedFailed(string errorMessage)
        {
            foreach (var handler in _componentsContainer.ClientHandlersGuid)
                handler.OnMatchJoinedFailed(errorMessage);
        }

        internal void OnMatchEnded(Guid matchId)
        {
            foreach (var handler in _componentsContainer.ClientHandlersGuid)
                handler.OnMatchEnded(matchId);
        }

        internal void OnGameStarted(long startTick)
        {
            foreach (var handler in _componentsContainer.GameStartHandlers)
                try
                {
                    handler.OnGameStarted(startTick);
                }
                catch (Exception e)
                {
                    ElympicsLogger.LogException(new ElympicsException($"{handler.GetType().Name}.{nameof(IGameStartHandler.OnGameStarted)} failed", e));
                }
        }

        internal void OnGameStartMoved(long predictedStartTick, long actualStartTick)
        {
            foreach (var handler in _componentsContainer.GameStartHandlers)
                try
                {
                    handler.OnGameStartMoved(predictedStartTick, actualStartTick);
                }
                catch (Exception e)
                {
                    ElympicsLogger.LogException(new ElympicsException($"{handler.GetType().Name}.{nameof(IGameStartHandler.OnGameStartMoved)} failed", e));
                }
        }

        #endregion

        #region BotCallbacks

        internal void OnBotsOnServerInit(InitialMatchPlayerDatasGuid initialMatchDatas)
        {
            foreach (var handler in _componentsContainer.BotHandlersGuid)
                handler.OnBotsOnServerInit(initialMatchDatas);
        }

        #endregion

        #region ServerCallbacks

        internal void OnServerInit(InitialMatchPlayerDatasGuid initialMatchData)
        {
            foreach (var handler in _componentsContainer.ServerHandlersGuid)
                handler.OnServerInit(initialMatchData);
        }

        internal void OnPlayerConnected(ElympicsPlayer player)
        {
            foreach (var handler in _componentsContainer.ServerHandlersGuid)
                handler.OnPlayerConnected(player);
        }

        internal void OnPlayerDisconnected(ElympicsPlayer player)
        {
            foreach (var handler in _componentsContainer.ServerHandlersGuid)
                handler.OnPlayerDisconnected(player);
        }

        #endregion

        public bool Equals(ElympicsBehaviour other) => other != null && networkId == other.networkId;
    }
}
