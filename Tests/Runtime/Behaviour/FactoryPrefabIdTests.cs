using System.Collections.Generic;
using System.Linq;
using MessagePack;
using NUnit.Framework;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Elympics.Tests
{
    [TestFixture]
    [Category("Core")]
    public class FactoryPrefabIdTests
    {
        private readonly List<GameObject> _createdObjects = new();
        private PrefabRegistryLookup _lookup;

        [SetUp]
        public void SetUp()
        {
            ElympicsBehavioursManager.IndicesPerPlayer = NetworkIdConstants.CalculateIndicesPerPlayer(
                NetworkIdConstants.TotalSceneObjectsReserved, 2, ElympicsPlayer.SpawnableSpecialPlayerIndices.Length);
            var registry = ScriptableObject.CreateInstance<ElympicsPrefabRegistry>();
            registry.SetContents(new[]
            {
                new ElympicsPrefabRegistry.Entry("0a", CreatePrefab("Single", 1)),
                new ElympicsPrefabRegistry.Entry("0b", CreatePrefab("Double", 2)),
            }, new Hash128(1, 2, 3, 4), 1);
            _lookup = new PrefabRegistryLookup(registry);
        }

        [TearDown]
        public void TearDown()
        {
            foreach (var createdObject in _createdObjects)
                if (createdObject != null)
                    Object.DestroyImmediate(createdObject);
            _createdObjects.Clear();
            ElympicsBehavioursManager.ResetStatics();
        }

        [Test]
        public void ClientRecreatesTheServerSpawnFromItsPrefabId()
        {
            var server = CreateFactoryPart();
            var client = CreateFactoryPart();
            var spawned = server.CreateInstance(_lookup.GetId(_createdObjects[1]), null);

            var state = MessagePackSerializer.Deserialize<FactoryPartState>(MessagePackSerializer.Serialize(server.GetState()));
            client.ApplyState(state);

            var instance = state.DynamicInstancesState.Instances.Values.Single();
            Assert.That(instance.PrefabId, Is.EqualTo(ElympicsPrefabRegistry.ComputeId("0b")));
            var recreated = _createdObjects.Last();
            Assert.That(recreated, Is.Not.SameAs(spawned));
            Assert.That(recreated.name, Does.StartWith("Double"));
            Assert.That(recreated.GetComponentsInChildren<ElympicsBehaviour>(true).Select(behaviour => behaviour.NetworkId),
                Is.EqualTo(spawned.GetComponentsInChildren<ElympicsBehaviour>(true).Select(behaviour => behaviour.NetworkId)));
        }

        [Test]
        public void UnknownPrefabIdInTheStateThrows()
        {
            var server = CreateFactoryPart();
            _ = server.CreateInstance(_lookup.GetId(_createdObjects[1]), null);
            var client = CreateFactoryPart(CreateLookup(new ElympicsPrefabRegistry.Entry("0a", _createdObjects[0])));

            var exception = Assert.Throws<ElympicsException>(() => client.ApplyState(server.GetState()));

            StringAssert.Contains("unknown prefab ID", exception.Message);
        }

        [Test]
        public void RetryingAFailedApplyDoesNotRecreateEarlierInstances()
        {
            var server = CreateFactoryPart();
            var serverInstance = server.CreateInstance(_lookup.GetId(_createdObjects[0]), null);
            _ = server.CreateInstance(_lookup.GetId(_createdObjects[1]), null);
            var client = CreateFactoryPart(CreateLookup(new ElympicsPrefabRegistry.Entry("0a", _createdObjects[0])));
            var objectCount = _createdObjects.Count;

            for (var attempt = 0; attempt < 2; attempt++)
            {
                var exception = Assert.Throws<ElympicsException>(() => client.ApplyState(server.GetState()));
                StringAssert.Contains("unknown prefab ID", exception.Message);
            }

            Assert.That(_createdObjects.Count, Is.EqualTo(objectCount + 1));
            var clientInstance = _createdObjects.Last();

            server.DestroyInstance(serverInstance);
            _ = Assert.Throws<ElympicsException>(() => client.ApplyState(server.GetState()));

            Assert.That(clientInstance == null, Is.True);
        }

        [Test]
        public void MismatchedBehaviourCountDestroysTheNewInstance()
        {
            var server = CreateFactoryPart();
            _ = server.CreateInstance(_lookup.GetId(_createdObjects[1]), null);
            var client = CreateFactoryPart(CreateLookup(new ElympicsPrefabRegistry.Entry("0b", _createdObjects[0])));

            _ = Assert.Throws<System.InvalidOperationException>(() => client.ApplyState(server.GetState()));

            Assert.That(_createdObjects.Last() == null, Is.True);
        }

        private static PrefabRegistryLookup CreateLookup(params ElympicsPrefabRegistry.Entry[] entries)
        {
            var registry = ScriptableObject.CreateInstance<ElympicsPrefabRegistry>();
            registry.SetContents(entries, default, 1);
            return new PrefabRegistryLookup(registry);
        }

        private ElympicsFactoryPart CreateFactoryPart(PrefabRegistryLookup lookup = null) =>
            new(ElympicsPlayer.World, lookup ?? _lookup, InstantiateAndTrack, (_, gameObject) => Object.DestroyImmediate(gameObject), null, null);

        private GameObject InstantiateAndTrack(ElympicsPlayer player, GameObject prefab, InstantiatedTransformConfig? transformConfig)
        {
            var instance = Object.Instantiate(prefab);
            _createdObjects.Add(instance);
            return instance;
        }

        private GameObject CreatePrefab(string name, int behaviourCount)
        {
            var root = new GameObject(name);
            _createdObjects.Add(root);
            _ = root.AddComponent<ElympicsBehaviour>();
            for (var i = 1; i < behaviourCount; i++)
            {
                var child = new GameObject($"Child{i}");
                child.transform.SetParent(root.transform);
                _ = child.AddComponent<ElympicsBehaviour>();
            }
            return root;
        }
    }
}
