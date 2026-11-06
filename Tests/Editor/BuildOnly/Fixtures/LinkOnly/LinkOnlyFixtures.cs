namespace Elympics.Tests.BuildOnlyFixtures.LinkOnly
{
    // Nothing here is marked: the only link to stripping is a marked interface method that SpawnerBase implements for Spawner.
    public class SpawnerBase
    {
        public void Run() => FixtureLog.Use("ELYMPICS_KEEP:spawner-base");
    }

    public class Spawner : SpawnerBase, IMethodMarkedLogic
    {
        public void Keep() => FixtureLog.Use("ELYMPICS_KEEP:spawner");
    }
}
