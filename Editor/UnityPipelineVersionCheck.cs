#if ELYMPICS_UNITY_PIPELINE_INSTALLED && !ELYMPICS_UNITY_PIPELINE
using Elympics.Core.Logger;
using UnityEditor;

namespace Elympics
{
    /// <summary>Warns when com.unity.pipeline is installed but too old for the assembly with the Elympics CLI commands, which then doesn't compile.</summary>
    internal static class UnityPipelineVersionCheck
    {
        private const string LoggedKey = "Elympics.UnityPipelineVersionCheck.Logged";

        [InitializeOnLoadMethod]
        private static void WarnAboutOldPipeline()
        {
            if (SessionState.GetBool(LoggedKey, false))
                return;
            SessionState.SetBool(LoggedKey, true);
            ElympicsLogger.LogWarning("com.unity.pipeline is installed in a version below 1.0.0, so the Unity CLI lists none of the Elympics and PlayPad commands "
                + "(elympics_*, playpad_*). Fix: update com.unity.pipeline to 1.0.0 or newer in Packages/manifest.json.");
        }
    }
}
#endif
