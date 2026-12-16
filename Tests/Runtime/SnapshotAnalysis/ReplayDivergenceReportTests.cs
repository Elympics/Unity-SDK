using System;
using System.IO;
using Elympics.SnapshotAnalysis;
using NUnit.Framework;
using UnityEngine;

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

        [TestCase("/")]
        [TestCase("\\")]
        public void APathWithATrailingSeparatorGetsTheDefaultFileName(string separator)
        {
            var path = ReplayDivergenceReport.ResolvePath(Path.Combine(_directory, "missing") + separator, null, MatchId);

            Assert.That(path, Is.EqualTo(Path.Combine(Path.Combine(_directory, "missing") + separator, $"replay-report-{MatchId}.txt")));
        }

        [Test]
        public void AnExistingDirectoryGetsTheDefaultFileName()
        {
            var path = ReplayDivergenceReport.ResolvePath(_directory, "replay.snapshots", MatchId);

            Assert.That(path, Is.EqualTo(Path.Combine(_directory, $"replay-report-{MatchId}.txt")));
        }

        [Test]
        public void AFilePathIsUsedAsIs()
        {
            var configured = Path.Combine(_directory, "out.txt");

            Assert.That(ReplayDivergenceReport.ResolvePath(configured, "replay.snapshots", MatchId), Is.EqualTo(configured));
        }

        [Test]
        public void WithoutAConfiguredPathTheReportSitsNextToTheReplay()
        {
            var path = ReplayDivergenceReport.ResolvePath(null, "C:/replays/match.snapshots", MatchId);

            Assert.That(path, Is.EqualTo("C:/replays/match.snapshots.report.txt"));
        }

        [Test]
        public void WithoutAnyPathTheReportGoesToThePersistentDataPath()
        {
            var path = ReplayDivergenceReport.ResolvePath(" ", null, MatchId);

            Assert.That(path, Is.EqualTo(Path.Combine(Application.persistentDataPath, $"replay-report-{MatchId}.txt")));
        }
    }
}
