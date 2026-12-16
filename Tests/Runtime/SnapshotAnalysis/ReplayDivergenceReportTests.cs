using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using Elympics.SnapshotAnalysis;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace Elympics.Tests.SnapshotAnalysis
{
    [TestFixture]
    [Category("Core")]
    public class ReplayDivergenceReportTests
    {
        private static readonly Guid MatchId = new("a1b2c3d4-0000-0000-0000-000000000001");
        private string _directory;

        [SetUp]
        public void SetUp()
        {
            _directory = Path.Combine(Application.temporaryCachePath, $"replay-report-test-{Guid.NewGuid():N}");
            _ = Directory.CreateDirectory(_directory);
        }

        [TearDown]
        public void TearDown() => Directory.Delete(_directory, true);

        [Test]
        public void TheReportVersionAndTopLevelFieldsArePinned()
        {
            var fields = typeof(ReplayDivergenceReport.ReportData).GetFields(BindingFlags.Public | BindingFlags.Instance).Select(x => x.Name);

            Assert.That(ReplayDivergenceReport.ReportVersion, Is.EqualTo("1.0.0"));
            Assert.That(fields, Is.EquivalentTo(new[] { "reportVersion", "replay", "ticksSimulated", "gameExceptions", "firstDivergentTick", "ignoredEndGame", "divergences" }));
        }

        [Test]
        public void TheJsonReportRoundTripsEveryValue()
        {
            var report = new ReplayDivergenceReport();
            report.NoteTickSimulated();
            report.NoteGameCodeEndGame(9, MatchEndReason.PlayersLeft);
            _ = report.RecordDivergence(4, 7, "Ball", "Rigidbody", 1, "Velocity", "(1, 0)", "(1, 0.2)");

            var json = report.FormatReport(CreateReplay(), "C:/replays/match.snapshots", 3, 12);
            var parsed = JsonUtility.FromJson<ReplayDivergenceReport.ReportData>(json);

            Assert.That(parsed.reportVersion, Is.EqualTo("1.0.0"));
            Assert.That(parsed.replay.path, Is.EqualTo("C:/replays/match.snapshots"));
            Assert.That(parsed.replay.format, Is.EqualTo("0.3.0"));
            Assert.That(parsed.replay.game, Is.EqualTo("MyGame"));
            Assert.That(parsed.replay.gameVersion, Is.EqualTo("1.2"));
            Assert.That(parsed.replay.sdk, Is.EqualTo("0.32.0"));
            Assert.That(parsed.replay.firstTick, Is.EqualTo(3));
            Assert.That(parsed.replay.lastTick, Is.EqualTo(12));
            Assert.That(parsed.replay.hasRpcLogs, Is.False);
            Assert.That(parsed.replay.complete, Is.True);
            Assert.That(parsed.ticksSimulated, Is.EqualTo(1));
            Assert.That(parsed.firstDivergentTick, Is.EqualTo(4));
            Assert.That(parsed.ignoredEndGame.tick, Is.EqualTo(9));
            Assert.That(parsed.ignoredEndGame.reason, Is.EqualTo(nameof(MatchEndReason.PlayersLeft)));
            Assert.That(parsed.divergences, Has.Count.EqualTo(1));
            var entry = parsed.divergences[0];
            Assert.That((entry.tick, entry.networkId, entry.behaviour, entry.component, entry.componentIndex, entry.field, entry.resimulated, entry.recorded),
                Is.EqualTo((4L, 7, "Ball", "Rigidbody", 1, "Velocity", "(1, 0)", "(1, 0.2)")));
        }

        [Test]
        public void AReportWithoutDivergenceOrEndGameUsesTheNoneMarkers()
        {
            var parsed = JsonUtility.FromJson<ReplayDivergenceReport.ReportData>(new ReplayDivergenceReport().FormatReport(CreateReplay(), null, 0, 0));

            Assert.That(parsed.replay.path, Is.EqualTo(ReplayDivergenceReport.InMemoryPath));
            Assert.That(parsed.firstDivergentTick, Is.EqualTo(-1));
            Assert.That(parsed.ignoredEndGame.tick, Is.EqualTo(-1));
            Assert.That(parsed.divergences, Is.Empty);
        }

        [Test]
        public void AReplayWithAnAppliedInputLogHasRpcLogsAndATruncatedOneIsIncomplete()
        {
            var initData = CreateReplay().InitData;
            var replay = new SnapshotReplayData { InitData = initData, AppliedInputsByTick = new(), IsTruncated = true };

            var parsed = JsonUtility.FromJson<ReplayDivergenceReport.ReportData>(new ReplayDivergenceReport().FormatReport(replay, null, 0, 0));

            Assert.That(parsed.replay.hasRpcLogs, Is.True);
            Assert.That(parsed.replay.complete, Is.False);
        }

        [Test]
        public void TheSameFieldNameInTwoComponentsOfABehaviourIsReportedTwice()
        {
            var report = new ReplayDivergenceReport();

            var first = report.RecordDivergence(3, 7, "Ball", "Mover", 0, "Count", "1", "2");
            var second = report.RecordDivergence(3, 7, "Ball", "Counter", 1, "Count", "1", "2");
            var repeated = report.RecordDivergence(4, 7, "Ball", "Counter", 1, "Count", "3", "4");

            Assert.That(first, Is.True);
            Assert.That(second, Is.True);
            Assert.That(repeated, Is.False);
            Assert.That(report.DivergenceCount, Is.EqualTo(2));
            Assert.That(report.IsReported(7, 0, "Count"), Is.True);
            Assert.That(report.IsReported(7, 1, "Count"), Is.True);
        }

        [Test]
        public void ADivergenceDetailIsPartOfItsOwnWarning()
        {
            var report = new ReplayDivergenceReport();
            LogAssert.Expect(LogType.Warning, new Regex(@"field \(layout\).*\n.*ArgumentOutOfRangeException"));

            _ = report.RecordDivergence(3, 7, "Ball", string.Empty, -1, ReplayDivergenceReport.LayoutField, "4 bytes", "8 bytes", new ArgumentOutOfRangeException("x").ToString());
        }

        private static SnapshotReplayData CreateReplay()
        {
            var initData = new SnapshotSaverInitData("0.3.0", "MyGame", "game-id", "1.2", 2, "0.32.0", 1f / 30, new CollectorMatchData(), Array.Empty<byte>(), Array.Empty<InitialMatchPlayerDataGuid>());
            return new SnapshotReplayData { InitData = initData };
        }

        [TestCase("/")]
        [TestCase("\\")]
        public void APathWithATrailingSeparatorGetsTheDefaultFileName(string separator)
        {
            var path = ReplayDivergenceReport.ResolvePath(Path.Combine(_directory, "missing") + separator, null, MatchId);

            Assert.That(path, Is.EqualTo(Path.Combine(Path.Combine(_directory, "missing") + separator, $"replay-report-{MatchId}.json")));
        }

        [Test]
        public void AnExistingDirectoryGetsTheDefaultFileName()
        {
            var path = ReplayDivergenceReport.ResolvePath(_directory, "replay.snapshots", MatchId);

            Assert.That(path, Is.EqualTo(Path.Combine(_directory, $"replay-report-{MatchId}.json")));
        }

        [Test]
        public void AFilePathIsUsedAsIs()
        {
            var configured = Path.Combine(_directory, "out.json");

            Assert.That(ReplayDivergenceReport.ResolvePath(configured, "replay.snapshots", MatchId), Is.EqualTo(configured));
        }

        [Test]
        public void WithoutAConfiguredPathTheReportSitsNextToTheReplay()
        {
            var path = ReplayDivergenceReport.ResolvePath(null, "C:/replays/match.snapshots", MatchId);

            Assert.That(path, Is.EqualTo("C:/replays/match.snapshots.report.json"));
        }

        [Test]
        public void WithoutAnyPathTheReportGoesToThePersistentDataPath()
        {
            var path = ReplayDivergenceReport.ResolvePath(" ", null, MatchId);

            Assert.That(path, Is.EqualTo(Path.Combine(Application.persistentDataPath, $"replay-report-{MatchId}.json")));
        }
    }
}
