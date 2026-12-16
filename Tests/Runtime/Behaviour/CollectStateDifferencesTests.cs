using System.Collections.Generic;
using Elympics.Replication;
using NUnit.Framework;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Elympics.Tests
{
    [TestFixture]
    [Category("Core")]
    public class CollectStateDifferencesTests
    {
        private const int MaxPlayers = 2;

        private ElympicsGameConfig _config;
        private GameObject _behaviourObject;
        private GameObject _host;

        [SetUp]
        public void SetUp()
        {
            _config = ScriptableObject.CreateInstance<ElympicsGameConfig>();
            _config.maxPlayers = MaxPlayers;
            ElympicsWorld.Current = new ElympicsWorld(MaxPlayers);
        }

        [TearDown]
        public void TearDown()
        {
            Object.DestroyImmediate(_host);
            Object.DestroyImmediate(_behaviourObject);
            Object.DestroyImmediate(_config);
            ElympicsBehavioursManager.ResetStatics();
            ElympicsWorld.Current = null;
        }

        [Test]
        public void ADifferenceInAListEndsTheCollectionOfTheBehaviour()
        {
            var component = CreateComponent<ListThenInt>(out var behaviour);
            _ = component.List.Add();
            component.List[0].Value = 7;
            component.Value.Value = 1;
            var state1 = behaviour.GetState();
            component.List[0].Value = 8;
            component.List.Add().Value = 9;
            component.Value.Value = 2;
            var state2 = behaviour.GetState();
            var differences = new List<StateDifference>();

            var areEqual = behaviour.CollectStateDifferences(state1, state2, differences);

            Assert.That(areEqual, Is.False);
            Assert.That(differences, Has.Count.EqualTo(1));
            Assert.That(differences[0].Field, Is.EqualTo(nameof(ListThenInt.List)));
        }

        [Test]
        public void EveryDifferingScalarFieldIsCollected()
        {
            var component = CreateComponent<IntThenFloat>(out var behaviour);
            component.Count.Value = 1;
            component.Speed.Value = 1f;
            var state1 = behaviour.GetState();
            component.Count.Value = 2;
            component.Speed.Value = 2f;
            var state2 = behaviour.GetState();
            var differences = new List<StateDifference>();

            _ = behaviour.CollectStateDifferences(state1, state2, differences);

            Assert.That(differences.ConvertAll(x => x.Field), Is.EqualTo(new[] { nameof(IntThenFloat.Count), nameof(IntThenFloat.Speed) }));
        }

        [Test]
        public void TwoComponentsWithTheSameFieldNameAreToldApartByTheirIndex()
        {
            var first = CreateComponent<IntThenFloat>(out var behaviour, x => _ = x.AddComponent<OtherIntThenFloat>());
            var second = _behaviourObject.GetComponent<OtherIntThenFloat>();
            var state1 = behaviour.GetState();
            first.Count.Value = 1;
            second.Count.Value = 1;
            var state2 = behaviour.GetState();
            var differences = new List<StateDifference>();

            _ = behaviour.CollectStateDifferences(state1, state2, differences);

            var counts = differences.FindAll(x => x.Field == nameof(IntThenFloat.Count));
            Assert.That(counts, Has.Count.EqualTo(2));
            Assert.That(counts[0].ComponentIndex, Is.Not.EqualTo(counts[1].ComponentIndex));
            Assert.That(counts[0].Component, Is.Not.EqualTo(counts[1].Component));
        }

        [Test]
        public void IdenticalStatesCollectNothing()
        {
            var component = CreateComponent<IntThenFloat>(out var behaviour);
            component.Count.Value = 3;
            var state = behaviour.GetState();
            var differences = new List<StateDifference>();

            var areEqual = behaviour.CollectStateDifferences(state, (byte[])state.Clone(), differences);

            Assert.That(areEqual, Is.True);
            Assert.That(differences, Is.Empty);
        }

        [Test]
        public void TheReconcileComparatorNamesOnlyTheFirstDifferingField()
        {
            var component = CreateComponent<IntThenFloat>(out var behaviour);
            component.Count.Value = 1;
            component.Speed.Value = 1f;
            var state1 = behaviour.GetState();
            component.Count.Value = 2;
            component.Speed.Value = 2f;
            var state2 = behaviour.GetState();

            var areEqual = behaviour.AreStatesEqual(state1, state2, out var componentName, out var fieldName, out var value1, out var value2);

            Assert.That(areEqual, Is.False);
            Assert.That(componentName, Is.EqualTo(nameof(IntThenFloat)));
            Assert.That(fieldName, Is.EqualTo(nameof(IntThenFloat.Count)));
            Assert.That(value1, Is.EqualTo("1"));
            Assert.That(value2, Is.EqualTo("2"));
        }

        private T CreateComponent<T>(out ElympicsBehaviour behaviour, System.Action<GameObject> addMore = null) where T : ElympicsMonoBehaviour
        {
            _behaviourObject = new GameObject("Behaviour", typeof(ElympicsBehaviour));
            behaviour = _behaviourObject.GetComponent<ElympicsBehaviour>();
            behaviour.NetworkId = 1;
            behaviour.predictableFor = ElympicsPlayer.All;
            var component = _behaviourObject.AddComponent<T>();
            addMore?.Invoke(_behaviourObject);
            _host = new GameObject("Host", typeof(ElympicsClient), typeof(ElympicsBehavioursManager), typeof(ElympicsFactory));
            var manager = _host.GetComponent<ElympicsBehavioursManager>();
            manager.factory = _host.GetComponent<ElympicsFactory>();
            _host.GetComponent<ElympicsClient>().InitializeInternal(_config, new PendingMatchConnectClient(), new FakeMatchClient(),
                new InitialMatchPlayerDataGuid { Player = ElympicsPlayer.FromIndex(0) }, manager, MaxPlayers);
            return component;
        }

        private sealed class ListThenInt : ElympicsMonoBehaviour
        {
            public ElympicsList<ElympicsInt> List = new();
            public ElympicsInt Value = new();
        }

        private sealed class OtherIntThenFloat : ElympicsMonoBehaviour
        {
            public ElympicsInt Count = new();
            public ElympicsFloat Speed = new();
        }

        private sealed class IntThenFloat : ElympicsMonoBehaviour
        {
            public ElympicsInt Count = new();
            public ElympicsFloat Speed = new();
        }
    }
}
