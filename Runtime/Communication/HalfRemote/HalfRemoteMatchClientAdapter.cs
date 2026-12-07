using System;
using System.Collections.Generic;
using System.Threading;
using Elympics.Core.Logger;
using Elympics.Cysharp.Threading.Tasks;
using MatchTcpClients.Synchronizer;
using MessagePack;
using UnityConnectors.HalfRemote;
using UnityConnectors.HalfRemote.Ntp;

namespace Elympics
{
    public class HalfRemoteMatchClientAdapter : IMatchClient
    {
        public event Action<TimeSynchronizationData> Synchronized;
        public event Action<ElympicsSnapshot> SnapshotReceived;
        public event Action<ElympicsRpcMessageList> RpcMessageListReceived;
        public event Action<ElympicsServerHelloMessage> ServerHelloReceived;
        public event Action<ElympicsGameStartMessage> GameStartReceived;
        public event Action<ElympicsStartDelayMessage> StartDelayReceived;
        public event Action<Guid> MatchEnded;
        public event Action Disconnected;

        private readonly RingBufferElympicsDataWithTick<ElympicsInput> _input;
        private readonly ElympicsInput[] _inputsBuffer;
        private readonly List<ElympicsInput> _inputsToSend;

        private string _userId;
        private HalfRemoteMatchClient _client;
        private bool _playerDisconnected;
        private long _lastReceivedSnapshotTick;

        public HalfRemoteMatchClientAdapter(ElympicsGameConfig config)
        {
            _input = new RingBufferElympicsDataWithTick<ElympicsInput>(config.InputsToSendBufferSize);
            _inputsBuffer = new ElympicsInput[config.InputsToSendBufferSize];
            _inputsToSend = new List<ElympicsInput>(config.InputsToSendBufferSize);
        }

        internal void SetupClientCallbacks(string userId, HalfRemoteMatchClient client)
        {
            _userId = userId;

            _client = client;
            _client.ReliableReceivingError += message => ElympicsLogger.LogError(message);
            _client.ReliableReceivingEnded += () =>
            {
                ElympicsLogger.LogInfo("Reliable receiving ended.");
                OnReceivingEnded();
            };
            _client.UnreliableReceivingError += message => ElympicsLogger.LogError(message);
            _client.UnreliableReceivingEnded += () =>
            {
                ElympicsLogger.LogInfo("Unreliable receiving ended.");
                OnReceivingEnded();
            };
            _client.NtpReceived += OnNtpReceived;
            _client.InGameDataForPlayerOnReliableChannelGenerated += OnReliableInGameDataReceived;
            _client.InGameDataForPlayerOnUnreliableChannelGenerated += OnUnreliableInGameDataReceived;
            _client.MatchEnded += OnMatchEnded;

            ElympicsLogger.LogInfo("Connected to a half remote server.");
        }

        internal async UniTaskVoid StartSynchronization(CancellationToken ct = default)
        {
            try
            {
                while (NotDisconnected())
                {
                    _client.SendNtp();
                    await UniTask.Yield(ct);
                }
            }
            catch (OperationCanceledException) { }
        }

        private void OnMatchEnded(Guid matchId) => MatchEnded?.Invoke(matchId);

        private void OnReceivingEnded()
        {
            var hasBeenAlreadyDisconnected = _playerDisconnected;
            _playerDisconnected = true;
            if (!hasBeenAlreadyDisconnected)
                Disconnected?.Invoke();
        }

        public void SetLastReceivedSnapshot(long tick) => _lastReceivedSnapshotTick = tick;

        public void PlayerConnected() => _client.PlayerConnected();
        public void PlayerDisconnected() => _client?.PlayerDisconnected();

        public void AddInputToSendBuffer(ElympicsInput input) => _ = _input.TryAddData(input);
        public void SendBufferInput(long tick)
        {
            if (_input.Count() <= 0)
                return;
            GetInputCollectionToSend();
            var data = new ElympicsInputList { Values = _inputsToSend, LastReceivedSnapshot = _lastReceivedSnapshotTick };
            SendRawDataToServer(MessagePackSerializer.Serialize<IToServer>(data), false);
        }

        private void GetInputCollectionToSend()
        {
            Array.Clear(_inputsBuffer, 0, _inputsBuffer.Length);
            _inputsToSend.Clear();
            _input.GetInputListNonAlloc(_inputsBuffer, out var collectionSize);

            for (var i = 0; i < collectionSize; i++)
                _inputsToSend.Add(_inputsBuffer[i]);
        }

        public void SendRpcMessageList(ElympicsRpcMessageList rpcMessageList, bool reliable) =>
            SendRawDataToServer(MessagePackSerializer.Serialize<IToServer>(rpcMessageList), reliable);

        public void SendReady(long? tick) =>
            SendRawDataToServer(MessagePackSerializer.Serialize<IToServer>(new ElympicsReadyMessage { Tick = tick }), true);

        public void SendClientHello(string prefabRegistryHash) =>
            SendRawDataToServer(MessagePackSerializer.Serialize<IToServer>(new ElympicsClientHelloMessage { PrefabRegistryHash = prefabRegistryHash }), true);

        public void SendRawDataToServer(byte[] rawData, bool reliable)
        {
            if (reliable)
                _client.SendInputReliable(rawData);
            else
                _client.SendInputUnreliable(rawData);
        }

        private void OnUnreliableInGameDataReceived(byte[] data, string userId)
        {
            if (userId != _userId)
                return;
            ProcessDataFromServer(data);
        }

        private void OnReliableInGameDataReceived(byte[] data, string userId)
        {
            if (userId != _userId)
                return;
            ProcessDataFromServer(data);
        }

        private void ProcessDataFromServer(byte[] serializedData)
        {
            var deserializedData = MessagePackSerializer.Deserialize<IFromServer>(serializedData);
            switch (deserializedData)
            {
                case ElympicsSnapshot snapshot:
                {
                    _input.UpdateMinTick(snapshot.Tick + 1);
                    SnapshotReceived?.Invoke(snapshot);
                    break;
                }
                case ElympicsRpcMessageList rpcMessageList:
                    RpcMessageListReceived?.Invoke(rpcMessageList);
                    break;
                case ElympicsServerHelloMessage serverHello:
                    ServerHelloReceived?.Invoke(serverHello);
                    break;
                case ElympicsGameStartMessage gameStart:
                    GameStartReceived?.Invoke(gameStart);
                    break;
                case ElympicsStartDelayMessage startDelay:
                    StartDelayReceived?.Invoke(startDelay);
                    break;
                // ReSharper disable once RedundantEmptySwitchSection
                default:
                    //Do nothing.
                    break;
            }
        }

        private void OnNtpReceived(NtpData ntpData)
        {
            var rtt = ntpData.RoundTripDelay;
            var timeSynchronizationData = new TimeSynchronizationData
            {
                RoundTripDelay = rtt,
                LocalClockOffset = TimeSpan.Zero,
                UnreliableWaitingForFirstPing = false,
                UnreliableReceivedAnyPing = true,
                UnreliableReceivedPingLately = true,
                UnreliableLocalClockOffset = TimeSpan.Zero,
                UnreliableLastReceivedPingDateTime = DateTime.Now,
                UnreliableRoundTripDelay = rtt,
            };
            Synchronized?.Invoke(timeSynchronizationData);
        }

        private bool NotDisconnected() => !_playerDisconnected;
        public void Dispose()
        {
            if (_disposed)
                return;
            _disposed = true;
            _input?.Dispose();
        }

        private bool _disposed;
    }
}
