using System;
using System.Collections.Generic;
using System.Threading;
using Elympics.Core.Logger;
using Elympics.Cysharp.Threading.Tasks;
using MatchTcpClients.Synchronizer;
using MessagePack;
using UnityConnectors.HalfRemote;
using UnityConnectors.HalfRemote.Ntp;
using Random = System.Random;

namespace Elympics
{
    public class HalfRemoteMatchClientAdapter : IMatchClient
    {
        private const int MaxJitterMultiplier = 3;

        public event Action<TimeSynchronizationData> Synchronized;
        public event Action<ElympicsSnapshot> SnapshotReceived;
        public event Action<ElympicsRpcMessageList> RpcMessageListReceived;
        public event Action<ElympicsGameStartMessage> GameStartReceived;
        public event Action<ElympicsStartDelayMessage> StartDelayReceived;
        public event Action<Guid> MatchEnded;
        public event Action Disconnected;

        private readonly RingBufferElympicsDataWithTick<ElympicsInput> _input;
        private readonly ElympicsInput[] _inputsBuffer;
        private readonly List<ElympicsInput> _inputsToSend;

        private readonly HalfRemoteLagConfig _lagConfig;
        private readonly Random _lagRandom;

        private string _userId;
        private HalfRemoteMatchClient _client;
        private bool _playerDisconnected;
        private long _lastReceivedSnapshotTick;

        public HalfRemoteMatchClientAdapter(ElympicsGameConfig config)
        {
            _disposeToken = _disposeCts.Token;
            _input = new RingBufferElympicsDataWithTick<ElympicsInput>(config.InputsToSendBufferSize);
            _inputsBuffer = new ElympicsInput[config.InputsToSendBufferSize];
            _inputsToSend = new List<ElympicsInput>(config.InputsToSendBufferSize);
            _lagConfig = config.HalfRemoteLagConfig;
            _lagRandom = new Random(config.HalfRemoteLagConfig.RandomSeed);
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

        public void SendRawDataToServer(byte[] rawData, bool reliable)
        {
            Action<byte[]> sendDataAsync = reliable ? _client.SendInputReliable : _client.SendInputUnreliable;

            RunWithLag(() => sendDataAsync(rawData)).Forget();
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

        private async UniTaskVoid RunWithLag(Action action)
        {
            GetNewLag(out var lost, out var lagMs);
            if (lost)
                return;
            if (lagMs != 0 && await UniTask.Delay(lagMs, DelayType.Realtime, cancellationToken: _disposeToken).SuppressCancellationThrow())
                return;

            action.Invoke();
        }

        private void GetNewLag(out bool lost, out int lagMs)
        {
            lost = _lagRandom.NextDouble() < _lagConfig.PacketLoss;
            lagMs = (int)NextGaussian(_lagConfig.DelayMs + _lagConfig.JitterMs, _lagConfig.JitterMs);
            lagMs = Math.Max(lagMs, _lagConfig.DelayMs);
            lagMs = Math.Min(lagMs, _lagConfig.DelayMs + MaxJitterMultiplier * _lagConfig.JitterMs);
        }

        private double NextGaussian(double mean = 0.0, double stdDev = 1.0)
        {
            var u1 = 1.0 - _lagRandom.NextDouble();
            var u2 = 1.0 - _lagRandom.NextDouble();
            var randStdNormal = Math.Sqrt(-2.0 * Math.Log(u1)) * Math.Sin(2.0 * Math.PI * u2);
            return mean + stdDev * randStdNormal;
        }

        private void OnNtpReceived(NtpData ntpData)
        {
            GetNewLag(out var lost, out var lagMs);
            if (lost)
                return;

            var rtt = TimeSpan.FromMilliseconds(2 * lagMs);
            rtt += ntpData.RoundTripDelay;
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
            // Drops lag-delayed sends, which would otherwise fire after the match is torn down.
            _disposeCts.Cancel();
            _disposeCts.Dispose();
            _input?.Dispose();
        }

        private readonly CancellationTokenSource _disposeCts = new();
        // Cached: reading CancellationTokenSource.Token after Dispose throws, and late sends are expected.
        private readonly CancellationToken _disposeToken;
        private bool _disposed;
    }
}
