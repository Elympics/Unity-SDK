#nullable enable

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using Elympics.Editor.Weaving.BuildOnly;
using Mono.Cecil;
using Mono.Cecil.Cil;
using NUnit.Framework;
using ILogger = Elympics.Editor.Weaving.Components.ILogger;

namespace Elympics.Editor.Tests.BuildOnly
{
    /// <summary>The Editor-compiled assemblies under <c>Tests/Editor/BuildOnly/Fixtures</c>. The Editor never strips them, so tests strip copies themselves.</summary>
    internal static class BuildOnlyFixtures
    {
        public const string MainAssembly = "Elympics.Tests.BuildOnlyFixtures";
        public const string NoElympicsAssembly = MainAssembly + ".NoElympics";
        public const string LinkOnlyAssembly = MainAssembly + ".LinkOnly";
        public const string InvalidAssembly = MainAssembly + ".Invalid";

        public const string ServerCanary = "ELYMPICS_CANARY_SERVER";
        public const string ClientCanary = "ELYMPICS_CANARY_CLIENT";
        public const string KeptText = "ELYMPICS_KEEP";

        public static readonly string[] ClientBuild = Array.Empty<string>();
        public static readonly string[] DevelopmentClientBuild = { "DEVELOPMENT_BUILD" };
        public static readonly string[] ServerBuild = { "UNITY_SERVER" };
        public static readonly string[] KeepServerCodeBuild = { BuildOnlyStripper.KeepServerCodeDefine };

        public static string ScriptAssembliesDirectory => Path.GetDirectoryName(typeof(ElympicsVar).Assembly.Location)!;

        public static string GetPath(string assemblyName) => Path.Combine(ScriptAssembliesDirectory, assemblyName + ".dll");

        public static AssemblyDefinition ReadAssembly(string path, IAssemblyResolver resolver)
        {
            var pdbPath = Path.ChangeExtension(path, ".pdb");
            var hasSymbols = File.Exists(pdbPath);
            return AssemblyDefinition.ReadAssembly(new MemoryStream(File.ReadAllBytes(path)), new ReaderParameters
            {
                ReadingMode = ReadingMode.Immediate,
                AssemblyResolver = resolver,
                ReadSymbols = hasSymbols,
                SymbolReaderProvider = hasSymbols ? new PortablePdbReaderProvider() : null,
                SymbolStream = hasSymbols ? new MemoryStream(File.ReadAllBytes(pdbPath)) : null,
            });
        }

        /// <summary>Writes like the weaver does: a portable PDB next to the PE.</summary>
        public static (byte[] Pe, byte[] Pdb) WriteAssembly(AssemblyDefinition assembly)
        {
            using var pe = new MemoryStream();
            using var pdb = new MemoryStream();
            var hasSymbols = assembly.MainModule.HasSymbols;
            assembly.Write(pe, new WriterParameters
            {
                WriteSymbols = hasSymbols,
                SymbolWriterProvider = hasSymbols ? new PortablePdbWriterProvider() : null,
                SymbolStream = hasSymbols ? pdb : null,
            });
            return (pe.ToArray(), pdb.ToArray());
        }

        public static bool ContainsText(byte[] bytes, string text) =>
            ContainsBytes(bytes, System.Text.Encoding.UTF8.GetBytes(text)) || ContainsBytes(bytes, System.Text.Encoding.Unicode.GetBytes(text));

        public static bool ContainsBytes(byte[] bytes, byte[] pattern)
        {
            for (var i = 0; i <= bytes.Length - pattern.Length; i++)
            {
                var j = 0;
                while (j < pattern.Length && bytes[i + j] == pattern[j])
                    j++;
                if (j == pattern.Length)
                    return true;
            }
            return false;
        }
    }

    /// <summary>One fixture assembly read twice: <see cref="Original"/> as compiled and <see cref="Stripped"/> after <see cref="BuildOnlyStripper.Process"/>.</summary>
    internal sealed class StrippedFixture : IDisposable
    {
        private readonly LoadedAssemblyResolver _resolver = new();

        public StrippedFixture(string assemblyName, IReadOnlyCollection<string> defines)
        {
            Namespace = assemblyName;
            Original = BuildOnlyFixtures.ReadAssembly(BuildOnlyFixtures.GetPath(assemblyName), _resolver);
            Stripped = BuildOnlyFixtures.ReadAssembly(BuildOnlyFixtures.GetPath(assemblyName), _resolver);
            Result = BuildOnlyStripper.Process(Stripped.MainModule, defines, Logger);
        }

        public string Namespace { get; }
        public AssemblyDefinition Original { get; }
        public AssemblyDefinition Stripped { get; }
        public BuildOnlyStripResult? Result { get; }
        public CollectingLogger Logger { get; } = new();

        public BuildOnlyStripResult GetResult() => Result ?? throw new AssertionException("BuildOnlyStripper.Process returned null.");

        public TypeDefinition GetOriginalType(string name) => FindType(Original, name);

        public TypeDefinition GetStrippedType(string name) => FindType(Stripped, name);

        public MethodDefinition GetStrippedMethod(string typeName, string methodName) =>
            GetStrippedType(typeName).Methods.Single(method => method.Name == methodName);

        /// <summary>Loads <see cref="Stripped"/> under a unique name, so it doesn't clash with the Editor's copy of the fixture assembly.</summary>
        public Assembly LoadStripped()
        {
            var name = Namespace + ".Stripped" + Guid.NewGuid().ToString("N");
            Stripped.Name.Name = name;
            Stripped.MainModule.Name = name + ".dll";
            var (pe, pdb) = BuildOnlyFixtures.WriteAssembly(Stripped);
            return pdb.Length > 0 ? Assembly.Load(pe, pdb) : Assembly.Load(pe);
        }

        public void Dispose()
        {
            Original.Dispose();
            Stripped.Dispose();
            _resolver.Dispose();
        }

        private TypeDefinition FindType(AssemblyDefinition assembly, string name) =>
            assembly.MainModule.GetType(Namespace + "." + name) ?? throw new AssertionException($"No type {Namespace}.{name} in {assembly.Name.Name}.");
    }

    internal sealed class CollectingLogger : ILogger
    {
        public List<string> Warnings { get; } = new();
        public List<string> Errors { get; } = new();

        public void LogInfo(string message, string filePath, int lineNumber) { }

        public void LogWarning(string message, string filePath, int lineNumber) => Warnings.Add(message);

        public void LogError(string message, string filePath, int lineNumber) => Errors.Add(message);

        public void LogException(Exception exception, string filePath, int lineNumber) => Errors.Add(exception.ToString());
    }

    /// <summary>Resolves references from the assemblies the Editor has loaded, falling back to <c>Library/ScriptAssemblies</c>.</summary>
    internal sealed class LoadedAssemblyResolver : IAssemblyResolver
    {
        private readonly Dictionary<string, AssemblyDefinition?> _cache = new(StringComparer.Ordinal);

        public AssemblyDefinition Resolve(AssemblyNameReference name) => Resolve(name, new ReaderParameters());

        public AssemblyDefinition Resolve(AssemblyNameReference name, ReaderParameters parameters)
        {
            if (!_cache.TryGetValue(name.Name, out var assembly))
            {
                var path = FindPath(name.Name);
                assembly = path != null
                    ? AssemblyDefinition.ReadAssembly(path, new ReaderParameters { AssemblyResolver = this, ReadingMode = ReadingMode.Deferred, InMemory = true })
                    : null;
                _cache[name.Name] = assembly;
            }
            return assembly!;
        }

        public static string? FindPath(string name)
        {
            foreach (var loaded in AppDomain.CurrentDomain.GetAssemblies())
                if (!loaded.IsDynamic && loaded.GetName().Name == name && !string.IsNullOrEmpty(loaded.Location))
                    return loaded.Location;
            var scriptAssembly = BuildOnlyFixtures.GetPath(name);
            return File.Exists(scriptAssembly) ? scriptAssembly : null;
        }

        public void Dispose()
        {
            foreach (var assembly in _cache.Values)
                assembly?.Dispose();
            _cache.Clear();
        }
    }

    /// <summary>Formats IL so stubs can be compared with golden listings and unchanged bodies with their originals.</summary>
    internal static class BuildOnlyIl
    {
        public const string Flag = "flag";

        public static string[] FormatBody(MethodDefinition method) =>
            method.HasBody ? method.Body.Instructions.Select(instruction => FormatInstruction(method, instruction)).ToArray() : Array.Empty<string>();

        public static bool HasStringStartingWith(MethodDefinition method, string prefix) =>
            method.HasBody && method.Body.Instructions.Any(instruction => instruction.Operand is string text && text.StartsWith(prefix, StringComparison.Ordinal));

        private static string FormatInstruction(MethodDefinition method, Instruction instruction)
        {
            var operand = FormatOperand(method, instruction.Operand);
            return operand.Length == 0 ? instruction.OpCode.Name : instruction.OpCode.Name + " " + operand;
        }

        private static string FormatOperand(MethodDefinition method, object? operand) => operand switch
        {
            null => "",
            FieldReference field when field.Name.StartsWith(BuildOnlyStubEmitter.ReportedFlagPrefix, StringComparison.Ordinal) => Flag,
            FieldReference field => FormatType(field.DeclaringType) + "::" + field.Name,
            GenericInstanceMethod generic => FormatType(generic.DeclaringType) + "::" + generic.Name + "<" + string.Join(",", generic.GenericArguments.Select(FormatType)) + ">",
            MethodReference callee => FormatType(callee.DeclaringType) + "::" + callee.Name,
            TypeReference type => FormatType(type),
            VariableDefinition variable => "V_" + variable.Index,
            ParameterDefinition parameter => parameter.Name,
            string text => "\"" + text + "\"",
            Instruction target => "IL_" + method.Body.Instructions.IndexOf(target),
            Instruction[] targets => string.Join(",", targets.Select(target => "IL_" + method.Body.Instructions.IndexOf(target))),
            float number => number.ToString(CultureInfo.InvariantCulture),
            double number => number.ToString(CultureInfo.InvariantCulture),
            IFormattable number => number.ToString(null, CultureInfo.InvariantCulture),
            _ => operand.ToString(),
        };

        private static string FormatType(TypeReference type) => type is GenericInstanceType generic
            ? generic.ElementType.Name + "<" + string.Join(",", generic.GenericArguments.Select(FormatType)) + ">"
            : type.Name;
    }
}
