#nullable enable

using System;
using UnityEngine;

namespace Elympics.SnapshotAnalysis
{
    /// <summary>
    /// True from the start of a client-role replay until the launcher tears it down.
    /// A replay started from the launch mode parameter keeps it until the process quits, so a game that leaves the gameplay scene first still sees it.
    /// </summary>
    internal static class ReplayPlayback
    {
        private const float MaxTimeScale = 100;
        private static float? timeScaleBeforeReplay;

        internal static bool IsActive { get; set; }

        internal static bool? ScaleUnityTimeOverride { get; set; }

        internal static bool ScaleUnityTime => ScaleUnityTimeOverride ?? !ScriptingSymbols.ReplayTimeScaleDisabled;

        internal static void ApplyTimeScale(double speed)
        {
            timeScaleBeforeReplay ??= Time.timeScale;
            Time.timeScale = (float)Math.Min(speed, MaxTimeScale);
        }

        internal static void RestoreTimeScale()
        {
            if (timeScaleBeforeReplay is not { } previous)
                return;
            timeScaleBeforeReplay = null;
            Time.timeScale = previous;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            IsActive = false;
            ScaleUnityTimeOverride = null;
            timeScaleBeforeReplay = null;
        }
    }
}
