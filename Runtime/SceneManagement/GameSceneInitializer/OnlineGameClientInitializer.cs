using System.Linq;
using Elympics.Core.Logger;
using MatchTcpClients;

namespace Elympics
{
    internal class OnlineGameClientInitializer : GameClientInitializer
    {
        private readonly OnlineLaunchData _data;

        public OnlineGameClientInitializer(OnlineLaunchData data) => _data = data;

        protected override void InitializeClient(ElympicsClient client, ElympicsGameConfig elympicsGameConfig)
        {
            var data = _data;
            var matchedPlayers = data.MatchedPlayers.ToArray();
            var player = ElympicsPlayerAssociations.GetUserIdsToPlayers(matchedPlayers)[data.UserId];

            var serializer = new GameServerJsonSerializer();
            var config = elympicsGameConfig.ConnectionConfig.GameServerClientConfig;
            ElympicsLogger.State.SetGameMode("online");
            var gsEndpoint = ElympicsEndpoints.GameServers;
            var webSignalingEndpoint = WebGameServerClient.GetSignalingServerBaseAddress(gsEndpoint, data.ServerAddress, data.RegionName);
            var gameServerClient = new WebGameServerClient(serializer, config, new HttpSignalingClient(webSignalingEndpoint, data.MatchId, config, data.IceServers));
            var matchConnectClient = new RemoteMatchConnectClient(gameServerClient, data.UserSecret, data.JoinToken);
            var matchClient = new RemoteMatchClient(gameServerClient, elympicsGameConfig);
            client.InitializeInternal(elympicsGameConfig,
                matchConnectClient,
                matchClient,
                new InitialMatchPlayerDataGuid(player, data.GameEngineData.ToArray(), data.MatchmakerData.ToArray())
                {
                    UserId = data.UserId,
                    IsBot = false,
                },
                ElympicsBehavioursManager,
                elympicsGameConfig.MaxPlayers);
        }
    }
}
