using System;
using JetBrains.Annotations;

namespace Elympics
{
    /// <summary>
    /// <para><b>WARNING: build-only code stripping, not a role check.</b> In every player build without <c>UNITY_SERVER</c> (clients, WebGL),
    /// unless <c>ELYMPICS_KEEP_SERVER_BUILD_ONLY_CODE</c> is defined, the body of the marked method, or of every member of the marked type, is replaced with a stub.</para>
    /// <para><b>1. A stripped member still exists and is still called.</b> It does nothing and <b>returns <c>default</c></b>
    /// (<c>null</c>, <c>0</c>, <c>false</c>, an empty struct; <c>out</c> parameters are set to <c>default</c>), so the caller keeps running on wrong values.</para>
    /// <para><b>2. It does not replace <c>Elympics.IsServer</c>.</b> Keep guarding server code with <c>IsServer</c>.
    /// The Editor never strips anything, so Play Mode behaves differently from a player build.</para>
    /// <para><b>3. Fields and serialized data are NOT stripped and NOT protected:</b> field declarations, serialized values (scenes, prefabs, ScriptableObjects),
    /// constants and string literals outside stripped bodies all still ship.</para>
    /// <para><b>4. Unmarked helpers called by a marked method still ship.</b> Mark whole algorithm classes, not single entry points.</para>
    /// </summary>
    /// <remarks>
    /// <para>Single-player and half-remote server matches in a client build run the stubs, unless
    /// <c>ELYMPICS_KEEP_SERVER_BUILD_ONLY_CODE</c> is defined (which ships the server code).</para>
    /// <para>Type marks are inherited by derived types and by implementers of a marked interface;
    /// method marks are inherited by overrides and interface implementations.</para>
    /// <para>A marked type exists on one side only: add it at runtime (e.g. <c>AddComponent</c> under <c>Elympics.IsServer</c>),
    /// never place it in a scene or prefab, and keep synchronized state (<c>ElympicsVar</c>s) in unmarked components.</para>
    /// <para>See <c>Documentation~/BuildOnlyStripping.md</c> in the Elympics package.</para>
    /// </remarks>
    [PublicAPI]
    [AttributeUsage(AttributeTargets.Class | AttributeTargets.Struct | AttributeTargets.Interface | AttributeTargets.Method
        | AttributeTargets.Property | AttributeTargets.Event, Inherited = false)]
    public sealed class ElympicsServerBuildOnlyAttribute : Attribute
    {
        /// <summary>True in client players, which stub marked code unless <c>ELYMPICS_KEEP_SERVER_BUILD_ONLY_CODE</c> is defined.
        /// False in the Editor and in server players. Call a fallback instead of a marked member when it's true: the stub then doesn't run or log.</summary>
        public static bool IsCodeStripped =>
#if UNITY_EDITOR || UNITY_SERVER || ELYMPICS_KEEP_SERVER_BUILD_ONLY_CODE
            false;
#else
            true;
#endif
    }
}
