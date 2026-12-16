#nullable enable

using System.Linq;
using Elympics.ElympicsSystems;
using Elympics.SnapshotAnalysis;
using Elympics.SnapshotAnalysis.Retrievers;
using GameEngineCore;
using UnityEngine;

namespace Elympics
{
    /// <summary>Re-simulates a recorded match in the server role, where the game's server code runs on the recorded inputs, RPCs and callbacks, and reports where it parts from the recording.</summary>
    internal sealed class ReplayServerInitializer : GameSceneInitializer
    {
        /// <summary>Ticks per recorded tick duration of wall time when nobody watches (batchmode).</summary>
        internal const double HeadlessSpeed = 20;

        public override bool ReportsMatchJoined => false;

        private readonly SnapshotAnalysisRetriever _retriever;
        private readonly string? _reportPath;
        private IReplayManipulator? _manipulator;

        public ReplayServerInitializer(SnapshotAnalysisRetriever retriever, string? reportPath)
        {
            _retriever = retriever;
            _reportPath = reportPath;
        }

        public override void Initialize(
            ElympicsClient client,
            ElympicsServer server,
            ElympicsGameConfig gameConfig,
            ElympicsBehavioursManager behavioursManager)
        {
            var replay = _retriever.Replay;
            if (Application.isBatchMode)
            {
                Time.maximumDeltaTime = gameConfig.TickDuration * 2;
                Application.targetFrameRate = gameConfig.TicksPerSecond * 2;
            }

            _manipulator = ReplayControllerHooks.Host?.GetManipulator();
            var gameEngineAdapter = new GameEngineAdapter(gameConfig);
            var loop = new ReplayResimulationLoop(server, behavioursManager, replay, _manipulator, LifecycleSink, _reportPath, _retriever.SourcePath);

            // GameEngineAdapter.Initialize raises ReceivedInitialMatchPlayerDatas synchronously, so the server has to subscribe (in InitializeInternal) first or OnServerInit is lost.
            server.InitializeInternal(gameConfig, gameEngineAdapter, behavioursManager, new NullServerPlayerHandler(), new NullSnapshotAnalysisCollector(), loop);
            gameEngineAdapter.Initialize(CreateInitialMatchData(replay.InitData), true);
            behavioursManager.InitializeInternal(server, gameConfig.MaxPlayers);

            if (Application.isBatchMode)
                loop.SetSpeed(HeadlessSpeed);
            _manipulator?.LoadReplay(loop, replay);

            client.Destroy();
        }

        public override void Dispose()
        {
            base.Dispose();
            _manipulator?.UnloadReplay();
            _manipulator = null;
        }

        internal static InitialMatchData CreateInitialMatchData(SnapshotSaverInitData initData) => new()
        {
            UserData = initData.PlayerData.Select(x => new InitialMatchUserData
            {
                UserId = x.UserId,
                IsBot = x.IsBot,
                BotDifficulty = x.BotDifficulty,
                MatchmakerData = x.MatchmakerData,
                GameEngineData = x.GameEngineData,
                RoomId = x.RoomId,
                TeamIndex = x.TeamIndex,
                Nickname = x.Nickname,
                NicknameType = x.NicknameType.ToString(),
                CustomData = x.CustomData
            }).ToList(),
            MatchId = initData.CollectorMatchData.MatchId,
            QueueName = initData.CollectorMatchData.QueueName,
            RegionName = initData.CollectorMatchData.RegionName,
            CustomRoomData = ReplayCustomDataConverter.CreateRoomData(initData.CollectorMatchData),
            CustomMatchmakingData = ReplayCustomDataConverter.CreateMatchmakingData(initData.CollectorMatchData),
            ExternalGameData = initData.ExternalGameData
        };
    }
}
