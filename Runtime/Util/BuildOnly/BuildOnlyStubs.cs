#nullable enable

using System.Collections;
using System.Collections.Generic;
using System.ComponentModel;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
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

        private const string StubResultDescription = "returns default (null/0/false, a completed Task, an empty IEnumerator or IEnumerable, so a "
            + "coroutine ends at once and foreach runs zero times; out parameters default)";

        // The Editor's post-build scan reads these from the built assembly, so it judges the build by the defines the weaver saw.
        internal const bool CompiledForServer =
#if UNITY_SERVER
            true;
#else
            false;
#endif

        internal const bool CompiledToKeepServerBuildOnlyCode =
#if ELYMPICS_KEEP_SERVER_BUILD_ONLY_CODE
            true;
#else
            false;
#endif

        public static void ReportStrippedMethodCall(ref bool reported, string method, bool serverBuildOnly, bool asError)
        {
            if (reported)
                return;
            reported = true;
            var (attribute, build, guard) = DescribeMark(serverBuildOnly);
            Log($"{method} is {attribute}, so its body was stripped from this {build} build. It ran as a stub that does nothing and "
                + $"{StubResultDescription}. {attribute} is not a role check: guard the call with {guard}. {DocsHint}", asError);
        }

        public static void ReportStrippedTypeUse(ref bool reported, string type, bool serverBuildOnly, bool asError)
        {
            if (reported)
                return;
            reported = true;
            var (attribute, build, guard) = DescribeMark(serverBuildOnly);
            Log($"{type} is {attribute}, so all its code was stripped from this {build} build, but it was still created or accessed. "
                + $"Each of its methods does nothing and {StubResultDescription}. {attribute} is not a role check: "
                + $"create the type only under {guard} and never place it in a scene or prefab. {DocsHint}", asError);
        }

        /// <summary>An empty, stateless sequence that implements <see cref="IEnumerable{T}"/>, <see cref="IEnumerator{T}"/> and their async forms.</summary>
        public static object GetEmptySequence<T>() => EmptySequence<T>.Instance;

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

        internal static bool IsServerBuildOnlyCodeStripped =>
#if UNITY_EDITOR || UNITY_SERVER || ELYMPICS_KEEP_SERVER_BUILD_ONLY_CODE
            false;
#else
            isServerBuildOnlyCodeStripped ??= HasServerBuildOnlyStrippedMarker(LoadedAssemblies.Get());
#endif

        internal static bool HasServerBuildOnlyStrippedMarker(IEnumerable<Assembly> assemblies)
        {
            foreach (var assembly in assemblies)
                if (assembly.IsDefined(typeof(ElympicsServerBuildOnlyStrippedAttribute), false))
                    return true;
            return false;
        }

        private sealed class EmptySequence<T> : IEnumerable<T>, IEnumerator<T>, IAsyncEnumerable<T>, IAsyncEnumerator<T>
        {
            public static readonly EmptySequence<T> Instance = new();

            public T Current => default!;
            object? IEnumerator.Current => default(T);
            public IEnumerator<T> GetEnumerator() => this;
            IEnumerator IEnumerable.GetEnumerator() => this;
            public IAsyncEnumerator<T> GetAsyncEnumerator(CancellationToken cancellationToken = default) => this;
            public bool MoveNext() => false;
            public ValueTask<bool> MoveNextAsync() => new(false);
            public void Reset() { }
            public void Dispose() { }
            public ValueTask DisposeAsync() => default;
        }
    }
}
