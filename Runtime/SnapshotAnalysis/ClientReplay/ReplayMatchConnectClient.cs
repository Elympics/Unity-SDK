#nullable enable

using System;
using System.Threading;
using Elympics.Communication.Models.Public;
using Elympics.Cysharp.Threading.Tasks;
using MatchTcpClients.Synchronizer;

namespace Elympics.SnapshotAnalysis
{
    /// <summary>"Connects" a client to a recorded match: raises the join events without any network and starts <see cref="ReplayMatchClient"/>.</summary>
    internal sealed class ReplayMatchConnectClient : IMatchConnectClient
    {
        public event Action<TimeSynchronizationData>? ConnectedWithSynchronizationData;
        public event Action<Guid>? AuthenticatedUserMatchWithUserId;
        public event Action<MatchInitialData>? MatchJoinedWithMatchInitData;
        public event Action<Guid>? MatchEndedWithMatchId;
        public event Action? DisconnectedByClient;
#pragma warning disable CS0067 // Never raised: a replay can't fail to connect or be dropped by a server.
        public event Action? ConnectingFailed;
        public event Action<string>? AuthenticatedUserMatchFailedWithError;
        public event Action? AuthenticatedAsSpectator;
        public event Action<string>? AuthenticatedAsSpectatorWithError;
        public event Action<string>? MatchJoinedWithError;
        public event Action? DisconnectedByServer;
#pragma warning restore CS0067

        private readonly ReplayMatchClient _matchClient;
        private readonly MatchInitialData _initialData;
        private readonly Guid _userId;

        public ReplayMatchConnectClient(ReplayMatchClient matchClient, MatchInitialData initialData, Guid userId)
        {
            _matchClient = matchClient;
            _initialData = initialData;
            _userId = userId;
            _matchClient.MatchEnded += OnMatchEnded;
        }

        private void OnMatchEnded(Guid matchId) => MatchEndedWithMatchId?.Invoke(matchId);

        public UniTask ConnectAndJoinAsPlayerAsync(CancellationToken ct)
        {
            ConnectedWithSynchronizationData?.Invoke(TimeSynchronizationData.Localhost);
            AuthenticatedUserMatchWithUserId?.Invoke(_userId);
            MatchJoinedWithMatchInitData?.Invoke(_initialData);
            _matchClient.DeliverInitial();
            return UniTask.CompletedTask;
        }

        public UniTask ConnectAndJoinAsSpectatorAsync(CancellationToken ct) => ConnectAndJoinAsPlayerAsync(ct);

        public void Disconnect() => DisconnectedByClient?.Invoke();

        public void Dispose() => _matchClient.MatchEnded -= OnMatchEnded;
    }
}
