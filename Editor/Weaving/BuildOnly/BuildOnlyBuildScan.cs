#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Mono.Cecil;

namespace Elympics.Editor.Weaving.BuildOnly
{
    /// <summary>
    /// Reads the woven script assemblies of a player build, collects what was stripped and checks that every collected body is a stub.
    /// It judges the build by the defines compiled into the built Elympics assembly, which are the defines the weaver saw.
    /// </summary>
    internal sealed class BuildOnlyBuildScan
    {
        internal const string RuntimeAssemblyName = "Elympics";
        private static readonly string StubsTypeFullName = typeof(BuildOnlyStubs).FullName!;

        private BuildOnlyBuildScan(BuildOnlySides? strippedSide) => StrippedSide = strippedSide;

        public bool ServerBuild => StrippedSide == BuildOnlySides.Client;
        /// <summary>The side this build strips; <c>null</c> when <c>ELYMPICS_KEEP_SERVER_BUILD_ONLY_CODE</c> keeps the server code of a client build.</summary>
        public BuildOnlySides? StrippedSide { get; }
        public List<string> StrippedTypes { get; } = new();
        public List<string> StrippedMembers { get; } = new();
        /// <summary>Warnings: strips that come only from an inherited mark, and extern methods that ship.</summary>
        public List<string> Warnings { get; } = new();
        /// <summary>Bodies that should be stubs but aren't, and link problems the weaver should have reported. Any of them must fail the build.</summary>
        public List<string> Failures { get; } = new();

        public string BuildName => ServerBuild ? "server" : "client";

        /// <param name="assemblyPaths">The paths of the build's managed assemblies, as the build report lists them.</param>
        /// <returns><c>null</c> when the build has no Elympics assembly, so nothing in it can be marked, or when that assembly has no build constants and nothing is marked.</returns>
        /// <exception cref="InvalidOperationException">The file of Elympics or of a listed mark-capable assembly is missing, or Elympics has no build constants but some assembly is marked.</exception>
        public static BuildOnlyBuildScan? Run(IEnumerable<string> assemblyPaths)
        {
            using var resolver = BuildOnlyDirectoryResolver.CreateForListedPaths(assemblyPaths);
            if (resolver == null)
                return null;
            var assemblyNames = resolver.ListedNames;
            if (resolver.Read(RuntimeAssemblyName) is not { } runtimeAssembly)
                return assemblyNames.Contains(RuntimeAssemblyName) ? throw CreateMissingFileException(resolver, RuntimeAssemblyName) : null;
            if (!TryReadBuildKind(runtimeAssembly.MainModule, out var serverBuild, out var keepServerCode))
                return HasAnyMark(resolver, assemblyNames)
                    ? throw new InvalidOperationException($"The built {RuntimeAssemblyName} assembly has no {StubsTypeFullName} build constants, so the kind of build is unknown.")
                    : null;

            var strippedSide = BuildOnlyStripper.GetStrippedSide(serverBuild, keepServerCode);
            var scan = new BuildOnlyBuildScan(strippedSide);
            if (strippedSide is not { } side)
                return scan;

            var marks = new BuildOnlyMarks();
            foreach (var name in assemblyNames)
            {
                if (!BuildOnlyAssemblies.IsMarkCapable(name))
                    continue;
                var module = ReadListed(resolver, name).MainModule;
                if (BuildOnlyMarks.HasAnyActiveMark(module, marks, side))
                    scan.Add(module, marks, side);
            }
            return scan;
        }

        private static bool HasAnyMark(BuildOnlyDirectoryResolver resolver, IEnumerable<string> assemblyNames)
        {
            var marks = new BuildOnlyMarks();
            foreach (var name in assemblyNames)
                if (BuildOnlyAssemblies.IsMarkCapable(name) && ReadListed(resolver, name).MainModule is var module
                    && (BuildOnlyMarks.HasAnyActiveMark(module, marks, BuildOnlySides.Server)
                        || BuildOnlyMarks.HasAnyActiveMark(module, marks, BuildOnlySides.Client)))
                    return true;
            return false;
        }

        private static AssemblyDefinition ReadListed(BuildOnlyDirectoryResolver resolver, string name) =>
            resolver.Read(name) ?? throw CreateMissingFileException(resolver, name);

        private static InvalidOperationException CreateMissingFileException(BuildOnlyDirectoryResolver resolver, string name) =>
            new($"The build lists the {name} assembly at {resolver.GetPath(name)}, but the file isn't there.");

        private static bool TryReadBuildKind(ModuleDefinition runtimeModule, out bool serverBuild, out bool keepServerCode)
        {
            serverBuild = keepServerCode = false;
            if (runtimeModule.GetType(StubsTypeFullName) is not { } stubs)
                return false;
            var found = 0;
            foreach (var field in stubs.Fields)
            {
                if (!field.HasConstant || field.Constant is not bool value)
                    continue;
                if (field.Name == nameof(BuildOnlyStubs.CompiledForServer))
                    (serverBuild, found) = (value, found + 1);
                else if (field.Name == nameof(BuildOnlyStubs.CompiledToKeepServerBuildOnlyCode))
                    (keepServerCode, found) = (value, found + 1);
            }
            return found == 2;
        }

        private void Add(ModuleDefinition module, BuildOnlyMarks marks, BuildOnlySides side)
        {
            var collection = BuildOnlyCollector.Collect(module, marks, side);
            var attribute = side.GetAttributeName();
            foreach (var type in collection.StrippedTypes)
                StrippedTypes.Add(BuildOnlyNames.GetTypeName(type));
            foreach (var method in collection.StrippedMembers)
                StrippedMembers.Add(BuildOnlyNames.GetMethodName(method));
            foreach (var type in collection.InheritedTypes)
            {
                var source = marks.FindInheritedMarkSource(type, side);
                Warnings.Add($"{BuildOnlyNames.GetTypeName(type)} was stripped from this {BuildName} build only because "
                    + $"{(source != null ? BuildOnlyNames.GetTypeName(source) : "a base type or an interface")} is {attribute}. Mark it with {attribute} to make that explicit.");
            }
            foreach (var method in collection.InheritedMembers)
            {
                var source = marks.FindInheritedMarkSource(method, side);
                Warnings.Add($"{BuildOnlyNames.GetMethodName(method)} was stripped from this {BuildName} build only because "
                    + $"{(source != null ? BuildOnlyNames.GetMethodName(source) : "the method it overrides or implements")} is {attribute}. Mark it with {attribute} to make that explicit.");
            }
            foreach (var method in collection.KeptExterns)
            {
                var library = method.PInvokeInfo?.Module?.Name is { Length: > 0 } name ? $"native library \"{name}\"" : "an internal call";
                Warnings.Add($"{BuildOnlyNames.GetMethodName(method)} is {attribute}, but it is an extern method ({library}) with no body to strip, so it ships "
                    + $"in this {BuildName} build. Leave the native library out of {BuildName} builds yourself.");
            }

            foreach (var target in collection.Targets)
                if (!BuildOnlyStubEmitter.IsStubShaped(target))
                    Failures.Add($"{BuildOnlyNames.GetMethodName(target)} is {attribute}, but its body ships in this {BuildName} build: the Elympics weaver didn't stub it.");
            for (var i = 0; i < marks.LinkProblems.Count; i++)
            {
                var problem = marks.LinkProblems[i];
                if (marks.IsActiveLinkProblem(problem, module, side))
                    Failures.Add($"{BuildOnlyNames.GetTypeName(problem.Type)}: the Elympics weaver should have reported a {problem.Kind} problem with "
                        + $"{BuildOnlyNames.GetMethodName(problem.MarkedMethod)}, which is {attribute}, and failed the build.");
            }
        }

        public string FormatReport()
        {
            var text = new StringBuilder();
            if (StrippedSide is not { } side)
            {
                _ = text.AppendLine("ELYMPICS_KEEP_SERVER_BUILD_ONLY_CODE is defined, so this client build keeps all [ElympicsServerBuildOnly] code: it ships in the build.");
                return text.ToString();
            }

            var attribute = side.GetAttributeName();
            _ = text.Append("Elympics stripped ").Append(StrippedTypes.Count).Append(" types and ").Append(StrippedMembers.Count)
                .Append(" members marked ").Append(attribute).Append(" from this ").Append(BuildName).AppendLine(" build.")
                .AppendLine("- STRIPPED METHODS STILL EXIST AND RETURN DEFAULT: null/0/false, a completed Task, an empty IEnumerator/IEnumerable; out parameters default. Callers keep running on those values.")
                .AppendLine("- NOT A ROLE CHECK: this is build-only stripping, the Editor never strips. Keep your Elympics.IsServer/IsClient guards.")
                .AppendLine("- FIELDS AND SERIALIZED DATA ARE NOT STRIPPED AND NOT PROTECTED: serialized fields, scene/prefab/ScriptableObject values, constants and string literals outside stripped bodies ship.")
                .AppendLine("- UNMARKED HELPERS STILL SHIP: methods that a stripped method calls are kept unless they are marked too.");
            if (side == BuildOnlySides.Server && StrippedTypes.Count + StrippedMembers.Count > 0)
                _ = text.AppendLine("- Single-player and half-remote server modes can't launch from this build. Define ELYMPICS_KEEP_SERVER_BUILD_ONLY_CODE to allow them; the server code then ships.");
            _ = text.AppendLine("See Documentation~/BuildOnlyStripping.md in the Elympics package.");
            AppendSection(text, "Stripped types (all their code):", StrippedTypes);
            AppendSection(text, "Stripped members:", StrippedMembers);
            AppendSection(text, "Warnings:", Warnings);
            AppendSection(text, "Errors:", Failures);
            return text.ToString();
        }

        private static void AppendSection(StringBuilder text, string title, List<string> lines)
        {
            if (lines.Count == 0)
                return;
            _ = text.AppendLine().AppendLine(title);
            foreach (var line in lines)
                _ = text.Append("  ").AppendLine(line);
        }
    }

    /// <summary>
    /// Resolves the build's listed assemblies from their own paths, and any other assembly from the folder of the listed Elympics assembly
    /// (or of the first listed one); returns <c>null</c> for anything missing.
    /// </summary>
    internal sealed class BuildOnlyDirectoryResolver : IAssemblyResolver
    {
        public string ManagedDirectory { get; }
        /// <summary>The listed assembly names, in list order, each once.</summary>
        public List<string> ListedNames { get; } = new();
        private readonly Dictionary<string, string> _listedPaths = new(StringComparer.Ordinal);
        private readonly Dictionary<string, AssemblyDefinition?> _cache = new(StringComparer.Ordinal);

        private BuildOnlyDirectoryResolver(string directory) => ManagedDirectory = directory;

        /// <summary>A name listed more than once resolves to its copy in <see cref="ManagedDirectory"/>, otherwise to its first path.</summary>
        /// <returns><c>null</c> when nothing is listed.</returns>
        public static BuildOnlyDirectoryResolver? CreateForListedPaths(IEnumerable<string> assemblyPaths)
        {
            var paths = assemblyPaths.ToList();
            if (paths.Count == 0)
                return null;
            var anchor = paths.FirstOrDefault(path => Path.GetFileNameWithoutExtension(path) == BuildOnlyBuildScan.RuntimeAssemblyName) ?? paths[0];
            var resolver = new BuildOnlyDirectoryResolver(Path.GetDirectoryName(anchor) ?? string.Empty);
            foreach (var path in paths)
            {
                var name = Path.GetFileNameWithoutExtension(path);
                if (!resolver._listedPaths.TryGetValue(name, out var listed))
                {
                    resolver.ListedNames.Add(name);
                    resolver._listedPaths[name] = path;
                }
                else if (Path.GetDirectoryName(listed) != resolver.ManagedDirectory && Path.GetDirectoryName(path) == resolver.ManagedDirectory)
                    resolver._listedPaths[name] = path;
            }
            return resolver;
        }

        public string GetPath(string name) => _listedPaths.TryGetValue(name, out var path) ? path : Path.Combine(ManagedDirectory, name + ".dll");

        public AssemblyDefinition? Read(string name)
        {
            if (_cache.TryGetValue(name, out var cached))
                return cached;
            var path = GetPath(name);
            var assembly = File.Exists(path)
                ? AssemblyDefinition.ReadAssembly(path, new ReaderParameters { AssemblyResolver = this, InMemory = true, ReadingMode = ReadingMode.Deferred })
                : null;
            _cache[name] = assembly;
            return assembly;
        }

        public AssemblyDefinition? Resolve(AssemblyNameReference name) => Read(name.Name);

        public AssemblyDefinition? Resolve(AssemblyNameReference name, ReaderParameters parameters) => Read(name.Name);

        public void Dispose()
        {
            foreach (var assembly in _cache.Values)
                assembly?.Dispose();
            _cache.Clear();
        }
    }
}
