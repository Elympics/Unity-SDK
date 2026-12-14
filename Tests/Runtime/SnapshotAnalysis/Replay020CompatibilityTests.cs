#if UNITY_EDITOR
using System.IO;
using System.Linq;
using Elympics.SnapshotAnalysis;
using Elympics.SnapshotAnalysis.Serialization;
using NUnit.Framework;

namespace Elympics.Tests.SnapshotAnalysis
{
    public class Replay020CompatibilityTests
    {
        private SnapshotReplayData _replay;

        [SetUp]
        public void SetUp()
        {
            var package = UnityEditor.PackageManager.PackageInfo.FindForAssembly(typeof(SnapshotDeserializer).Assembly);
            var path = Path.Combine(package.resolvedPath, "Tests", "Runtime", "SnapshotAnalysis", Replay020Fixture.ResourceName);
            using var stream = new MemoryStream(File.ReadAllBytes(path));
            _replay = SnapshotDeserializer.DeserializeSnapshots(stream);
        }

        [Test]
        public void InitDataIsLoaded()
        {
            Assert.AreEqual("0.2.0", _replay.InitData.SnapshotSaverVersion);
            Assert.AreEqual(2, _replay.InitData.PlayerData.Count);
            Assert.AreEqual(Replay020Fixture.FirstUserId, _replay.InitData.PlayerData[0].UserId);
            Assert.AreEqual(Replay020Fixture.SecondUserId, _replay.InitData.PlayerData[1].UserId);
            Assert.IsTrue(_replay.InitData.PlayerData[1].IsBot);
            Assert.AreEqual("12345", _replay.InitData.CollectorMatchData.CustomMatchmakingData["seed"]);
            Assert.AreEqual(Replay020Fixture.GameStartTick, _replay.GameStartTick);
        }

        [Test]
        public void AllSnapshotsAreLoadedWithRestoredStates()
        {
            Assert.AreEqual(Replay020Fixture.SnapshotCount, _replay.Snapshots.Count);
            for (var tick = 0L; tick <= Replay020Fixture.LastTick; tick++)
            {
                var snapshot = _replay.Snapshots[tick];
                Assert.AreEqual(tick, snapshot.Tick);
                foreach (var id in new[] { 1, 2, 3 })
                    CollectionAssert.AreEqual(Replay020Fixture.CreateState(id, tick), snapshot.Data[id], $"state {id} at tick {tick}");
                Assert.AreEqual(3, snapshot.Metadata.Count);
                Assert.AreEqual("BallPrefab", snapshot.Metadata[0].PrefabName);
                Assert.AreEqual(ElympicsPlayer.FromIndex(0), snapshot.Metadata[1].PredictableFor);
                Assert.AreEqual(100, snapshot.Factory.Parts[0].CurrentNetworkId);
            }
        }

        [Test]
        public void SnapshotsKeepTheirInputWindows()
        {
            var snapshot = _replay.Snapshots[500];
            Assert.AreEqual(2, snapshot.TickToPlayersInputData.Count);
            var window = snapshot.TickToPlayersInputData[1].Data;
            CollectionAssert.AreEqual(Enumerable.Range(496, 7).Select(x => (long)x), window.Keys.OrderBy(x => x));
            CollectionAssert.AreEqual(Replay020Fixture.CreateInput(500, 1), window[500].Data.Single().Value);
        }
    }
}
#endif
