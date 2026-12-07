using System;
using System.Collections.Generic;
using Mono.Cecil;

namespace Elympics.Editor.Weaving.BuildOnly
{
    /// <summary>Which assemblies may contain build-only marks: game code, not the SDK, Unity or the BCL.</summary>
    internal static class BuildOnlyAssemblies
    {
        private static readonly HashSet<string> SdkAssemblyNames = new(StringComparer.Ordinal)
        {
            "Elympics",
            "Elympics.Animation",
            "Elympics.Core",
            "Elympics.Editor",
            "Elympics.Editor.UnityCli",
            "Elympics.Editor.Weaving",
            "Elympics.Google.Protobuf",
            "Elympics.MatchConnection",
            "Elympics.MessagePack",
            "Elympics.MessagePack.Annotations",
            "Elympics.MessagePack.UnityEditor",
            "Elympics.Microsoft.NET.StringTools",
            "Elympics.Physics2D",
            "Elympics.Proto",
            "Elympics.System.Runtime.CompilerServices.Unsafe",
            "Elympics.UniTask",
            "Elympics.UniTask.Addressables",
            "Elympics.UniTask.DOTween",
            "Elympics.UniTask.Editor",
            "Elympics.UniTask.Linq",
            "Elympics.Weaving",
            "Elympics.WebRtc",
            "Elympics.WebRtc.Common",
            "Elympics.WebRtc.Other",
            "Elympics.WebRtc.WebGl",
            "GameEngineCore",
            "Unity.Elympics.Editor.CodeGen",
            "UnityConnectors",
            "mscorlib",
            "netstandard",
            "System",
            "UnityEngine",
            "UnityEditor",
        };

        private static readonly string[] ExternalPrefixes = { "Unity.", "UnityEngine.", "UnityEditor.", "System.", "Microsoft.", "Mono.", "nunit." };

        public static bool IsMarkCapable(string assemblyName)
        {
            if (string.IsNullOrEmpty(assemblyName) || SdkAssemblyNames.Contains(assemblyName))
                return false;
            foreach (var prefix in ExternalPrefixes)
                if (assemblyName.StartsWith(prefix, StringComparison.Ordinal))
                    return false;
            return true;
        }

        public static bool IsMarkCapable(TypeReference type) => IsMarkCapable(GetAssemblyName(type));

        public static string GetAssemblyName(TypeReference type) => type.Scope switch
        {
            ModuleDefinition module => module.Assembly.Name.Name,
            AssemblyNameReference assembly => assembly.Name,
            _ => type.Module.Assembly.Name.Name,
        };
    }
}
