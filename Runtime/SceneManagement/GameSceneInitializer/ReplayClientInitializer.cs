#nullable enable

using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using Elympics.Communication.Models.Public;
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

        public ReplayClientInitializer(SnapshotAnalysisRetriever retriever, Guid? userId, int? player, Func<IReplayManipulator?>? getManipulator)
        {
            _retriever = retriever;
            _userId = userId;
            _player = player;
            _getManipulator = getManipulator;
        }

        protected override void InitializeClient(ElympicsClient client, ElympicsGameConfig gameConfig)
        {
            var replay = _retriever.RetrieveReplay();
            var chosen = ReplayPlayerSelector.Select(replay.InitData.PlayerData, _userId, _player);
            var matchClient = new ReplayMatchClient(replay, chosen.Player);
            var connectClient = new ReplayMatchConnectClient(matchClient, CreateMatchInitialData(replay.InitData), chosen.UserId);

            client.InitializeInternal(gameConfig, connectClient, matchClient, chosen, ElympicsBehavioursManager, gameConfig.MaxPlayers);

            _manipulator = _getManipulator?.Invoke() ?? new NullReplayManipulator();
            client.SetReplayManipulator(_manipulator);
            _manipulator.LoadReplay(client.ReplayControl!, new ReplayData { InitData = replay.InitData, Snapshots = replay.Snapshots, Source = replay });
        }

        public override void Dispose()
        {
            _manipulator?.UnloadReplay();
            _manipulator = null;
            base.Dispose();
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
                CustomRoomData = match.CustomRoomData == null
                    ? new Dictionary<Guid, IReadOnlyDictionary<string, string>>()
                    : match.CustomRoomData.ToDictionary(x => x.Key, x => (IReadOnlyDictionary<string, string>)new ReadOnlyDictionary<string, string>(x.Value)),
                CustomMatchmakingData = match.CustomMatchmakingData == null
                    ? new Dictionary<string, string>()
                    : match.CustomMatchmakingData.ToDictionary(x => x.Key, x => x.Value),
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
