using System.Runtime.InteropServices;
using UnityEngine;

namespace Elympics.Tests.BuildOnlyFixtures
{
    [ElympicsServerBuildOnly]
    public class ServerOnlyService
    {
        public static readonly byte[] StaticBlob = { 69, 76, 89, 77, 80, 73, 67, 83, 95, 66, 76, 79, 66, 95, 83, 49 };
        public static readonly string StaticText = "ELYMPICS_CANARY_SERVER:static-initializer";
        public readonly byte[] InstanceBlob = { 69, 76, 89, 77, 80, 73, 67, 83, 95, 66, 76, 79, 66, 95, 83, 50 };
        public readonly string InstanceText = "ELYMPICS_CANARY_SERVER:instance-initializer";

        public ServerOnlyService() => FixtureLog.Use("ELYMPICS_CANARY_SERVER:constructor");

        public delegate void Callback(int value);

        public int Compute()
        {
            FixtureLog.Use("ELYMPICS_CANARY_SERVER:service");
            return 42;
        }

        [DllImport("elympics_fixture_native")]
        private static extern int GetNativeResult();
    }

    [ElympicsServerBuildOnly]
    public class ServerOnlyPlain
    {
        public static int ComputeStatic() => "ELYMPICS_CANARY_SERVER:plain".Length;
    }

    public class ServerOnlyServiceSubclass : ServerOnlyService
    {
        public int GetExtra() => "ELYMPICS_CANARY_SERVER:subclass".Length;
    }

    [ElympicsServerBuildOnly]
    public class ExplicitlyMarkedSubclass : ServerOnlyService
    {
    }

    [ElympicsServerBuildOnly]
    public class ServerOnlyBehaviour : MonoBehaviour
    {
        private void Update() => FixtureLog.Use("ELYMPICS_CANARY_SERVER:behaviour");
    }

    [ElympicsServerBuildOnly]
    public abstract class ServerOnlyAbstract
    {
        public abstract int Compute();

        public int GetDoubled() => Compute() * 2;
    }

    public class ServerOnlyConcrete : ServerOnlyAbstract
    {
        public override int Compute() => "ELYMPICS_CANARY_SERVER:concrete".Length;
    }

    public class GenericHolder<T>
    {
        [ElympicsServerBuildOnly]
        public T Get(T value)
        {
            FixtureLog.Use("ELYMPICS_CANARY_SERVER:generic-holder");
            return value;
        }
    }

    public class GenericBase<T>
    {
        public virtual T Get() => default;
    }

    [ElympicsServerBuildOnly]
    public class MarkedGeneric<T> : GenericBase<T>
    {
        public override T Get()
        {
            FixtureLog.Use("ELYMPICS_CANARY_SERVER:marked-generic");
            return default;
        }
    }

    public class VirtualBase<T>
    {
        [ElympicsServerBuildOnly]
        public virtual T Compute()
        {
            FixtureLog.Use("ELYMPICS_CANARY_SERVER:virtual-base");
            return default;
        }
    }

    public class VirtualDerived : VirtualBase<int>
    {
        public override int Compute() => "ELYMPICS_CANARY_SERVER:virtual-derived".Length;

        public int Keep() => "ELYMPICS_KEEP:virtual-derived".Length;
    }

    public abstract class AbstractMarkedMethod
    {
        [ElympicsServerBuildOnly]
        public abstract int Compute();
    }

    public class AbstractMarkedMethodOverride : AbstractMarkedMethod
    {
        public override int Compute() => "ELYMPICS_CANARY_SERVER:abstract-override".Length;
    }

    public class InParameterBase
    {
        [ElympicsServerBuildOnly]
        public virtual int Read(in ShapeStruct shape) => shape.Number + "ELYMPICS_CANARY_SERVER:in-base".Length;
    }

    public class InParameterDerived : InParameterBase
    {
        public override int Read(in ShapeStruct shape) => "ELYMPICS_CANARY_SERVER:in-derived".Length;
    }

    [ElympicsServerBuildOnly]
    public interface IServerLogic
    {
        void Run();
    }

    public interface IServerLogicChild : IServerLogic
    {
    }

    public class ServerLogic : IServerLogic
    {
        public void Run() => FixtureLog.Use("ELYMPICS_CANARY_SERVER:server-logic");
    }

    public class ServerLogicThroughChild : IServerLogicChild
    {
        public void Run() => FixtureLog.Use("ELYMPICS_CANARY_SERVER:server-logic-child");
    }

    public class ServerLogicBase : IServerLogic
    {
        public virtual void Run() => FixtureLog.Use("ELYMPICS_CANARY_SERVER:server-logic-base");
    }

    public class ServerLogicThroughBase : ServerLogicBase
    {
        public override void Run() => FixtureLog.Use("ELYMPICS_CANARY_SERVER:server-logic-through-base");
    }

    [ElympicsServerBuildOnly]
    public interface IServerLogicWithDefault
    {
        int Compute() => "ELYMPICS_CANARY_SERVER:default-interface-method".Length;
    }

    public class UsesDefault : IServerLogicWithDefault
    {
    }

    public interface IMethodMarkedLogic
    {
        [ElympicsServerBuildOnly]
        void Run();

        void Keep();
    }

    public class MethodMarkedLogic : IMethodMarkedLogic
    {
        public void Run() => FixtureLog.Use("ELYMPICS_CANARY_SERVER:method-marked");
        public void Keep() => FixtureLog.Use("ELYMPICS_KEEP:method-marked");
    }

    public interface IUnmarkedLogic
    {
        void RunOther();
    }

    public class UnmarkedLogicBase : IUnmarkedLogic
    {
        public void RunOther() => FixtureLog.Use("ELYMPICS_KEEP:unmarked-logic-base");
    }

    /// <summary>Re-implements <see cref="IUnmarkedLogic"/> through its base class, so its interface map records a base-class implementation.</summary>
    public class MarkedRunBase : UnmarkedLogicBase, IUnmarkedLogic
    {
        [ElympicsServerBuildOnly]
        public virtual void Run() => FixtureLog.Use("ELYMPICS_CANARY_SERVER:marked-run-base");
    }

    public class ExplicitMethodMarkedLogic : IMethodMarkedLogic
    {
        void IMethodMarkedLogic.Run() => FixtureLog.Use("ELYMPICS_CANARY_SERVER:explicit");
        public void Keep() => FixtureLog.Use("ELYMPICS_KEEP:explicit");
    }

    public interface IGenericMarked<T>
    {
        [ElympicsServerBuildOnly]
        T Produce(T value);
    }

    public class GenericMarkedImplementation : IGenericMarked<int>
    {
        public int Produce(int value) => value + "ELYMPICS_CANARY_SERVER:generic-interface".Length;
    }

    public interface IGenericMethodMarked
    {
        [ElympicsServerBuildOnly]
        T Do<T>(T value);
    }

    public class GenericMethodImplementation : IGenericMethodMarked
    {
        public U Do<U>(U value)
        {
            FixtureLog.Use("ELYMPICS_CANARY_SERVER:generic-method");
            return value;
        }
    }
}
