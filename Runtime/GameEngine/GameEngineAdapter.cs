using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using Elympics.Core.Logger;
using Elympics.Replication;
using Elympics.SnapshotAnalysis;
using GameEngineCore;
using MessagePack;
using UnityEngine.Assertions;

#pragma warning disable CS0618
#pragma warning disable CS0067

#nullable enable

namespace Elympics
{
    internal class GameEngineAdapter : IGameEngine
    {
        public event Action<byte[], string>? InGameDataForPlayerOnReliableChannelGenerated;
        public event Action<byte[], string>? InGameDataForPlayerOnUnreliableChannelGenerated;
        public event Action<byte[]>? InGameDataForSpectatorsOnReliableChannelGenerated;
        public event Action<byte[]>? InGameDataForSpectatorsOnUnreliableChannelGenerated;
        public event Action<ArraySegment<byte>>? SnapshotDataForReplayGenerated;
        public event Action<ArraySegment<byte>>? SnapshotReplayInitialized;
        public event Action<ResultMatchUserDatas?>? GameEnded;
        public event Action<ElympicsPlayer>? PlayerConnected;
        public event Action<ElympicsPlayer>? PlayerDisconnected;
        public event Action? Initialized;

        /// <remarks>
        /// Invokes <see cref="Initialized"/> every time action passed in OnInitialized is called, but only the first call is meaningful.
        /// There should be only one subscriber calling OnInitialized exactly once after it initializes.
        /// </remarks>
        internal event Action<(InitialMatchPlayerDatasGuid Data, Action OnInitialized)>? ReceivedInitialMatchPlayerDatas;

        public event Action<ElympicsRpcMessageList>? RpcMessageListReceived;
        /// <summary>Raised on the network thread, with the client's tick from <see cref="ElympicsReadyMessage.Tick"/>.</summary>
        internal event Action<ElympicsPlayer, long?>? PlayerReadyReceived;
        /// <summary>Raised on the network thread.</summary>
        internal event Action<ElympicsPlayer, ElympicsClientHelloMessage>? ClientHelloReceived;

        private InitialMatchData _initialMatchData = null!;
        private int UserCount => _initialMatchData.UserData.Count;
        private Dictionary<Guid, ElympicsPlayer> _userIdsToPlayers = null!;

        private readonly int _playerInputBufferSize;

        /// <summary>Network-thread callbacks can outlive the match and its world.</summary>
        private static ElympicsWorld? LiveWorld => ElympicsWorld.Current is { IsDisposed: false } current ? current : null;

        internal readonly ConcurrentDictionary<ElympicsPlayer, ElympicsInput> LatestSimulatedTickInput = new();
        internal ConcurrentDictionary<ElympicsPlayer, ElympicsDataWithTickBuffer<ElympicsInput>> PlayerInputBuffers { get; } = new();

        /// <summary>Records what the server's network thread receives and sends, for the replay. The adapter is server-only.</summary>
        internal SnapshotAnalysisCollector? ReplayRecorder { get; set; }

        internal GameEngineAdapter(ElympicsGameConfig elympicsGameConfig) =>
            _playerInputBufferSize = elympicsGameConfig.PredictionBufferSize;

        public void Initialize(InitialMatchData initialMatchData) => Initialize(initialMatchData, false);

        public void Initialize(InitialMatchData initialMatchData, bool isReplay)
        {
            _initialMatchData = initialMatchData;
            ElympicsLogger.State.SetMatchId(initialMatchData.MatchId.ToString());
            ElympicsLogger.State.SetRegion(initialMatchData.RegionName);
            ElympicsLogger.State.SetQueue(initialMatchData.QueueName);

            var userIds = initialMatchData.UserData.Select(userData => userData.UserId).ToList();
            _userIdsToPlayers = ElympicsPlayerAssociations.GetUserIdsToPlayers(userIds);

            foreach (var userId in userIds)
                PlayerInputBuffers[_userIdsToPlayers[userId]] = new ElympicsDataWithTickBuffer<ElympicsInput>(_playerInputBufferSize);

            var world = LiveWorld;
            Assert.IsNotNull(world);
            if (world != null)
                for (var i = 0; i < UserCount; i++)
                    world.RegisterPlayer(i);

            ReceivedInitialMatchPlayerDatas?.Invoke((new InitialMatchPlayerDatasGuid(initialMatchData, _userIdsToPlayers, isReplay), () => Initialized?.Invoke()));
        }

        public void OnInGameDataFromPlayerReliableReceived(byte[] data, string userId) =>
            ProcessReceivedInGameData(data, new Guid(userId), ReplayChannel.Reliable);

        public void OnInGameDataFromPlayerUnreliableReceived(byte[] data, string userId) =>
            ProcessReceivedInGameData(data, new Guid(userId), ReplayChannel.Unreliable);

        private void ProcessReceivedInGameData(byte[] data, Guid userId, ReplayChannel channel)
        {
            var player = _userIdsToPlayers[userId];
            var deserializedData = MessagePackSerializer.Deserialize<IToServer>(data);

            if (deserializedData is ElympicsInputList inputList)
                ProcessReceivedInputList(inputList, player, channel);
            else if (deserializedData is ElympicsRpcMessageList rpcMessageList)
            {
                var recorder = ReplayRecorder;
                var received = recorder is null ? null : rpcMessageList.Messages.ToArray();
                var outcomes = received is null ? null : new ReceivedRpcOutcome[received.Length];
                for (var i = rpcMessageList.Count - 1; i >= 0; i--)
                {
                    var sentTick = rpcMessageList[i].SentOnTick;
                    var sender = rpcMessageList[i].Sender;
                    if ((int)player != sender)
                    {
                        rpcMessageList.RemoveAt(i);
                        if (outcomes != null)
                            outcomes[i] = ReceivedRpcOutcome.SenderMismatch;
                        ElympicsLogger.LogWarning($"[RPC] RPC from Tick {sentTick} Sender {sender} userId: {DescribeRpcSender(sender)}"
                                                  + $" is not the same as socket owner {player} userId: {userId}. RPC will be not invoked.");
                    }
                }
                recorder?.RecordReceivedRpcPacket((int)player, channel, received!, outcomes!);

                if (rpcMessageList.Count > 0)
                    RpcMessageListReceived?.Invoke(rpcMessageList);
            }
            else if (deserializedData is ElympicsReadyMessage readyMessage)
                PlayerReadyReceived?.Invoke(player, readyMessage.Tick);
            else if (deserializedData is ElympicsClientHelloMessage clientHello)
                ClientHelloReceived?.Invoke(player, clientHello);
        }

        private string DescribeRpcSender(int sender) =>
            sender >= 0 && sender < _initialMatchData.UserData.Count ? _initialMatchData.UserData[sender].UserId.ToString() : $"index {sender} (out of range)";

        private void ProcessReceivedInputList(ElympicsInputList inputList, ElympicsPlayer player, ReplayChannel channel)
        {
            var playerIndex = (int)player;
            // Enqueue update for thread-safe drain at tick start
            var world = LiveWorld;
            world?.PlayerUpdateQueue.Enqueue(playerIndex, inputList.LastReceivedSnapshot);

            var recorder = ReplayRecorder;
            var records = recorder is null ? null : new ReceivedInputRecord[inputList.Values.Count];
            for (var i = 0; i < inputList.Values.Count; i++)
            {
                var value = inputList.Values[i];
                var outcome = AddInputToBuffer(value, player, value.Tick == inputList.Values[^1].Tick);
                if (records != null)
                    records[i] = new ReceivedInputRecord { Tick = value.Tick, Outcome = outcome, Input = value };
            }
            recorder?.RecordReceivedInputPacket(playerIndex, channel, inputList.LastReceivedSnapshot, records!);
        }

        private ReceivedInputOutcome AddInputToBuffer(ElympicsInput input, ElympicsPlayer player, bool latestInput)
        {
            input.Player = player;
            if (!PlayerInputBuffers.TryGetValue(player, out var buffer))
            {
                ElympicsLogger.LogWarning($"Input buffer for {player} not found.");
                return ReceivedInputOutcome.NoBuffer;
            }

            var added = buffer.TryAddData(input, out var isDuplicate);

            if (!added && latestInput)
                ElympicsLogger.LogWarning($"Input for Tick {input.Tick} from player {player} was not added to input buffer because it was not in range [{buffer.MinTick}, {buffer.MaxTick}].");
            if (!added)
                return ReceivedInputOutcome.OutsideBuffer;
            return isDuplicate ? ReceivedInputOutcome.Duplicate : ReceivedInputOutcome.Buffered;
        }

        internal void AddBotsOrClientsInServerInputToBuffer(ElympicsInput input) => _ = AddInputToBuffer(input, input.Player, true);

        public void OnPlayerConnected(string userId)
        {
            var player = _userIdsToPlayers[new Guid(userId)];
            ReplayRecorder?.RecordPlayerConnected((int)player);
            var world = LiveWorld;
            world?.ActivatePlayer((int)player);
            PlayerConnected?.Invoke(player);
        }

        public void OnPlayerDisconnected(string userId)
        {
            var player = _userIdsToPlayers[new Guid(userId)];
            PlayerDisconnected?.Invoke(player);
            var world = LiveWorld;
            world?.DeactivatePlayer((int)player);
        }

        public void Tick(long tick)
        {
            /* Using Unity Update instead. */
        }

        public event Action<(Guid UserId, float Score, string Metadata, DateTimeOffset UtcTime, TimeSpan GameplayTime)>? IntermediateScoreSubmitted;

        internal void SetLatestSimulatedInputTick(ElympicsPlayer player, ElympicsInput elympicsInput)
        {
            LatestSimulatedTickInput[player] = elympicsInput;
        }

        #region Replays

        internal void SaveSnapshotForReplay(ArraySegment<byte> data) => SnapshotDataForReplayGenerated?.Invoke(data);

        internal void SaveReplayInitData(ArraySegment<byte> initData) => SnapshotReplayInitialized?.Invoke(initData);

        #endregion

        internal void BroadcastDataToPlayers(IFromServer data, bool reliable)
        {
            var serializedData = MessagePackSerializer.Serialize(data);
            var sendData = reliable ? InGameDataForPlayerOnReliableChannelGenerated : InGameDataForPlayerOnUnreliableChannelGenerated;
            foreach (var userData in _initialMatchData.UserData)
                sendData?.Invoke(serializedData, userData.UserId.ToString());
        }

        internal void SendSnapshotsToPlayers(Dictionary<ElympicsPlayer, ElympicsSnapshot> snapshotPerPlayer)
        {
            var recorder = ReplayRecorder;
            foreach (var (player, snapshot) in snapshotPerPlayer)
            {
                recorder?.RecordSentSnapshot(snapshot.Tick, (int)player, snapshot.Data);
                SendDataToPlayer(snapshot, player, false);
            }
        }

        internal void SendGameStartToPlayers(ElympicsGameStartMessage gameStart, List<ElympicsPlayer> players)
        {
            var serializedData = MessagePackSerializer.Serialize<IFromServer>(gameStart);
            foreach (var player in players)
                SendSerializedDataToPlayer(serializedData, player, true);
        }

        internal void SendStartDelayToPlayer(ElympicsStartDelayMessage startDelay, ElympicsPlayer player) => SendDataToPlayer(startDelay, player, true);

        internal void SendServerHelloToPlayer(ElympicsServerHelloMessage serverHello, ElympicsPlayer player) => SendDataToPlayer(serverHello, player, true);

        private void SendDataToPlayer(IFromServer data, ElympicsPlayer player, bool reliable) =>
            SendSerializedDataToPlayer(MessagePackSerializer.Serialize(data), player, reliable);

        private void SendSerializedDataToPlayer(byte[] serializedData, ElympicsPlayer player, bool reliable)
        {
            var sendData = reliable ? InGameDataForPlayerOnReliableChannelGenerated : InGameDataForPlayerOnUnreliableChannelGenerated;
            var userId = _initialMatchData.UserData[(int)player].UserId;
            sendData?.Invoke(serializedData, userId.ToString());
        }

        internal void SubmitIntermediateScore(float score, ElympicsPlayer player, string metadata, DateTime utcTime, TimeSpan gameplayTime)
        {
            var userId = _initialMatchData.UserData[(int)player].UserId;
            IntermediateScoreSubmitted?.Invoke((userId, score, metadata, utcTime, gameplayTime));
        }

        internal void EndGame(ResultMatchPlayerDatas? result = null)
        {
            if (result == null)
            {
                GameEnded?.Invoke(null);
                return;
            }

            if (result.Count != UserCount)
            {
                ElympicsLogger.LogError($"Invalid length of match result: expected {UserCount}, " + $"has {result.Count}.");
                GameEnded?.Invoke(null);
                return;
            }

            var matchResult = new ResultMatchUserDatas();
            for (var i = 0; i < result.Count; i++)
            {
                var userId = _initialMatchData.UserData[i].UserId;
                matchResult.Add(new ResultMatchUserData
                {
                    UserId = userId.ToString(),
                    GameEngineData = result[i].GameEngineData,
                    MatchmakerData = result[i].MatchmakerData,
                });
            }

            GameEnded?.Invoke(matchResult);
        }
    }
}
