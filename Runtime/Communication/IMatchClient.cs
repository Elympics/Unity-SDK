using System;
using MatchTcpClients.Synchronizer;

namespace Elympics
{
    internal interface IMatchClient : IDisposable
    {
        event Action<TimeSynchronizationData> Synchronized;
        event Action<ElympicsSnapshot> SnapshotReceived;
        event Action<ElympicsRpcMessageList> RpcMessageListReceived;
        event Action<ElympicsServerHelloMessage> ServerHelloReceived;
        /// <summary>Raised on the network thread.</summary>
        event Action<ElympicsGameStartMessage> GameStartReceived;
        /// <summary>Raised on the network thread.</summary>
        event Action<ElympicsStartDelayMessage> StartDelayReceived;

        void AddInputToSendBuffer(ElympicsInput input);
        void SendRpcMessageList(ElympicsRpcMessageList rpcMessageList, bool reliable);
        void SendBufferInput(long tick);
        void SendReady(long? tick);
        void SendClientHello(string prefabRegistryHash);
        void SetLastReceivedSnapshot(long tick);
    }
}
