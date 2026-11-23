using System.Reflection;
using NUnit.Framework;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Elympics.Tests
{
    [TestFixture]
    [Category("Core")]
    public class ElympicsGameConfigGameStartTests
    {
        private ElympicsGameConfig _config;

        [SetUp]
        public void SetUp() => _config = ScriptableObject.CreateInstance<ElympicsGameConfig>();

        [TearDown]
        public void TearDown() => Object.DestroyImmediate(_config);

        [TestCase(0f, 30, 0L, Description = "No delay.")]
        [TestCase(1f, 30, 30L, Description = "Seconds are converted to ticks.")]
        [TestCase(0.5f, 30, 15L, Description = "A delay shorter than the prediction limit is kept.")]
        [TestCase(1.01f, 30, 31L, Description = "Seconds are rounded up to whole ticks.")]
        [TestCase(2f, 60, 120L, Description = "Ticks per second scale the delay.")]
        public void GameStartDelayTicksIsTheConfiguredDelay(float seconds, int ticksPerSecond, long expectedTicks)
        {
            SetField("startDelayAfterReadySeconds", seconds);
            SetField("ticksPerSecond", ticksPerSecond);

            Assert.That(_config.GameStartDelayTicks, Is.EqualTo(expectedTicks));
        }

        // 30 ticks: the default total prediction limit (2 + 1 + 25) plus the 2-tick margin.
        [TestCase(1, 0f, 0L, Description = "A single human gets the configured delay.")]
        [TestCase(2, 0f, 30L, Description = "More humans get at least the minimum.")]
        [TestCase(3, 0.5f, 30L, Description = "A configured delay shorter than the minimum is raised.")]
        [TestCase(2, 2f, 60L, Description = "A configured delay longer than the minimum is kept.")]
        public void StartDelayHasAMinimumOnlyWithMoreThanOneHuman(int humanCount, float seconds, long expectedTicks)
        {
            SetField("startDelayAfterReadySeconds", seconds);

            Assert.That(_config.GetStartDelayTicks(humanCount, true), Is.EqualTo(expectedTicks));
        }

        [Test]
        public void StartDelayHasTheMinimumWithAnUnknownReadyTick() => Assert.That(_config.GetStartDelayTicks(1, false), Is.EqualTo(30L));

        [Test]
        public void StartDelayHasTheMinimumWithoutReconciliation()
        {
            SetField("reconciliationFrequency", ElympicsGameConfig.ReconciliationFrequencyEnum.Never);

            Assert.That(_config.GetStartDelayTicks(1, true), Is.EqualTo(30L));
        }

        [Test]
        public void StartDelayDefaultsToZero() => Assert.That(_config.GameStartDelayTicks, Is.EqualTo(0L));

        [TestCase(1f, 0L, Description = "The old default isn't carried over.")]
        [TestCase(3f, 90L, Description = "A tuned value is carried over.")]
        [TestCase(0f, 0L, Description = "No delay stays no delay.")]
        public void StartDelayUnderTheOldSerializedNameIsMigratedUnlessItIsTheOldDefault(float oldSeconds, long expectedTicks)
        {
            JsonUtility.FromJsonOverwrite($"{{\"gameStartDelaySeconds\": {oldSeconds.ToString(System.Globalization.CultureInfo.InvariantCulture)}}}", _config);

            Assert.That(_config.GameStartDelayTicks, Is.EqualTo(expectedTicks));
        }

        [Test]
        public void StartDelayIsKeptWhenTheOldSerializedNameIsMissing()
        {
            JsonUtility.FromJsonOverwrite("{\"startDelayAfterReadySeconds\": 2.0}", _config);

            Assert.That(_config.GameStartDelayTicks, Is.EqualTo(60L));
        }

        private void SetField(string name, object value) =>
            typeof(ElympicsGameConfig).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(_config, value);
    }
}
