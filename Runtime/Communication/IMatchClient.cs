using System;
using MatchTcpClients.Synchronizer;

namespace Elympics
{
    internal interface IMatchClient : IDisposable
    {
        event Action<TimeSynchronizationData> Synchronized;
        event Action<ElympicsSnapshot> SnapshotReceived;
        event Action<ElympicsRpcMessageList> RpcMessageListReceived;

        void AddInputToSendBuffer(ElympicsInput input);
        void SendRpcMessageList(ElympicsRpcMessageList rpcMessageList, bool reliable);
        void SendBufferInput(long tick);
        void SendReady(long? tick);
        void SetLastReceivedSnapshot(long tick);
    }
}
