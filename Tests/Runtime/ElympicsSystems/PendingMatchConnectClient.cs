using System;
using System.Threading;
using Elympics.Communication.Models.Public;
using Elympics.Cysharp.Threading.Tasks;
using MatchTcpClients.Synchronizer;

namespace Elympics.Tests
{
    /// <summary>Never finishes connecting, so the client started by <see cref="ElympicsClient.InitializeInternal"/> stays idle.</summary>
    internal class PendingMatchConnectClient : IMatchConnectClient
    {
#pragma warning disable CS0067 // The client only subscribes to these.
        public event Action<TimeSynchronizationData> ConnectedWithSynchronizationData;
        public event Action ConnectingFailed;
        public event Action<Guid> AuthenticatedUserMatchWithUserId;
        public event Action<string> AuthenticatedUserMatchFailedWithError;
        public event Action AuthenticatedAsSpectator;
        public event Action<string> AuthenticatedAsSpectatorWithError;
        public event Action<string> MatchJoinedWithError;
        public event Action<MatchInitialData> MatchJoinedWithMatchInitData;
        public event Action<Guid> MatchEndedWithMatchId;
        public event Action DisconnectedByServer;
        public event Action DisconnectedByClient;
#pragma warning restore CS0067

        public UniTask ConnectAndJoinAsPlayerAsync(CancellationToken ct) => UniTask.Never(ct);
        public UniTask ConnectAndJoinAsSpectatorAsync(CancellationToken ct) => UniTask.Never(ct);
        public void Disconnect() { }
        public void Dispose() { }
    }
}
