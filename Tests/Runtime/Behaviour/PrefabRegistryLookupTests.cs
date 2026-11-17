using NUnit.Framework;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Elympics.Tests
{
    [TestFixture]
    [Category("Core")]
    public class PrefabRegistryLookupTests
    {
        private const string InResourcesPath = "Units/InResources";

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
                new ElympicsPrefabRegistry.Entry("0a", _inResources),
                new ElympicsPrefabRegistry.Entry("0b", _spawnable),
            }, new Hash128(1, 2, 3, 4), 1);
            _lookup = new PrefabRegistryLookup(registry, LoadFromFakeResources);
        }

        [TearDown]
        public void TearDown()
        {
            Object.DestroyImmediate(_inResources);
            Object.DestroyImmediate(_spawnable);
            Object.DestroyImmediate(_unregistered);
        }

        private GameObject LoadFromFakeResources(string path) => path switch
        {
            InResourcesPath => _inResources,
            "Units/Unregistered" => _unregistered,
            _ => null,
        };

        [Test]
        public void PrefabsMapToTheirRegistryIndices()
        {
            Assert.That(_lookup.GetId(_inResources), Is.EqualTo(0));
            Assert.That(_lookup.GetId(_spawnable), Is.EqualTo(1));
            Assert.That(_lookup.GetPrefab(1), Is.SameAs(_spawnable));
        }

        [Test]
        public void ResourcesPathsMapToTheIndicesOfTheirPrefabs()
        {
            Assert.That(_lookup.GetId(InResourcesPath), Is.EqualTo(0));
            Assert.That(_lookup.TryGetIdByResourcesPath(InResourcesPath, out var id), Is.True);
            Assert.That(id, Is.EqualTo(0));
        }

        // The test's stand-in prefabs live in a scene, so an unregistered one is reported as a scene object.
        [Test]
        public void UnregisteredSceneObjectThrowsWithAFix()
        {
            var exception = Assert.Throws<ElympicsException>(() => _lookup.GetId(_unregistered));

            StringAssert.Contains("Unregistered", exception.Message);
            StringAssert.Contains("Fix: pass the prefab asset", exception.Message);
        }

        [TestCase("Units/Missing")]
        [TestCase("")]
        public void MissingResourcesPathThrowsWithAFix(string path)
        {
            var exception = Assert.Throws<ElympicsException>(() => _lookup.GetId(path));

            StringAssert.Contains("There is no prefab at Resources path", exception.Message);
            Assert.That(_lookup.TryGetIdByResourcesPath(path, out _), Is.False);
        }

        [Test]
        public void UnregisteredPrefabAtAResourcesPathIsNotFound() =>
            Assert.That(_lookup.TryGetIdByResourcesPath("Units/Unregistered", out _), Is.False);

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
