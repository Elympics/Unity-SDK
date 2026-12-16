#if UNITY_EDITOR
using System;
using Elympics.Cysharp.Threading.Tasks;
using UnityEditor;
#else
using UnityEngine;
#endif

namespace Elympics
{
#if UNITY_EDITOR
    [InitializeOnLoad]
    internal static class ExitUtility
    {
        private static bool isInPlayMode;

        static ExitUtility() => EditorApplication.playModeStateChanged += change =>
        {
            if (change == PlayModeStateChange.EnteredEditMode)
                isInPlayMode = false;
            else if (change == PlayModeStateChange.EnteredPlayMode)
                isInPlayMode = true;
        };

        /// <param name="exitCode">Ignored in the Editor, which only leaves Play mode.</param>
        [System.Diagnostics.CodeAnalysis.SuppressMessage("Style", "IDE0060:Remove unused parameter", Justification = "Same signature as in the player.")]
        public static void ExitGame(int exitCode = 0) => ExitPlaymode().Forget();

        private static async UniTask ExitPlaymode()
        {
            while (!isInPlayMode)
                await UniTask.Delay(TimeSpan.FromMilliseconds(500), DelayType.Realtime);
            EditorApplication.ExitPlaymode();
        }
    }
#else
    internal static class ExitUtility
    {
        public static void ExitGame(int exitCode = 0) => Application.Quit(exitCode);
    }
#endif
}
