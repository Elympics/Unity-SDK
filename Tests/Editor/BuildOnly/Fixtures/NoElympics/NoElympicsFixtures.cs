namespace Elympics.Tests.BuildOnlyFixtures.NoElympics
{
    public class DerivedServerOnlyBehaviour : ServerOnlyBehaviour
    {
        private void Start() => FixtureLog.Use("ELYMPICS_CANARY_SERVER:no-elympics-behaviour");
    }

    public class ServiceSubclassElsewhere : ServerOnlyService
    {
        public int GetExtra() => "ELYMPICS_CANARY_SERVER:no-elympics-subclass".Length;
    }

    public class VirtualOverrideElsewhere : VirtualBase<string>
    {
        public override string Compute() => "ELYMPICS_CANARY_SERVER:no-elympics-override";
    }

    public class ServerLogicElsewhere : IServerLogic
    {
        public void Run() => FixtureLog.Use("ELYMPICS_CANARY_SERVER:no-elympics-server-logic");
    }

    public class MethodMarkedLogicElsewhere : IMethodMarkedLogic
    {
        public void Run() => FixtureLog.Use("ELYMPICS_CANARY_SERVER:no-elympics-method-marked");
        public void Keep() => FixtureLog.Use("ELYMPICS_KEEP:no-elympics-method-marked");
    }

    /// <summary>A non-virtual base implementation in another assembly: a subclass implementing a marked interface gets a compiler forwarder.</summary>
    public class PlainBase
    {
        public void Run() => FixtureLog.Use("ELYMPICS_KEEP:plain-base");
    }
}
