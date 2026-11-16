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

        [Test]
        public void StartDelayDefaultsToZero() => Assert.That(_config.GameStartDelayTicks, Is.EqualTo(0L));

        [Test]
        public void StartDelayUnderTheOldSerializedNameIsNotLoaded()
        {
            JsonUtility.FromJsonOverwrite("{\"gameStartDelaySeconds\": 1.0}", _config);

            Assert.That(_config.GameStartDelayTicks, Is.EqualTo(0L));
        }

        private void SetField(string name, object value) =>
            typeof(ElympicsGameConfig).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(_config, value);
    }
}
