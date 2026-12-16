using System;
using System.Collections.Generic;
using MatchTcpClients.Synchronizer;

namespace Elympics.Tests
{
    internal class FakeMatchClient : IMatchClient
    {
        public int SendReadyCalls { get; private set; }
        public long? LastReadyTick { get; private set; }
        public bool ThrowOnNextSendReady { get; set; }

#pragma warning disable CS0067 // The client only subscribes to these.
        public event Action<TimeSynchronizationData> Synchronized;
        public event Action<ElympicsSnapshot> SnapshotReceived;
        public event Action<ElympicsRpcMessageList> RpcMessageListReceived;
        public event Action<ElympicsGameStartMessage> GameStartReceived;
        public event Action<ElympicsStartDelayMessage> StartDelayReceived;
#pragma warning restore CS0067
        public event Action<ElympicsServerHelloMessage> ServerHelloReceived;

        public List<string> SentClientHellos { get; } = new();

        public void SendClientHello(string prefabRegistryHash) => SentClientHellos.Add(prefabRegistryHash);

        public void ReceiveServerHello(string prefabRegistryHash) =>
            ServerHelloReceived?.Invoke(new ElympicsServerHelloMessage { PrefabRegistryHash = prefabRegistryHash });

        public void RaiseGameStart(ElympicsGameStartMessage message) => GameStartReceived?.Invoke(message);
        public void RaiseStartDelay(ElympicsStartDelayMessage message) => StartDelayReceived?.Invoke(message);

        public void SendReady(long? tick)
        {
            SendReadyCalls++;
            LastReadyTick = tick;
            if (!ThrowOnNextSendReady)
                return;
            ThrowOnNextSendReady = false;
            throw new InvalidOperationException("Simulated send failure.");
        }

        public void AddInputToSendBuffer(ElympicsInput input) { }
        public void SendRpcMessageList(ElympicsRpcMessageList rpcMessageList, bool reliable) { }
        public void SendBufferInput(long tick) { }
        public void SetLastReceivedSnapshot(long tick) { }
        public void Dispose() { }
    }
}
