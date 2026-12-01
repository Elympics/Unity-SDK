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
        private const string InResourcesGuid = "5b0c2a4e9f6d4c1e8a7b3d2f1e0c9b8a";
        private const int InResourcesId = 0x5b0c2a4e;
        private const string InstantiableGuid = "f2a1b3c4d5e6f708192a3b4c5d6e7f80";
        private const int InstantiableId = 0x72a1b3c4; // The top bit of the GUID's first 32 bits is dropped.

        private GameObject _inResources;
        private GameObject _instantiable;
        private GameObject _unregistered;
        private PrefabRegistryLookup _lookup;

        [SetUp]
        public void SetUp()
        {
            _inResources = new GameObject("InResources");
            _instantiable = new GameObject("Instantiable");
            _unregistered = new GameObject("Unregistered");
            var registry = ScriptableObject.CreateInstance<ElympicsPrefabRegistry>();
            registry.SetContents(new[]
            {
                new ElympicsPrefabRegistry.Entry(InResourcesGuid, _inResources),
                new ElympicsPrefabRegistry.Entry(InstantiableGuid, _instantiable),
            }, new Hash128(1, 2, 3, 4), 1);
            _lookup = new PrefabRegistryLookup(registry, LoadFromFakeResources);
        }

        [TearDown]
        public void TearDown()
        {
            Object.DestroyImmediate(_inResources);
            Object.DestroyImmediate(_instantiable);
            Object.DestroyImmediate(_unregistered);
        }

        private GameObject LoadFromFakeResources(string path) => path switch
        {
            InResourcesPath => _inResources,
            "Units/Unregistered" => _unregistered,
            _ => null,
        };

        [Test]
        public void PrefabsMapToIdsFromTheirGuids()
        {
            Assert.That(_lookup.GetId(_inResources), Is.EqualTo(InResourcesId));
            Assert.That(_lookup.GetId(_instantiable), Is.EqualTo(InstantiableId));
            Assert.That(_lookup.GetPrefab(InstantiableId), Is.SameAs(_instantiable));
        }

        [Test]
        public void ResourcesPathsMapToTheIdsOfTheirPrefabs()
        {
            Assert.That(_lookup.GetId(InResourcesPath), Is.EqualTo(InResourcesId));
        }

        [Test]
        public void IdsDontDependOnOtherRegisteredPrefabs()
        {
            var extra = new GameObject("Extra");
            try
            {
                var registry = ScriptableObject.CreateInstance<ElympicsPrefabRegistry>();
                registry.SetContents(new[]
                {
                    new ElympicsPrefabRegistry.Entry("00000000000000000000000000000001", extra),
                    new ElympicsPrefabRegistry.Entry(InstantiableGuid, _instantiable),
                }, default, 1);

                Assert.That(new PrefabRegistryLookup(registry).GetPrefab(InstantiableId), Is.SameAs(_instantiable));
            }
            finally
            {
                Object.DestroyImmediate(extra);
            }
        }

        [Test]
        public void PrefabsWithTheSameIdThrowWithAFix()
        {
            var registry = ScriptableObject.CreateInstance<ElympicsPrefabRegistry>();
            registry.SetContents(new[]
            {
                new ElympicsPrefabRegistry.Entry("72a1b3c4000000000000000000000000", _inResources),
                new ElympicsPrefabRegistry.Entry(InstantiableGuid, _instantiable),
            }, default, 1);

            var exception = Assert.Throws<ElympicsException>(() => _ = new PrefabRegistryLookup(registry));

            StringAssert.Contains($"same prefab ID {InstantiableId}", exception.Message);
            StringAssert.Contains("Fix: duplicate one of them", exception.Message);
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
        }

        [TestCase(-1)]
        [TestCase(1)]
        public void UnknownPrefabIdThrowsWithAFix(int prefabId)
        {
            var exception = Assert.Throws<ElympicsException>(() => _lookup.GetPrefab(prefabId));

            StringAssert.Contains($"unknown prefab ID {prefabId}", exception.Message);
            StringAssert.Contains(PrefabRegistryLookup.RebuildFix, exception.Message);
        }
    }
}
