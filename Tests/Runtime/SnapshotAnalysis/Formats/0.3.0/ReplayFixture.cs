using System;
using System.Collections.Generic;
using System.Linq;
using Elympics.SnapshotAnalysis;

namespace Elympics.Tests.SnapshotAnalysis.Formats
{
    /// <summary>
    /// Content of the committed replay.bytes, written by the 0.3.0 collector and serializer (the file collector of the Editor). All values are MessagePack:
    /// the version string "0.3.0", then the LZ4-compressed init data (two players, the second a bot, and a custom matchmaking seed),
    /// then two LZ4-compressed packages, each followed by its checksum: 1000 snapshots, then the remaining 100 with the end record.
    /// A snapshot holds its tick and times, its factory state, and the states and metadata of three behaviours; a state or metadata list equal to the previous snapshot's is null.
    /// The input windows are not in the snapshots. The logs, each holding at least one entry:
    /// applied inputs of both players for every tick from the game start, player 1's repeated every 250 ticks (a repeat at tick 1000 refers to the input in the previous package);
    /// received input packets (an unreliable one with Buffered, late-Buffered, Duplicate and OutsideBuffer inputs, a reliable one, a reliable one from player 1's second connection, and one received after the last tick; late, outside-buffer and final-drain inputs keep their bytes);
    /// received RPC packets, three in arrival order: (1) three messages, two queued and one with a sender mismatch; (2) two messages, one with an argument of every supported type (null string included) and one to a missing behaviour;
    /// (3) one message from player 1's second connection; with invoked, ignored and BehaviourMissing records;
    /// sent RPCs (one reliable, one unreliable, each with an all-argument-types message); dispatched callbacks (two PlayerConnected, a PlayerDisconnected and player 1's second PlayerConnected); sent snapshots of both players for every fiftieth tick;
    /// and the end record (last tick, reason PlayersLeft, two packages).
    /// Each received packet takes the next ordinal of its player's connection and channel. Input and RPC packets share that counter, and it restarts with a new connection.
    /// So the RPC packet of the second connection has reliable ordinal 1, because the reliable input packet before it took 0.
    /// To rebuild the file, run this from a test in this assembly: an EditorSnapshotAnalysisCollector (it adds .snapshots to a file path without that extension) initialized with an ElympicsGameConfig from ScriptableObject.CreateInstance, CreateMatchData and LatestMessagePackSerializer.
    /// Set GameStartTick. For every tick call RecordTick, then CaptureSnapshot with CreateSnapshot(tick) and the previous tick's snapshot (null at tick 0).
    /// Then call RecordTrailingPackets, RecordMatchEnd with EndReason, and Dispose.
    /// Put that test in a temporary file next to this one and write outside the package. Compare the result with replay.bytes byte for byte,
    /// copy it over only for an intended change, and delete the temporary file and its .meta.
    /// The init data holds the default config's game name, id, version and tick duration, and the SDK version (0.31.1), so a rebuild with another SDK version differs there.
    /// A change of SnapshotCount also changes "the remaining 100" above, the repeated ticks listed in
    /// ReplayCompatibilityTests_0_3_0.AppliedInputLogHasOneRecordPerTickAndPlayer, and TrailingInputTick, which must stay after LastTick.
    /// The other event ticks must stay at or before LastTick, and ChunkSize a multiple of RepeatPeriod.
    /// </summary>
    internal static class ReplayFixture_0_3_0
    {
        public const string ResourceName = "replay.bytes";
        public const string Version = "0.3.0";
        public const int SnapshotCount = 1100;
        public const int ChunkSize = 1000;
        public const long GameStartTick = 10;
        public const long LastTick = SnapshotCount - 1;
        public const string Seed = "12345";
        public const MatchEndReason EndReason = MatchEndReason.PlayersLeft;
        public const int MetadataChangeTick = 700;
        public const long RepeatPeriod = 250;
        public const long FirstConnectTick = 5;
        public const long SecondConnectTick = 6;
        public const long DisconnectTick = 1020;
        public const long ReconnectTick = 1030;
        public const long ReconnectPacketTick = 1040;
        public const long ReconnectInvokeTick = 1041;
        public const long ArgumentPacketTick = 40;
        public const long ArgumentInvokeTick = 41;
        public const long InputPacketTick = 20;
        public const long ReliableInputPacketTick = 600;
        public const long RpcPacketTick = 30;
        public const long RpcInvokeTick = 31;
        public const long ReliableSentRpcTick = 700;
        public const long UnreliableSentRpcTick = 1050;
        public const long TrailingInputTick = 1105;
        public static readonly Guid FirstUserId = new("11111111-1111-1111-1111-111111111111");
        public static readonly Guid SecondUserId = new("22222222-2222-2222-2222-222222222222");
        public static readonly DateTime StartUtc = new(2026, 12, 14, 12, 0, 0, DateTimeKind.Utc);

        public static List<InitialMatchPlayerDataGuid> CreatePlayers() => new()
        {
            new InitialMatchPlayerDataGuid(ElympicsPlayer.FromIndex(0), new byte[] { 7 }, new[] { 1f }) { UserId = FirstUserId },
            new InitialMatchPlayerDataGuid(ElympicsPlayer.FromIndex(1), new byte[] { 8 }, new[] { 2f }) { UserId = SecondUserId, IsBot = true, BotDifficulty = 0.5 },
        };

        public static InitialMatchPlayerDatasGuid CreateMatchData() => new(CreatePlayers())
        {
            CustomMatchmakingData = new Dictionary<string, string> { { "seed", Seed } },
        };

        public static ElympicsInput CreateInput(long tick, int player) => new()
        {
            Tick = tick,
            Player = ElympicsPlayer.FromIndex(player),
            Data = new List<KeyValuePair<int, byte[]>> { new(10, new[] { (byte)(tick % 251), (byte)player }) },
        };

        public static bool HasInput(long tick) => tick >= GameStartTick;

        public static bool IsRepeatedInput(long tick, int player) => player == 1 && tick >= RepeatPeriod && tick % RepeatPeriod == 0;

        public static byte[] CreateState(int networkId, long tick) => networkId switch
        {
            1 => new[] { (byte)(tick / 7), (byte)(tick / 7 >> 8), (byte)1 },
            2 => new[] { (byte)(tick / 10), (byte)2 },
            _ => new byte[] { 3, 3, 3 },
        };

        public static List<ElympicsBehaviourMetadata> CreateMetadata(long tick) => new()
        {
            new() { Name = "Ball", NetworkId = 1, PredictableFor = ElympicsPlayer.All, VisibleFor = ElympicsPlayer.All, PrefabName = "BallPrefab", NetUpdateInterval = 1 },
            new() { Name = "Score", NetworkId = 2, PredictableFor = ElympicsPlayer.FromIndex(0), VisibleFor = ElympicsPlayer.FromIndex(0), PrefabName = "", NetUpdateInterval = tick < MetadataChangeTick ? 5 : 4 },
            new() { Name = "Arena", NetworkId = 3, PredictableFor = ElympicsPlayer.World, VisibleFor = ElympicsPlayer.World, PrefabName = "", NetUpdateInterval = 2 },
        };

        public static ElympicsSnapshotWithMetadata CreateSnapshot(long tick) => new(
            tick,
            StartUtc.AddMilliseconds(tick * 50),
            new FactoryState(new Dictionary<int, FactoryPartState> { { 0, new FactoryPartState(100, new DynamicElympicsBehaviourInstancesDataState(1, new Dictionary<int, DynamicElympicsBehaviourInstanceData> { { 50, new DynamicElympicsBehaviourInstanceData(51, new[] { 52 }, 1) } })) } }),
            new Dictionary<int, byte[]> { { 1, CreateState(1, tick) }, { 2, CreateState(2, tick) }, { 3, CreateState(3, tick) } },
            new Dictionary<int, TickToPlayerInput>(),
            StartUtc.AddMilliseconds(tick * 50 + 5),
            CreateMetadata(tick));

        public static ElympicsRpcMessage CreateRpc(int networkId, int methodId, int argument, int sender, long sentOnTick) => new()
        {
            NetworkId = networkId,
            MethodId = (ushort)methodId,
            Arguments = new object[] { argument },
            Sender = sender,
            SentOnTick = sentOnTick,
            ExecuteNotBeforeTick = sentOnTick + 1,
        };

        public static ElympicsRpcMessage[] CreateReceivedRpcs() => new[]
        {
            CreateRpc(1, 4, 7, 0, RpcPacketTick - 1),
            CreateRpc(2, 5, 8, 0, RpcPacketTick - 1),
            CreateRpc(3, 6, 9, 1, RpcPacketTick - 1),
        };

        public static object[] CreateAllArguments() => new object[]
        {
            true, (byte)200, (sbyte)-5, (short)-300, (ushort)60000, -70000, 4000000000u, -5000000000L, 10000000000000000000UL, 1.5f, 2.25, 'x', "héllo", null,
        };

        public static ElympicsRpcMessage CreateAllArgumentsRpc(int networkId, int sender, long sentOnTick)
        {
            var message = CreateRpc(networkId, 8, 0, sender, sentOnTick);
            message.Arguments = CreateAllArguments();
            return message;
        }

        public static ElympicsRpcMessage[] CreateArgumentRpcs() => new[]
        {
            CreateAllArgumentsRpc(1, 0, ArgumentPacketTick - 1),
            CreateRpc(99, 7, 1, 0, ArgumentPacketTick - 1),
        };

        public static ElympicsRpcMessage[] CreateReconnectRpcs() => new[] { CreateRpc(2, 5, 6, 1, ReconnectPacketTick - 1) };

        public static ReceivedRpcOutcome[] CreateQueuedOutcomes(int count) => Enumerable.Repeat(ReceivedRpcOutcome.Queued, count).ToArray();

        private static void RecordInvoked(SnapshotAnalysisCollector collector, long tick, ElympicsRpcMessage[] messages, int connection, int ordinal, params RpcInvokeOutcome[] outcomes)
        {
            for (var i = 0; i < outcomes.Length; i++)
            {
                messages[i].ReplayOrigin = new ReplayRpcOrigin { IsSet = true, Connection = connection, Channel = ReplayChannel.Reliable, Ordinal = ordinal, IndexInPacket = i };
                collector.RecordRpcInvoked(tick, messages[i], outcomes[i]);
            }
        }

        public static ReceivedRpcOutcome[] CreateReceivedRpcOutcomes() => new[] { ReceivedRpcOutcome.Queued, ReceivedRpcOutcome.Queued, ReceivedRpcOutcome.SenderMismatch };

        public static ReceivedInputRecord[] CreateUnreliableInputs() => new[]
        {
            new ReceivedInputRecord { Tick = 21, Outcome = ReceivedInputOutcome.Buffered, Input = CreateInput(21, 0) },
            new ReceivedInputRecord { Tick = 15, Outcome = ReceivedInputOutcome.Buffered, Input = CreateInput(15, 0) },
            new ReceivedInputRecord { Tick = 22, Outcome = ReceivedInputOutcome.Duplicate, Input = CreateInput(22, 0) },
            new ReceivedInputRecord { Tick = 3, Outcome = ReceivedInputOutcome.OutsideBuffer, Input = CreateInput(3, 0) },
        };

        public static bool HasSentSnapshot(long tick) => tick % 50 == 0;

        public static int[] CreateSentSnapshotIds(int player) => player == 0 ? new[] { 1, 2, 3 } : new[] { 1, 3 };

        /// <summary>Records what the server logged before it captured the snapshot of <paramref name="tick"/>.</summary>
        public static void RecordTick(SnapshotAnalysisCollector collector, long tick)
        {
            if (tick == FirstConnectTick)
                collector.RecordPlayerConnected(0);
            if (tick == SecondConnectTick)
                collector.RecordPlayerConnected(1);
            if (tick is FirstConnectTick or SecondConnectTick)
                collector.RecordDispatchedCallback(tick, ReplayCallbackKind.PlayerConnected, (int)(tick - FirstConnectTick));
            if (tick == DisconnectTick)
                collector.RecordDispatchedCallback(tick, ReplayCallbackKind.PlayerDisconnected, 1);
            if (tick == ReconnectTick)
            {
                collector.RecordPlayerConnected(1);
                collector.RecordDispatchedCallback(tick, ReplayCallbackKind.PlayerConnected, 1);
            }

            if (tick == InputPacketTick)
                collector.RecordReceivedInputPacket(0, ReplayChannel.Unreliable, 18, CreateUnreliableInputs());
            if (tick == ReliableInputPacketTick)
                collector.RecordReceivedInputPacket(1, ReplayChannel.Reliable, 590, new[] { new ReceivedInputRecord { Tick = 601, Outcome = ReceivedInputOutcome.Buffered, Input = CreateInput(601, 1) } });
            if (tick == RpcPacketTick)
                collector.RecordReceivedRpcPacket(0, ReplayChannel.Reliable, CreateReceivedRpcs(), CreateReceivedRpcOutcomes());
            if (tick == ArgumentPacketTick)
                collector.RecordReceivedRpcPacket(0, ReplayChannel.Reliable, CreateArgumentRpcs(), CreateQueuedOutcomes(2));
            if (tick == ReconnectPacketTick)
            {
                collector.RecordReceivedInputPacket(1, ReplayChannel.Reliable, 1035, new[] { new ReceivedInputRecord { Tick = 1041, Outcome = ReceivedInputOutcome.Buffered, Input = CreateInput(1041, 1) } });
                collector.RecordReceivedRpcPacket(1, ReplayChannel.Reliable, CreateReconnectRpcs(), CreateQueuedOutcomes(1));
            }
            collector.DrainReceivedPackets(tick);

            if (HasInput(tick))
                for (var player = 0; player < 2; player++)
                {
                    var repeated = IsRepeatedInput(tick, player);
                    collector.RecordAppliedInput(tick, player, repeated ? null : CreateInput(tick, player), repeated);
                }

            if (tick == RpcInvokeTick)
                RecordInvoked(collector, tick, CreateReceivedRpcs(), 0, 0, RpcInvokeOutcome.Invoked, RpcInvokeOutcome.Ignored);
            if (tick == ArgumentInvokeTick)
                RecordInvoked(collector, tick, CreateArgumentRpcs(), 0, 1, RpcInvokeOutcome.Invoked, RpcInvokeOutcome.BehaviourMissing);
            if (tick == ReconnectInvokeTick)
                RecordInvoked(collector, tick, CreateReconnectRpcs(), 1, 1, RpcInvokeOutcome.Invoked);
            if (tick == ReliableSentRpcTick)
                collector.RecordSentRpcs(tick, true, new ElympicsRpcMessageList { Messages = new List<ElympicsRpcMessage> { CreateRpc(2, 5, 1, 1, tick), CreateAllArgumentsRpc(2, 1, tick) } });
            if (tick == UnreliableSentRpcTick)
                collector.RecordSentRpcs(tick, false, new ElympicsRpcMessageList { Messages = new List<ElympicsRpcMessage> { CreateRpc(1, 4, 2, 0, tick), CreateRpc(3, 6, 3, 0, tick), CreateAllArgumentsRpc(3, 0, tick) } });

            for (var player = 0; player < 2 && HasSentSnapshot(tick); player++)
            {
                var data = new Dictionary<int, byte[]>();
                foreach (var id in CreateSentSnapshotIds(player))
                    data.Add(id, null);
                collector.RecordSentSnapshot(tick, player, data);
            }
        }

        /// <summary>Records what arrives after the last tick, before the collector is disposed.</summary>
        public static void RecordTrailingPackets(SnapshotAnalysisCollector collector) =>
            collector.RecordReceivedInputPacket(0, ReplayChannel.Unreliable, LastTick, new[] { new ReceivedInputRecord { Tick = TrailingInputTick, Outcome = ReceivedInputOutcome.Buffered, Input = CreateInput(TrailingInputTick, 0) } });
    }
}
