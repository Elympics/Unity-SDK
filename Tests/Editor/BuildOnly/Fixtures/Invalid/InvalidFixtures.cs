using Elympics.Tests.BuildOnlyFixtures.NoElympics;
using UnityEngine;

namespace Elympics.Tests.BuildOnlyFixtures.Invalid
{
    public class RpcAndMark : ElympicsMonoBehaviour
    {
        [ElympicsRpc(ElympicsRpcDirection.PlayerToServer)]
        [ElympicsServerBuildOnly]
        public void Fire() { }
    }

    public class BothMarks
    {
        [ElympicsServerBuildOnly]
        [ElympicsClientBuildOnly]
        public void RunBoth() { }
    }

    [ElympicsClientBuildOnly]
    public class ClientImplementationOfServerInterface : IServerLogic
    {
        public void Run() { }
    }

    [ElympicsClientBuildOnly]
    public class ClientSubclassOfServerType : ServerOnlyService
    {
    }

    public class RefReturn
    {
        private int _value;

        [ElympicsServerBuildOnly]
        public ref int Get() => ref _value;
    }

    [ElympicsServerBuildOnly]
    public class ServerOnlyWithVar
    {
        public ElympicsInt Value = new();
    }

    public class VarHolderBase
    {
        public ElympicsInt Inherited = new();
    }

    [ElympicsServerBuildOnly]
    public class ServerOnlyWithInheritedVar : VarHolderBase
    {
    }

    [ElympicsServerBuildOnly]
    public class ServerOnlyWithSerializedVar
    {
        [SerializeField] private ElympicsInt serialized = new();

        public int Read() => serialized.Value;
    }

    public class ForwardedBaseImplementation : PlainBase, IMethodMarkedLogic
    {
        public void Keep() { }
    }

    public class SameAssemblyBase
    {
        public void Run() { }
    }

    public class SameAssemblyBaseImplementation : SameAssemblyBase, IMethodMarkedLogic
    {
        public void Keep() { }
    }
}
