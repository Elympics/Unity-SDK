using System.Collections.Generic;
using System.Linq;
using UnityEditor;

namespace Elympics.Editor
{
    /// <summary>Deletes what earlier SDK versions stored in EditorPrefs for the developer account, which no longer exists.</summary>
    internal static class DeveloperAccountPrefsCleanup
    {
        internal static readonly string[] Keys =
        {
            "Username",
            "Password",
            "RefreshToken",
            "AuthToken",
            "AuthTokenExp",
            "IsLogin",
            "Elympics/TrustedCustomApiHost",
        };

        internal static readonly string[] Markers = { "IsLogin", "AuthTokenExp" };

        // Runs once per user: EditorPrefs are shared with projects on older SDKs, whose login a later run would wipe.
        private const string CleanupDoneKey = "Elympics/DeveloperAccountPrefsCleanupDone";

        [InitializeOnLoadMethod]
        private static void DeleteStoredLogin()
        {
            if (EditorPrefs.GetBool(CleanupDoneKey))
                return;
            _ = DeleteKeysIfMarked(Markers, Keys);
            EditorPrefs.SetBool(CleanupDoneKey, true);
        }

        // Username, Password and the like are generic names other tools may own, so touch them only when an Elympics login left a marker.
        internal static bool DeleteKeysIfMarked(string[] markers, string[] keys)
        {
            if (!markers.Any(EditorPrefs.HasKey))
                return false;
            DeleteKeys(keys);
            DeleteKeys(markers);
            return true;
        }

        internal static void DeleteKeys(IEnumerable<string> keys)
        {
            foreach (var key in keys)
                if (EditorPrefs.HasKey(key))
                    EditorPrefs.DeleteKey(key);
        }
    }
}
