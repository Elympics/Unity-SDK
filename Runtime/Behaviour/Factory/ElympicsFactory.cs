using System;
using System.Collections.Generic;
using System.Linq;
using Elympics.Core.Logger;
using UnityEngine;

namespace Elympics
{
    public class ElympicsFactory : MonoBehaviour
    {
        private Action<ElympicsBehaviour> AddBehaviour;
        private Action<int> RemoveBehaviour;

        private ElympicsPlayer _player;
        private PrefabRegistryLookup _prefabLookup;
        private SortedDictionary<ElympicsPlayer, ElympicsFactoryPart> _elympicsFactoryParts;

        private FactoryNetworkIdEnumerator _checkEqualsEnumerator;
        private DynamicElympicsBehaviourInstancesData _checkEqualsData;

        private Dictionary<GameObject, ElympicsPlayer> _playersObjects;

        // Cache
        private HashSet<int> _predictablePlayers;
        private HashSet<int> _collectedPlayerIndexes;
        private List<ElympicsPlayer> _elympicsFactoryPartsToRemove;

        internal void Initialize(IElympics elympics, ElympicsPrefabRegistry prefabRegistry, Action<ElympicsBehaviour> addBehaviour, Action<int> removeBehaviour)
        {
            _player = elympics.Player;
            _prefabLookup = new PrefabRegistryLookup(prefabRegistry);

            AddBehaviour = addBehaviour;
            RemoveBehaviour = removeBehaviour;

            _elympicsFactoryParts = new SortedDictionary<ElympicsPlayer, ElympicsFactoryPart>();

            _checkEqualsEnumerator = new FactoryNetworkIdEnumerator((int)_player);
            _checkEqualsData = new DynamicElympicsBehaviourInstancesData(_checkEqualsEnumerator.GetCurrent());

            _playersObjects = new Dictionary<GameObject, ElympicsPlayer>();

            _predictablePlayers = new HashSet<int>
            {
                (int)_player,
                (int)ElympicsPlayer.All
            };
            _collectedPlayerIndexes = new HashSet<int>();
            _elympicsFactoryPartsToRemove = new List<ElympicsPlayer>();
        }

        internal GameObject CreateInstance(GameObject prefab, ElympicsPlayer player, InstantiatedTransformConfig? transformConfig) =>
            CreateInstance(_prefabLookup.GetId(prefab), player, transformConfig);

        internal GameObject CreateInstance(string pathInResources, ElympicsPlayer player, InstantiatedTransformConfig? transformConfig) =>
            CreateInstance(_prefabLookup.GetId(pathInResources), player, transformConfig);

        private GameObject CreateInstance(int prefabId, ElympicsPlayer player, InstantiatedTransformConfig? transformConfig)
        {
            var elympicsFactoryPart = GetOrCreateFactoryPart(player);
            return elympicsFactoryPart.CreateInstance(prefabId, transformConfig);
        }

        internal void DestroyInstance(GameObject go)
        {
            if (!_playersObjects.TryGetValue(go, out var player))
            {
                const string message = "Trying to destroy an object not instantiated by Elympics. "
                    + "This may also be a result of using an incorrectly cached reference after reconciliation or trying to destroy the same object more than once.";
                ElympicsLogger.WithUnityContext(go).LogError(message);
                throw new ArgumentException(message, nameof(go));
            }

            var elympicsFactoryPart = GetOrCreateFactoryPart(player);
            elympicsFactoryPart.DestroyInstance(go);

            if (elympicsFactoryPart.IsEmpty)
                RemoveFactoryPart(player);
        }

        internal FactoryState GetState() => new(_elympicsFactoryParts.ToDictionary(x => (int)x.Key, x => x.Value.GetState()));

        internal void ApplyState(FactoryState state, HashSet<int> playerIndexesIncludeOnly = null, HashSet<int> playerIndexesToExclude = null)
        {
            var onlyInclude = playerIndexesIncludeOnly != null;
            var exclude = playerIndexesToExclude != null;
            if (onlyInclude && exclude)
                throw new ArgumentException("Cannot include and exclude at the same time");

            _collectedPlayerIndexes.Clear();
            foreach (var (playerIndex, data) in state.Parts)
            {
                if (onlyInclude)
                {
                    if (!playerIndexesIncludeOnly.Contains(playerIndex))
                        continue;
                }
                else if (exclude)
                {
                    if (playerIndexesToExclude.Contains(playerIndex))
                        continue;
                }

                var player = ElympicsPlayer.FromIndexExtended(playerIndex);
                _ = _collectedPlayerIndexes.Add(playerIndex);

                var elympicsFactoryPart = GetOrCreateFactoryPart(player);
                elympicsFactoryPart.ApplyState(data);
            }

            if (onlyInclude)
            {
                _collectedPlayerIndexes.SymmetricExceptWith(playerIndexesIncludeOnly);
                foreach (var playerIndexToRemove in _collectedPlayerIndexes)
                    RemoveFactoryPart(ElympicsPlayer.FromIndexExtended(playerIndexToRemove));

                return;
            }

            if (exclude)
                _collectedPlayerIndexes.UnionWith(playerIndexesToExclude);

            RemoveIfNotInState(_collectedPlayerIndexes);
        }

        internal void ApplyPredictableState(FactoryState state) => ApplyState(state, _predictablePlayers, null);
        internal void ApplyUnpredictableState(FactoryState state) => ApplyState(state, null, _predictablePlayers);

        /// <summary>
        /// Destroys all dynamic instances across all player factory parts and clears the factory state.
        /// Called during reconnect reset to clean up all runtime-spawned objects.
        /// </summary>
        internal void DestroyAllDynamicInstances()
        {
            // Use existing cached list to avoid allocation.
            _elympicsFactoryPartsToRemove.Clear();
            _elympicsFactoryPartsToRemove.AddRange(_elympicsFactoryParts.Keys);
            foreach (var player in _elympicsFactoryPartsToRemove)
                RemoveFactoryPart(player);

            // Defensive: individual DestroyInstanceInternal calls already remove entries,
            // but Clear ensures consistency if any destruction fails or throws.
            _playersObjects.Clear();
        }

        private void RemoveIfNotInState(HashSet<int> playerIndexes)
        {
            _elympicsFactoryPartsToRemove.Clear();
            foreach (var player in _elympicsFactoryParts.Keys)
            {
                if (!playerIndexes.Contains((int)player))
                    _elympicsFactoryPartsToRemove.Add(player);
            }

            foreach (var playerIndex in _elympicsFactoryPartsToRemove)
                RemoveFactoryPart(playerIndex);
        }

        private ElympicsFactoryPart GetOrCreateFactoryPart(ElympicsPlayer player)
        {
            if (_elympicsFactoryParts.TryGetValue(player, out var elympicsFactoryPart))
                return elympicsFactoryPart;

            elympicsFactoryPart = new ElympicsFactoryPart(player, _prefabLookup, Instantiate, Destroy, AddBehaviour, RemoveBehaviour);
            _elympicsFactoryParts.Add(player, elympicsFactoryPart);

            return elympicsFactoryPart;
        }

        private void RemoveFactoryPart(ElympicsPlayer player)
        {
            if (_elympicsFactoryParts.TryGetValue(player, out var elympicsFactoryPart))
                elympicsFactoryPart.DestroyAllInstances();

            _ = _elympicsFactoryParts.Remove(player);
        }

        private GameObject Instantiate(ElympicsPlayer player, GameObject prefabGameObject, InstantiatedTransformConfig? transformConfig)
        {
            var instantiatedGameObject = transformConfig.HasValue ? Instantiate(prefabGameObject, transformConfig.Value.Position, transformConfig.Value.Rotation) : Instantiate(prefabGameObject);
            _playersObjects.Add(instantiatedGameObject, player);
            return instantiatedGameObject;
        }

        private void Destroy(ElympicsPlayer player, GameObject go)
        {
            _ = _playersObjects.Remove(go);
            Destroy(go);
        }

        /// <param name="mismatchDetail">What differs, or null if the states are equal (or, in ELYMPICS_PRODUCTION builds, differ only in content).</param>
        internal bool ArePredictableStatesEqual(FactoryState historyState, FactoryState receivedState, long historyTick, long lastSimulatedTick, out string mismatchDetail)
        {
            return ArePredictableStatesEqualForPlayer(historyState, receivedState, _player, historyTick, lastSimulatedTick, out mismatchDetail) && ArePredictableStatesEqualForPlayer(historyState, receivedState, ElympicsPlayer.All, historyTick, lastSimulatedTick, out mismatchDetail);
        }

        private bool ArePredictableStatesEqualForPlayer(FactoryState historyState, FactoryState receivedState, ElympicsPlayer player, long historyTick, long lastSimulatedTick, out string mismatchDetail)
        {
            mismatchDetail = null;
            var playerIndex = (int)player;
            var historyStateDataExists = historyState.Parts.TryGetValue(playerIndex, out var historyPartState);
            var receivedStateDataExists = receivedState.Parts.TryGetValue(playerIndex, out var receivedPartState);

            if (receivedStateDataExists && !historyStateDataExists)
            {
                mismatchDetail = $"Predictable factory state for player {player} in tick {historyTick} exists on server, but not on client. Last simulated tick: {lastSimulatedTick}. This means that client failed to predict that objects were spawned.";
                ElympicsLogger.LogWarning(mismatchDetail);
                return false;
            }
            if (!receivedStateDataExists && historyStateDataExists)
            {
                mismatchDetail = $"Predictable factory state for player {player} in tick {historyTick} exists on client, but not on server. Last simulated tick: {lastSimulatedTick}. This means that client incorrectly predicted that objects were spawned (they were not spawned on the server).";
                ElympicsLogger.LogWarning(mismatchDetail);
                return false;
            }
            if (!receivedStateDataExists && !historyStateDataExists)
                return true;

            if (_checkEqualsEnumerator.Equals(historyPartState, receivedPartState, player, historyTick, lastSimulatedTick) && _checkEqualsData.Equals(historyPartState, receivedPartState, player, historyTick, lastSimulatedTick))
                return true;
#if !ELYMPICS_PRODUCTION
            mismatchDetail = $"Predictable factory state for player {player} in tick {historyTick} differs between client and server. Last simulated tick: {lastSimulatedTick}. See the Console for which objects differ.";
#endif
            return false;
        }
    }
}
