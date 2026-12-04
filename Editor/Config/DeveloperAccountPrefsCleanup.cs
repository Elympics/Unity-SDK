using System;
using UnityEditor;

namespace Elympics.Editor
{
    /// <summary>Deletes what earlier SDK versions stored in EditorPrefs for the developer account, which no longer exists.</summary>
    internal static class DeveloperAccountPrefsCleanup
    {
        internal const string TrustedHostKey = "Elympics/TrustedCustomApiHost";

        // Username, Password and the like are generic names other tools may own, so they go only when an Elympics login left every marker.
        internal static readonly string[] GenericKeys =
        {
            "Username",
            "Password",
            "RefreshToken",
            "AuthToken",
        };

        internal static readonly string[] Markers = { "IsLogin", "AuthTokenExp" };

        // Runs once per user: EditorPrefs are shared with projects on older SDKs, whose login a later run would wipe.
        internal const string CleanupDoneKey = "Elympics/DeveloperAccountPrefsCleanupDone";

        internal static Func<string, bool> HasKey = static key => EditorPrefs.HasKey(key);
        internal static Action<string> DeleteKey = static key => EditorPrefs.DeleteKey(key);
        internal static Func<string, bool> GetBool = static key => EditorPrefs.GetBool(key);
        internal static Action<string, bool> SetBool = static (key, value) => EditorPrefs.SetBool(key, value);

        [InitializeOnLoadMethod]
        internal static void DeleteStoredLogin()
        {
            if (GetBool(CleanupDoneKey))
                return;
            DeleteKeyIfPresent(TrustedHostKey);
            if (AreAllMarkersPresent())
            {
                foreach (var key in GenericKeys)
                    DeleteKeyIfPresent(key);
                foreach (var marker in Markers)
                    DeleteKeyIfPresent(marker);
            }
            SetBool(CleanupDoneKey, true);
        }

        private static bool AreAllMarkersPresent()
        {
            foreach (var marker in Markers)
                if (!HasKey(marker))
                    return false;
            return true;
        }

        private static void DeleteKeyIfPresent(string key)
        {
            if (HasKey(key))
                DeleteKey(key);
        }
    }
}
