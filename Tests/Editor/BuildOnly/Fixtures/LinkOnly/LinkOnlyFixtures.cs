namespace Elympics.Tests.BuildOnlyFixtures.LinkOnly
{
    // Nothing here is marked: the links to stripping are marked methods of the main fixture assembly.
    public class SpawnerBase
    {
        public void Run() => FixtureLog.Use("ELYMPICS_KEEP:spawner-base");
    }

    public class Spawner : SpawnerBase, IMethodMarkedLogic
    {
        public void Keep() => FixtureLog.Use("ELYMPICS_KEEP:spawner");
    }

    // Valid: the inherited MarkedRunBase.Run is marked too. Checking that adds link problems of the main fixture assembly mid-iteration.
    public class MarkedBaseSpawner : MarkedRunBase, IMethodMarkedLogic
    {
        public void Keep() => FixtureLog.Use("ELYMPICS_KEEP:marked-base-spawner");
    }
}
