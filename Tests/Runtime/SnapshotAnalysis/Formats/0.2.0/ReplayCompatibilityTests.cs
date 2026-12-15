#if UNITY_EDITOR
using System.IO;
using System.Linq;
using Elympics.SnapshotAnalysis;
using Elympics.SnapshotAnalysis.Serialization;
using NUnit.Framework;

namespace Elympics.Tests.SnapshotAnalysis.Formats
{
    public class ReplayCompatibilityTests_0_2_0
    {
        private SnapshotReplayData _replay;

        [SetUp]
        public void SetUp()
        {
            var package = UnityEditor.PackageManager.PackageInfo.FindForAssembly(typeof(SnapshotDeserializer).Assembly);
            var path = Path.Combine(package.resolvedPath, "Tests", "Runtime", "SnapshotAnalysis", "Formats", "0.2.0", ReplayFixture_0_2_0.ResourceName);
            using var stream = new MemoryStream(File.ReadAllBytes(path));
            _replay = SnapshotDeserializer.DeserializeSnapshots(stream);
        }

        [Test]
        public void InitDataIsLoaded()
        {
            Assert.AreEqual("0.2.0", _replay.InitData.SnapshotSaverVersion);
            Assert.AreEqual(2, _replay.InitData.PlayerData.Count);
            Assert.AreEqual(ReplayFixture_0_2_0.FirstUserId, _replay.InitData.PlayerData[0].UserId);
            Assert.AreEqual(ReplayFixture_0_2_0.SecondUserId, _replay.InitData.PlayerData[1].UserId);
            Assert.IsTrue(_replay.InitData.PlayerData[1].IsBot);
            Assert.AreEqual(ElympicsPlayer.FromIndex(0), _replay.InitData.PlayerData[0].Player);
            Assert.AreEqual(ElympicsPlayer.FromIndex(1), _replay.InitData.PlayerData[1].Player);
            Assert.AreEqual("12345", _replay.InitData.CollectorMatchData.CustomMatchmakingData["seed"]);
            Assert.AreEqual(ReplayFixture_0_2_0.GameStartTick, _replay.GameStartTick);
        }

        [Test]
        public void AllSnapshotsAreLoadedWithRestoredStates()
        {
            Assert.AreEqual(ReplayFixture_0_2_0.SnapshotCount, _replay.Snapshots.Count);
            for (var tick = 0L; tick <= ReplayFixture_0_2_0.LastTick; tick++)
            {
                var snapshot = _replay.Snapshots[tick];
                Assert.AreEqual(tick, snapshot.Tick);
                foreach (var id in new[] { 1, 2, 3 })
                    CollectionAssert.AreEqual(ReplayFixture_0_2_0.CreateState(id, tick), snapshot.Data[id], $"state {id} at tick {tick}");
                Assert.AreEqual(3, snapshot.Metadata.Count);
                Assert.AreEqual("BallPrefab", snapshot.Metadata[0].PrefabName);
                Assert.AreEqual(ElympicsPlayer.FromIndex(0), snapshot.Metadata[1].PredictableFor);
                Assert.AreEqual(100, snapshot.Factory.Parts[0].CurrentNetworkId);
            }
        }

        [Test]
        public void MetadataIsVisibleForAllAndUpdatedEveryTick()
        {
            foreach (var snapshot in _replay.Snapshots.Values)
                foreach (var metadata in snapshot.Metadata)
                {
                    Assert.AreEqual(ElympicsPlayer.All, metadata.VisibleFor);
                    Assert.AreEqual(1, metadata.NetUpdateInterval);
                }
        }

        [Test]
        public void AppliedInputsAreTakenFromTheInputWindows()
        {
            for (var tick = 0L; tick <= ReplayFixture_0_2_0.LastTick; tick++)
                for (var player = 0; player < 2; player++)
                {
                    var found = _replay.TryGetAppliedInput(tick, player, out var applied);
                    Assert.AreEqual(ReplayFixture_0_2_0.HasInput(tick), found, $"tick {tick} player {player}");
                    if (!found)
                        continue;
                    Assert.IsFalse(applied.IsRepeated);
                    CollectionAssert.AreEqual(ReplayFixture_0_2_0.CreateInput(tick, player), applied.Input.Data.Single().Value);
                }
        }

        [Test]
        public void SnapshotsKeepTheirInputWindows()
        {
            var snapshot = _replay.Snapshots[500];
            Assert.AreEqual(2, snapshot.TickToPlayersInputData.Count);
            var window = snapshot.TickToPlayersInputData[1].Data;
            CollectionAssert.AreEqual(Enumerable.Range(500 - ReplayFixture_0_2_0.InputWindowRadius, 2 * ReplayFixture_0_2_0.InputWindowRadius + 1).Select(x => (long)x), window.Keys.OrderBy(x => x));
            CollectionAssert.AreEqual(ReplayFixture_0_2_0.CreateInput(500, 1), window[500].Data.Single().Value);
        }
    }
}
#endif
