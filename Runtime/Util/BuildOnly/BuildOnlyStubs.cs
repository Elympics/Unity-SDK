#nullable enable

using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Reflection;
using UnityEngine;

namespace Elympics
{
    /// <summary>Called by method bodies that the Elympics weaver stubbed in player builds. Don't use it in code.</summary>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public static class BuildOnlyStubs
    {
        private const string DocsHint = "See Documentation~/BuildOnlyStripping.md in the Elympics package.";

        internal const string ServerCodeStrippedMessage = "this client build has [ElympicsServerBuildOnly] code stripped, so it can't run the server simulation. "
            + "Define ELYMPICS_KEEP_SERVER_BUILD_ONLY_CODE to keep that code; the server code then ships in this build. " + DocsHint;

        public static void ReportStrippedMethodCall(ref bool reported, string method, bool serverBuildOnly, bool asError)
        {
            if (reported)
                return;
            reported = true;
            var (attribute, build, guard) = DescribeMark(serverBuildOnly);
            Log($"{method} is {attribute}, so its body was stripped from this {build} build. It ran as a stub that does nothing and returns default "
                + $"(null/0/false; out parameters default). {attribute} is not a role check: guard the call with {guard}. {DocsHint}", asError);
        }

        public static void ReportStrippedTypeUse(ref bool reported, string type, bool serverBuildOnly, bool asError)
        {
            if (reported)
                return;
            reported = true;
            var (attribute, build, guard) = DescribeMark(serverBuildOnly);
            Log($"{type} is {attribute}, so all its code was stripped from this {build} build, but it was still created or accessed. "
                + $"Its methods do nothing and return default (null/0/false; out parameters default). {attribute} is not a role check: "
                + $"create the type only under {guard} and never place it in a scene or prefab. {DocsHint}", asError);
        }

        private static (string Attribute, string Build, string Guard) DescribeMark(bool serverBuildOnly) => serverBuildOnly
            ? ("[ElympicsServerBuildOnly]", "client", "Elympics.IsServer")
            : ("[ElympicsClientBuildOnly]", "server", "Elympics.IsClient");

        private static void Log(string message, bool asError)
        {
            // UnityEngine.Debug is thread-safe; stubbed constructors may run on Unity's loading thread.
            if (asError)
                Debug.LogError(message);
            else
                Debug.LogWarning(message);
        }

#if !UNITY_EDITOR && !UNITY_SERVER && !ELYMPICS_KEEP_SERVER_BUILD_ONLY_CODE
        private static bool? isServerBuildOnlyCodeStripped;
#endif

        internal static bool IsServerBuildOnlyCodeStripped
        {
            get
            {
#if UNITY_EDITOR || UNITY_SERVER || ELYMPICS_KEEP_SERVER_BUILD_ONLY_CODE
                return false;
#else
                return isServerBuildOnlyCodeStripped ??= HasServerBuildOnlyStrippedMarker(AppDomain.CurrentDomain.GetAssemblies());
#endif
            }
        }

        internal static bool HasServerBuildOnlyStrippedMarker(IEnumerable<Assembly> assemblies)
        {
            foreach (var assembly in assemblies)
                if (assembly.IsDefined(typeof(ElympicsServerBuildOnlyStrippedAttribute), false))
                    return true;
            return false;
        }
    }
}
