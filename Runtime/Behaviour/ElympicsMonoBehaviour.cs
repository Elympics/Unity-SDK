using System;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using Elympics.Core.Logger;
using Elympics.Util;
using JetBrains.Annotations;
using UnityEngine;

namespace Elympics
{
    [RequireComponent(typeof(ElympicsBehaviour))]
    public class ElympicsMonoBehaviour : MonoBehaviour, IObservable
    {
        private ElympicsBehaviour _elympicsBehaviour;
        private ElympicsBase _elympics;
        private ElympicsFactory _factory;

        public ElympicsBehaviour ElympicsBehaviour
        {
            get
            {
                if (_elympicsBehaviour is not null)
                    return _elympicsBehaviour;

                if (TryGetComponent(out _elympicsBehaviour))
                    return _elympicsBehaviour;

                var missingComponentMessage = $"{GetType().Name} has no {nameof(ElympicsBehaviour)} component.";
                ElympicsLogger.WithUnityContext(this).LogError(missingComponentMessage);
                throw new MissingComponentException(missingComponentMessage);
            }
        }

        internal ElympicsBase ElympicsBase
        {
            get
            {
                if (_elympics is not null)
                    return _elympics;

                _elympics = ElympicsBehaviour.ElympicsBase;

                if (_elympics != null)
                    return _elympics;

                var elympicsBaseNullReferenceMessage = $"{nameof(ElympicsBehaviour)} in {gameObject.name} object "
                    + "has not been initialized yet. Check Script Execution Order!";
                ElympicsLogger.WithUnityContext(this).LogError(elympicsBaseNullReferenceMessage);
                throw new UnassignedReferenceException(elympicsBaseNullReferenceMessage);
            }
        }

        public bool IsPredictableForMe => ElympicsBehaviour.IsPredictableTo(Elympics.Player);
        public ElympicsPlayer PredictableFor => ElympicsBehaviour.PredictableFor;

        /// <summary>Checks if Behaviour is enabled and its Game Object is active in hierarchy.</summary>
        /// <remarks>
        /// Works before OnEnabled is called and should be used instead of <see cref="Behaviour.isActiveAndEnabled"/>
        /// for example in <see cref="IInitializable.Initialize"/>.
        /// </remarks>
        public bool IsEnabledAndActive => enabled && gameObject.activeInHierarchy;

        /// <summary>
        /// Provides Elympics-specific game instance data and methods.
        /// </summary>
        /// <exception cref="MissingComponentException">ElympicsBehaviour component is not attached to the object.</exception>
        public IElympics Elympics => ElympicsBase;

        /// <summary>
        /// Synchronize a prefab instantiation and process all of its ElympicsBehaviour components.
        /// </summary>
        /// <param name="prefab">
        /// The prefab to instantiate. It must have Instantiable enabled on its root <see cref="ElympicsBehaviour"/>,
        /// or reside in a Resources directory and contain an <see cref="ElympicsBehaviour"/>.
        /// </param>
        /// <param name="player">The player for whom the instantiated object will be predictable.</param>
        /// <returns>Created game object.</returns>
        /// <remarks>For object destruction see <see cref="ElympicsDestroy"/>.</remarks>
        public GameObject ElympicsInstantiate(GameObject prefab, ElympicsPlayer player)
        {
            ThrowIfCalledInWrongContextWithPlayer(player);
            return GetFactory().CreateInstance(prefab, player, null);
        }

        /// <param name="position">Position in the world space where the prefab will be instantiated.</param>
        /// <param name="rotation">Rotation applied to the instantiated prefab.</param>
        /// <inheritdoc cref="ElympicsInstantiate(GameObject,ElympicsPlayer)"/>
        public GameObject ElympicsInstantiate(GameObject prefab, ElympicsPlayer player, Vector3 position, Quaternion rotation)
        {
            ThrowIfCalledInWrongContextWithPlayer(player);
            return GetFactory().CreateInstance(prefab, player, new(position, rotation));
        }

        /// <summary>
        /// Synchronize a prefab instantiation and process all of its ElympicsBehaviour components.
        /// </summary>
        /// <param name="pathInResources">Path to the instantiated prefab, relative to a Resources directory. The prefab must contain an <see cref="ElympicsBehaviour"/>.</param>
        /// <param name="player">The player for whom the instantiated object will be predictable.</param>
        /// <returns>Created game object.</returns>
        /// <remarks>For object destruction see <see cref="ElympicsDestroy"/>.</remarks>
        [Obsolete("Pass the prefab instead of its path in Resources.")]
        public GameObject ElympicsInstantiate(string pathInResources, ElympicsPlayer player)
        {
            ThrowIfCalledInWrongContextWithPlayer(player);
            return GetFactory().CreateInstance(pathInResources, player, null);
        }

        /// <param name="position">Position in the world space where the prefab will be instantiated.</param>
        /// <param name="rotation">Rotation applied to the instantiated prefab.</param>
        /// <inheritdoc cref="ElympicsInstantiate(string,ElympicsPlayer)"/>
        [Obsolete("Pass the prefab instead of its path in Resources.")]
        public GameObject ElympicsInstantiate(string pathInResources, ElympicsPlayer player, Vector3 position, Quaternion rotation)
        {
            ThrowIfCalledInWrongContextWithPlayer(player);
            return GetFactory().CreateInstance(pathInResources, player, new(position, rotation));
        }


        [SuppressMessage("ReSharper", "ParameterOnlyUsedForPreconditionCheck.Local")]
        private void ThrowIfCalledInWrongContextWithPlayer(ElympicsPlayer player, [CallerMemberName] string caller = "")
        {
            if (player == ElympicsPlayer.World && !Elympics.IsServer)
                throw new ElympicsException($"You cannot use {caller} with {player} option as a client or bot");
            if (player != ElympicsPlayer.All && !Elympics.IsServer && Elympics.Player != player)
                throw new ElympicsException($"You cannot use {caller} with {player} option as a client {Elympics.Player}");
            ThrowIfCalledInWrongContext(caller);
        }

        /// <summary>
        /// Synchronize a game object destruction.
        /// </summary>
        /// <param name="createdGameObject">Destroyed game object.</param>
        /// <remarks>Only objects instantiated with <see cref="ElympicsInstantiate"/> may be destroyed with this method.</remarks>
        public void ElympicsDestroy(GameObject createdGameObject)
        {
            ThrowIfCalledInWrongContext();
            GetFactory().DestroyInstance(createdGameObject);
        }

        private void ThrowIfCalledInWrongContext([CallerMemberName] string caller = "")
        {
            if (ElympicsBase.CurrentCallContext is not ElympicsBase.CallContext.ElympicsUpdate
                and not ElympicsBase.CallContext.Initialize)
                throw new ElympicsException($"You cannot use {caller} outside of {nameof(IUpdatable.ElympicsUpdate)} "
                    + $"or {nameof(IInitializable.Initialize)}");
        }

        private ElympicsFactory GetFactory() => _factory ??= FindAnyObjectByType<ElympicsFactory>();

        /// Retrieves data of this object's method of the given name.
        /// <param name="typeName">The full name of the declaring type of the method.</param>
        /// <param name="methodName">The method name.</param>
        /// <remarks>Called from IL code injected by Elympics Weaver into RPC methods.</remarks>
        [UsedImplicitly(ImplicitUseKindFlags.Access)]
        protected internal MethodInfo GetMethodInfo(string typeName, string methodName) =>
            GetType()
                .GetBaseTypes()
                .First(t => t.FullName == typeName)
                .GetMethod(methodName, RpcMethodsContainer.MethodFlags);

        /// Retrieves RPC configuration for the given method.
        /// <param name="methodInfo">The RPC method.</param>
        /// <remarks>Called from IL code injected by Elympics Weaver into RPC methods.</remarks>
        [UsedImplicitly(ImplicitUseKindFlags.Access)]
        protected internal ElympicsRpcProperties GetRpcProperties(MethodInfo methodInfo) =>
            methodInfo!.GetCustomAttributes<ElympicsRpcAttribute>().First().Properties;
    }
}
