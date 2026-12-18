using System;
using System.Collections.Generic;

namespace Elympics.Tests.SnapshotAnalysis.Formats
{
    /// <summary>
    /// Content of the committed replay.bytes, written by the 0.2.0 collector and serializer. All values are MessagePack:
    /// the version string "0.2.0", then the LZ4-compressed init data (two players, the second a bot, and a custom matchmaking seed),
    /// then two LZ4-compressed packages: 1000 snapshots, then the remaining 100. Each package carries the game start tick.
    /// There are no logs and no checksums. A snapshot holds its tick and times, its factory state, the states and metadata of three behaviours
    /// (a state equal to the previous snapshot's is null), and, from the game start tick on, the inputs of both players for its own tick (an input window of one).
    /// It was written at commit 2b3ad20f (before 9d48de08, which changed the metadata layout but still writes 0.2.0; the commit between them only adds tests) with this file copied in:
    /// an EditorSnapshotAnalysisCollector initialized with an ElympicsGameConfig from ScriptableObject.CreateInstance, match data made of CreatePlayers
    /// and only the custom matchmaking value seed = "12345", and LatestMessagePackSerializer. Set GameStartTick,
    /// then for every tick call CaptureSnapshot with CreateSnapshot(tick) and the previous tick's snapshot (null at tick 0), then Dispose.
    /// Run it from a temporary test in a scratch worktree at 2b3ad20f, with this file at the same path there, writing outside the package.
    /// Compare the result with replay.bytes byte for byte, copy it over only for an intended change, and delete the worktree.
    /// The init data holds the default config's game name, id, version and tick duration, and the SDK version (0.31.1), so a rebuild with another SDK version differs there.
    /// </summary>
    internal static class ReplayFixture_0_2_0
    {
        public const string ResourceName = "replay.bytes";
        public const int SnapshotCount = 1100;
        public const long GameStartTick = 10;
        public const int InputWindowRadius = 0;
        public const long LastTick = SnapshotCount - 1;
        public static readonly Guid FirstUserId = new("11111111-1111-1111-1111-111111111111");
        public static readonly Guid SecondUserId = new("22222222-2222-2222-2222-222222222222");
        public static readonly DateTime StartUtc = new(2026, 12, 14, 12, 0, 0, DateTimeKind.Utc);

        public static List<InitialMatchPlayerDataGuid> CreatePlayers() => new()
        {
            new InitialMatchPlayerDataGuid(ElympicsPlayer.FromIndex(0), new byte[] { 7 }, new[] { 1f }) { UserId = FirstUserId },
            new InitialMatchPlayerDataGuid(ElympicsPlayer.FromIndex(1), new byte[] { 8 }, new[] { 2f }) { UserId = SecondUserId, IsBot = true, BotDifficulty = 0.5 },
        };

        public static byte[] CreateInput(long tick, int player) => new[] { (byte)(tick % 251), (byte)player };

        public static bool HasInput(long tick) => tick >= GameStartTick;

        public static byte[] CreateState(int networkId, long tick) => networkId switch
        {
            1 => new[] { (byte)tick, (byte)(tick >> 8), (byte)1 },
            2 => new[] { (byte)(tick / 10), (byte)2 },
            _ => new byte[] { 3, 3, 3 },
        };

        public static ElympicsSnapshotWithMetadata CreateSnapshot(long tick)
        {
            var inputs = new Dictionary<int, TickToPlayerInput>();
            for (var player = 0; player < 2; player++)
            {
                var data = new Dictionary<long, ElympicsSnapshotPlayerInput>();
                for (var t = Math.Max(GameStartTick, tick - InputWindowRadius); t <= tick + InputWindowRadius; t++)
                    data.Add(t, new ElympicsSnapshotPlayerInput { Data = new List<KeyValuePair<int, byte[]>> { new(10, CreateInput(t, player)) } });
                inputs[player] = new TickToPlayerInput { Data = data };
            }
            return new ElympicsSnapshotWithMetadata(
                tick,
                StartUtc.AddMilliseconds(tick * 50),
                new FactoryState(new Dictionary<int, FactoryPartState> { { 0, new FactoryPartState(100, new DynamicElympicsBehaviourInstancesDataState(1, new Dictionary<int, DynamicElympicsBehaviourInstanceData> { { 50, new DynamicElympicsBehaviourInstanceData(51, new[] { 52 }, 1) } })) } }),
                new Dictionary<int, byte[]> { { 1, CreateState(1, tick) }, { 2, CreateState(2, tick) }, { 3, CreateState(3, tick) } },
                inputs,
                StartUtc.AddMilliseconds(tick * 50 + 5),
                new List<ElympicsBehaviourMetadata>
                {
                    new() { Name = "Ball", NetworkId = 1, PredictableFor = ElympicsPlayer.All, PrefabName = "BallPrefab" },
                    new() { Name = "Score", NetworkId = 2, PredictableFor = ElympicsPlayer.FromIndex(0), PrefabName = "" },
                    new() { Name = "Arena", NetworkId = 3, PredictableFor = ElympicsPlayer.World, PrefabName = "" },
                });
        }
    }
}
