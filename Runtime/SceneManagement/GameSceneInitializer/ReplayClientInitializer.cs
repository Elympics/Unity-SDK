#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using Elympics.Communication.Models.Public;
using Elympics.Core.Logger;
using Elympics.SnapshotAnalysis;
using Elympics.SnapshotAnalysis.Retrievers;

namespace Elympics
{
    /// <summary>Plays a recorded match in the client role: the game's own client code predicts it from the recorded inputs and corrects itself from the recorded snapshots.</summary>
    internal sealed class ReplayClientInitializer : GameClientInitializer
    {
        private readonly SnapshotAnalysisRetriever _retriever;
        private readonly Guid? _userId;
        private readonly int? _player;
        private readonly Func<IReplayManipulator?>? _getManipulator;
        private IReplayManipulator? _manipulator;

        private readonly bool _startPaused;

        public ReplayClientInitializer(SnapshotAnalysisRetriever retriever, Guid? userId, int? player, Func<IReplayManipulator?>? getManipulator, bool startPaused = false)
        {
            _startPaused = startPaused;
            _retriever = retriever;
            _userId = userId;
            _player = player;
            _getManipulator = getManipulator;
        }

        protected override void InitializeClient(ElympicsClient client, ElympicsGameConfig gameConfig)
        {
            var replay = _retriever.Replay;
            var chosen = SelectPlayer(replay.InitData.PlayerData, _userId, _player);
            var matchClient = new ReplayMatchClient(replay, chosen.Player);
            var connectClient = new ReplayMatchConnectClient(matchClient, CreateMatchInitialData(replay.InitData), chosen.UserId);

            client.InitializeInternal(gameConfig, connectClient, matchClient, chosen, ElympicsBehavioursManager, gameConfig.MaxPlayers);

            _manipulator = _getManipulator?.Invoke();
            client.ReplayControl!.SetManipulator(_manipulator);
            _manipulator?.LoadReplay(client.ReplayControl!, replay);

            _ = ReplayController.Start(client.ReplayControl!, matchClient, replay, chosen.UserId, _startPaused, _manipulator != null);
        }

        public override void Dispose()
        {
            _manipulator?.UnloadReplay();
            _manipulator = null;
            base.Dispose();
        }

        internal static InitialMatchPlayerDataGuid SelectPlayer(IList<InitialMatchPlayerDataGuid>? players, Guid? userId, int? player)
        {
            if (players == null || players.Count == 0)
                throw new ElympicsException("The replay has no players to replay as.");

            var byUserId = userId is { } id ? players.FirstOrDefault(x => x.UserId == id) : null;
            if (userId != null && byUserId == null)
                ElympicsLogger.LogWarning($"The replay has no player with user ID {userId}. Falling back to the requested player index or the lowest-numbered human player.");

            var byIndex = player is { } index ? players.FirstOrDefault(x => (int)x.Player == index) : null;
            if (byUserId == null && player != null && byIndex == null)
                ElympicsLogger.LogWarning($"The replay has no player with index {player}. Falling back to the lowest-numbered human player.");

            return byUserId
                ?? byIndex
                ?? players.Where(x => !x.IsBot).OrderBy(x => (int)x.Player).FirstOrDefault()
                ?? players.OrderBy(x => (int)x.Player).First();
        }

        internal static MatchInitialData CreateMatchInitialData(SnapshotSaverInitData initData)
        {
            var match = initData.CollectorMatchData;
            return new MatchInitialData
            {
                MatchId = match.MatchId ?? Guid.Empty,
                IsReplay = true,
                QueueName = match.QueueName ?? string.Empty,
                RegionName = match.RegionName ?? string.Empty,
                CustomRoomData = ReplayCustomDataConverter.CreateRoomData(match),
                CustomMatchmakingData = ReplayCustomDataConverter.CreateMatchmakingData(match),
                ExternalGameData = initData.ExternalGameData,
                PlayerInitialDatas = initData.PlayerData.Select(x => new PlayerInitialData
                {
                    Player = x.Player,
                    UserId = x.UserId,
                    IsBot = x.IsBot,
                    BotDifficulty = x.BotDifficulty,
                    GameEngineData = x.GameEngineData,
                    MatchmakerData = x.MatchmakerData,
                    RoomId = x.RoomId,
                    TeamIndex = x.TeamIndex,
                    Nickname = x.Nickname,
                    NicknameType = x.NicknameType,
                    CustomData = x.CustomData,
                }).ToList(),
            };
        }
    }
}
