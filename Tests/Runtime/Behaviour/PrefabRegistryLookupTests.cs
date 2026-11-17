using NUnit.Framework;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Elympics.Tests
{
    [TestFixture]
    [Category("Core")]
    public class PrefabRegistryLookupTests
    {
        private GameObject _inResources;
        private GameObject _spawnable;
        private GameObject _unregistered;
        private PrefabRegistryLookup _lookup;

        [SetUp]
        public void SetUp()
        {
            _inResources = new GameObject("InResources");
            _spawnable = new GameObject("Spawnable");
            _unregistered = new GameObject("Unregistered");
            var registry = ScriptableObject.CreateInstance<ElympicsPrefabRegistry>();
            registry.SetContents(new[]
            {
                new ElympicsPrefabRegistry.Entry("0a", _inResources, "Units/InResources"),
                new ElympicsPrefabRegistry.Entry("0b", _spawnable, string.Empty),
            }, new Hash128(1, 2, 3, 4), 1);
            _lookup = new PrefabRegistryLookup(registry);
        }

        [TearDown]
        public void TearDown()
        {
            Object.DestroyImmediate(_inResources);
            Object.DestroyImmediate(_spawnable);
            Object.DestroyImmediate(_unregistered);
        }

        [Test]
        public void PrefabsMapToTheirRegistryIndices()
        {
            Assert.That(_lookup.GetId(_inResources), Is.EqualTo(0));
            Assert.That(_lookup.GetId(_spawnable), Is.EqualTo(1));
            Assert.That(_lookup.GetPrefab(1), Is.SameAs(_spawnable));
        }

        [Test]
        public void ResourcesPathsMapToTheirRegistryIndices() => Assert.That(_lookup.GetId("Units/InResources"), Is.EqualTo(0));

        [Test]
        public void ResourcesPathsIgnoreCaseLikeResourcesLoad() => Assert.That(_lookup.GetId("units/inresources"), Is.EqualTo(0));

        [Test]
        public void UnregisteredPrefabThrowsWithAFix()
        {
            var exception = Assert.Throws<ElympicsException>(() => _lookup.GetId(_unregistered));

            StringAssert.Contains("Unregistered", exception.Message);
            StringAssert.Contains("Fix: enable Spawnable", exception.Message);
        }

        [Test]
        public void UnknownResourcesPathThrows() => _ = Assert.Throws<ElympicsException>(() => _lookup.GetId("Units/Missing"));

        [TestCase(-1)]
        [TestCase(2)]
        public void UnknownPrefabIdThrowsWithAFix(int prefabId)
        {
            var exception = Assert.Throws<ElympicsException>(() => _lookup.GetPrefab(prefabId));

            StringAssert.Contains("prefab registries differ", exception.Message);
            StringAssert.Contains(PrefabRegistryLookup.RebuildFix, exception.Message);
        }
    }
}
