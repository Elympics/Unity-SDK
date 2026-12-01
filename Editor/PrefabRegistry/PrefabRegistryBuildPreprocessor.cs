using UnityEditor.Build;
using UnityEditor.Build.Reporting;

namespace Elympics
{
    /// <summary>Server and client builds must contain the same registry, so this runs for every build target.</summary>
    internal sealed class PrefabRegistryBuildPreprocessor : IPreprocessBuildWithReport
    {
        public int callbackOrder => -100;

        public void OnPreprocessBuild(BuildReport report)
        {
            _ = PrefabRegistryCollector.RescanAll(out var registry);
            if (registry != null && PrefabRegistryCollector.FindIdCollision(registry.Entries) is { } collision)
                throw new BuildFailedException(collision);
        }
    }
}
