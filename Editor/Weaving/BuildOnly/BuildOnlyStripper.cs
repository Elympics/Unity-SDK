#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using Elympics.Editor.Weaving.Components;
using Mono.Cecil;
using Mono.Cecil.Cil;

namespace Elympics.Editor.Weaving.BuildOnly
{
    internal sealed class BuildOnlyStripResult
    {
        public BuildOnlyStripResult(BuildOnlyCollection collection, bool hasErrors, bool modified) =>
            (Collection, HasErrors, Modified) = (collection, hasErrors, modified);

        public BuildOnlyCollection Collection { get; }
        /// <summary>Validation failed, so nothing was stubbed and the module is unchanged.</summary>
        public bool HasErrors { get; }
        public bool Modified { get; }
        public bool StrippedServerCode => Modified && Collection.StrippedSide == BuildOnlySides.Server;
    }

    /// <summary>Collects, validates and stubs the build-only code of one module.</summary>
    internal static class BuildOnlyStripper
    {
        internal const string KeepServerCodeDefine = "ELYMPICS_KEEP_SERVER_BUILD_ONLY_CODE";
        private const string ServerDefine = "UNITY_SERVER";
        private const string DevelopmentBuildDefine = "DEVELOPMENT_BUILD";
        private const string PrivateImplementationDetailsPrefix = "<PrivateImplementationDetails>";

        private static readonly string RpcAttributeFullName = typeof(ElympicsRpcAttribute).FullName!;
        private static readonly string StrippedMarkerFullName = typeof(ElympicsServerBuildOnlyStrippedAttribute).FullName!;
        private static readonly string ElympicsVarFullName = typeof(ElympicsVar).FullName!;

        /// <summary>The side a player build compiled with <paramref name="defines"/> strips; <c>null</c> when the opt-out define keeps the server code of a client build.</summary>
        public static BuildOnlySides? GetStrippedSide(IReadOnlyCollection<string> defines) =>
            GetStrippedSide(defines.Contains(ServerDefine), defines.Contains(KeepServerCodeDefine));

        /// <summary>The side a player build strips; <c>null</c> when <paramref name="keepServerCode"/> keeps the server code of a client build.</summary>
        public static BuildOnlySides? GetStrippedSide(bool serverBuild, bool keepServerCode)
        {
            if (serverBuild)
                return BuildOnlySides.Client;
            return keepServerCode ? null : BuildOnlySides.Server;
        }

        /// <summary>Strips <paramref name="module"/> of a player build compiled with <paramref name="defines"/>; <c>null</c> when there is nothing to do.</summary>
        public static BuildOnlyStripResult? Process(ModuleDefinition module, IReadOnlyCollection<string> defines, ILogger logger)
        {
            if (GetStrippedSide(defines) is not { } strippedSide)
                return null;
            var marks = new BuildOnlyMarks();
            return BuildOnlyMarks.HasAnyActiveMark(module, marks, strippedSide)
                ? Run(module, marks, strippedSide, defines.Contains(DevelopmentBuildDefine), logger)
                : null;
        }

        public static BuildOnlyStripResult Run(ModuleDefinition module, BuildOnlyMarks marks, BuildOnlySides strippedSide, bool asError, ILogger logger)
        {
            var collection = BuildOnlyCollector.Collect(module, marks, strippedSide);
            var validator = new BuildOnlyValidator(module, marks, collection, logger);
            validator.Validate();
            if (validator.HasErrors)
                return new BuildOnlyStripResult(collection, true, false);

            var rvaFields = CollectRvaFields(collection.Targets);
            var emitter = new BuildOnlyStubEmitter(module, strippedSide, asError);
            foreach (var method in collection.Targets)
                emitter.Stub(method, collection.GetKind(method));
            foreach (var type in collection.TypesWithoutStaticConstructor)
                emitter.Stub(emitter.AddStaticConstructor(type), StubKind.TypeConstructor);
            foreach (var type in module.GetTypes())
                if (type.IsBeforeFieldInit && marks.GetTypeMark(type).Sides.Has(strippedSide) && !BuildOnlyCollector.IsCompilerGenerated(type))
                    type.IsBeforeFieldInit = false;
            ZeroOrphanedRvaFields(module, rvaFields);

            var modified = collection.Targets.Count > 0 || collection.TypesWithoutStaticConstructor.Count > 0;
            if (modified && strippedSide == BuildOnlySides.Server)
                AddStrippedMarker(module);
            return new BuildOnlyStripResult(collection, false, modified);
        }

        /// <summary>Static data blobs (array initializers, <c>u8</c> literals) used by <paramref name="methods"/>, collected before their bodies are stubbed.</summary>
        private static HashSet<FieldDefinition> CollectRvaFields(IEnumerable<MethodDefinition> methods)
        {
            var fields = new HashSet<FieldDefinition>();
            foreach (var method in methods)
                foreach (var instruction in method.Body.Instructions)
                    if (GetRvaField(instruction) is { } field)
                        _ = fields.Add(field);
            return fields;
        }

        /// <summary>Blobs that only stubbed bodies used would still ship their data. The compiler shares blobs, so zero only those nothing else references.</summary>
        private static void ZeroOrphanedRvaFields(ModuleDefinition module, HashSet<FieldDefinition> candidates)
        {
            if (candidates.Count == 0)
                return;
            foreach (var type in module.GetTypes())
                foreach (var method in type.Methods)
                    if (method.HasBody)
                        foreach (var instruction in method.Body.Instructions)
                            if (GetRvaField(instruction) is { } field)
                                _ = candidates.Remove(field);
            foreach (var field in candidates)
                field.InitialValue = new byte[field.InitialValue.Length];
        }

        private static FieldDefinition? GetRvaField(Instruction instruction)
        {
            if (instruction.Operand is not FieldReference reference
                || !reference.DeclaringType.Name.StartsWith(PrivateImplementationDetailsPrefix, StringComparison.Ordinal))
                return null;
            var field = reference as FieldDefinition ?? reference.Resolve();
            return field?.InitialValue is { Length: > 0 } ? field : null;
        }

        private static void AddStrippedMarker(ModuleDefinition module)
        {
            foreach (var attribute in module.Assembly.CustomAttributes)
                if (attribute.AttributeType.FullName == StrippedMarkerFullName)
                    return;
            module.Assembly.CustomAttributes.Add(BuildOnlyRuntimeReferences.CreateStrippedMarker(module));
        }

        private sealed class BuildOnlyValidator
        {
            private readonly ModuleDefinition _module;
            private readonly BuildOnlyMarks _marks;
            private readonly BuildOnlyCollection _collection;
            private readonly ILogger _logger;
            private readonly BuildOnlySides _side;
            private readonly string _attribute;
            private readonly string _build;
            private readonly HashSet<string> _reportedFieldTypes = new(StringComparer.Ordinal);

            public BuildOnlyValidator(ModuleDefinition module, BuildOnlyMarks marks, BuildOnlyCollection collection, ILogger logger)
            {
                (_module, _marks, _collection, _logger) = (module, marks, collection, logger);
                _side = collection.StrippedSide;
                _attribute = _side.GetAttributeName();
                _build = _side.GetStrippingBuildName();
            }

            public bool HasErrors { get; private set; }

            public void Validate()
            {
                ValidateConflicts();
                ValidateTargets();
                ValidateElympicsVars();
                ValidateLinkProblems();
                ValidateForwarders();
                foreach (var unresolved in _marks.Unresolved)
                {
                    var (file, line) = GetLocation(unresolved.Context);
                    _logger.LogWarning($"Couldn't resolve {unresolved.Name} from assembly {unresolved.Assembly}, which {BuildOnlyNames.GetTypeName(unresolved.Context)} needs. "
                        + "A build-only mark on it, or inherited through it, is missed here. The post-build check fails the build if marked code ships.", file, line);
                }
            }

            private void ValidateConflicts()
            {
                foreach (var type in _module.GetTypes())
                {
                    if (_marks.GetTypeMark(type).Sides == BuildOnlySides.Both)
                    {
                        if (type.DeclaringType == null || _marks.GetTypeMark(type.DeclaringType).Sides != BuildOnlySides.Both)
                            ReportError(GetLocation(type), $"{BuildOnlyNames.GetTypeName(type)} is both [ElympicsServerBuildOnly] ({DescribeSource(type, BuildOnlySides.Server)}) "
                                + $"and [ElympicsClientBuildOnly] ({DescribeSource(type, BuildOnlySides.Client)}), so it would be stripped from every build. Remove one of the marks.");
                        continue;
                    }
                    foreach (var method in type.Methods)
                        if (_marks.GetMethodMark(method).Sides == BuildOnlySides.Both)
                            ReportError(GetLocation(method), $"{BuildOnlyNames.GetMethodName(method)} is both [ElympicsServerBuildOnly] ({DescribeSource(method, BuildOnlySides.Server)}) "
                                + $"and [ElympicsClientBuildOnly] ({DescribeSource(method, BuildOnlySides.Client)}), so it would be stripped from every build. Remove one of the marks.");
                }
            }

            private void ValidateTargets()
            {
                foreach (var method in _collection.Targets)
                {
                    var name = BuildOnlyNames.GetMethodName(method);
                    if (HasAttribute(method, RpcAttributeFullName))
                        ReportError(GetLocation(method), $"{name} is an [ElympicsRpc] and is {_attribute}, directly or through its type. "
                            + $"An RPC must exist in both client and server builds: remove the mark, or move the RPC out of the {_attribute} type.");
                    if (BuildOnlyStubEmitter.StripModifiers(method.ReturnType) is ByReferenceType)
                        ReportError(GetLocation(method), $"{name} returns by reference, so it can't be stripped from {_build} builds. "
                            + $"Return by value, or mark individual methods with {_attribute} instead of the whole type.");
                    if (method.IsConstructor && !method.IsStatic && !BuildOnlyStubEmitter.HasBaseConstructorCall(method))
                        ReportError(GetLocation(method), $"{name} calls no base or this constructor, so it can't be stripped from {_build} builds.");
                }
            }

            private void ValidateElympicsVars()
            {
                foreach (var type in _module.GetTypes())
                {
                    if (!_marks.GetTypeMark(type).Sides.Has(_side) || BuildOnlyCollector.IsCompilerGenerated(type))
                        continue;
                    for (var level = type; level != null; level = FindUnstrippedBase(level, type))
                        foreach (var field in level.Fields)
                            if (IsElympicsVar(field, type))
                                ReportError(GetLocation(type), $"{BuildOnlyNames.GetTypeName(type)} is {_attribute} but "
                                    + (level == type ? "declares" : $"inherits from {BuildOnlyNames.GetTypeName(level)}")
                                    + $" the ElympicsVar field {field.Name}. Build-only types exist in one kind of build only, so they can't hold synced state: "
                                    + "keep ElympicsVars in an unmarked component.");
                }
            }

            /// <summary>The next base type to check for fields; a stripped base reports its own fields.</summary>
            private TypeDefinition? FindUnstrippedBase(TypeDefinition level, TypeDefinition context)
            {
                if (level.BaseType == null || _marks.ResolveMarkCapable(level.BaseType, context) is not { } baseType)
                    return null;
                return _marks.GetTypeMark(baseType).Sides.Has(_side) ? null : baseType;
            }

            private bool IsElympicsVar(FieldDefinition field, TypeDefinition context)
            {
                var type = BuildOnlyStubEmitter.StripModifiers(field.FieldType);
                if (type is GenericInstanceType instance)
                    type = instance.ElementType;
                while (true)
                {
                    if (type is TypeSpecification || type.IsGenericParameter || type.IsPrimitive || IsPlatformAssembly(BuildOnlyAssemblies.GetAssemblyName(type)))
                        return false;
                    if (type.FullName == ElympicsVarFullName)
                        return true;
                    TypeDefinition? definition;
                    try
                    {
                        definition = type.Resolve();
                    }
                    catch (Exception)
                    {
                        definition = null;
                    }
                    if (definition == null)
                    {
                        if (_reportedFieldTypes.Add(type.FullName))
                        {
                            var (file, line) = GetLocation(context);
                            _logger.LogWarning($"Couldn't resolve {type.FullName}, the type of {BuildOnlyNames.GetTypeName(field.DeclaringType)}.{field.Name}, "
                                + "so Elympics can't check that it isn't an ElympicsVar.", file, line);
                        }
                        return false;
                    }
                    if (definition.BaseType == null)
                        return false;
                    type = definition.BaseType is GenericInstanceType baseInstance ? baseInstance.ElementType : definition.BaseType;
                }
            }

            private static bool IsPlatformAssembly(string name) =>
                name is "mscorlib" or "netstandard" or "System" or "UnityEngine"
                || name.StartsWith("System.", StringComparison.Ordinal)
                || name.StartsWith("UnityEngine.", StringComparison.Ordinal)
                || name.StartsWith("Unity.", StringComparison.Ordinal)
                || name.StartsWith("Microsoft.", StringComparison.Ordinal);

            private void ValidateLinkProblems()
            {
                for (var i = 0; i < _marks.LinkProblems.Count; i++)
                {
                    var problem = _marks.LinkProblems[i];
                    if (!_marks.IsActiveLinkProblem(problem, _module, _side))
                        continue;
                    var typeName = BuildOnlyNames.GetTypeName(problem.Type);
                    var markedName = BuildOnlyNames.GetMethodName(problem.MarkedMethod);
                    switch (problem.Kind)
                    {
                        case LinkProblemKind.UnmatchedOverride:
                            var overrideName = BuildOnlyNames.GetMethodName(problem.Other!);
                            ReportError(GetLocation(problem.Other!), $"Elympics couldn't match {overrideName} to the method it overrides, but {markedName} has the same name "
                                + $"and is {_attribute}, so the override might hold code that must not ship in {_build} builds. Mark {overrideName} with {_attribute}. "
                                + "If it does override that method, please report this to Elympics.");
                            break;
                        case LinkProblemKind.MissingImplementation:
                            ReportError(GetLocation(problem.Type), $"Elympics couldn't find how {typeName} implements {markedName}, which is {_attribute}, "
                                + $"so it can't strip the implementation from {_build} builds. Implement the method explicitly, or mark {typeName} with {_attribute}. "
                                + "Please also report this to Elympics.");
                            break;
                        case LinkProblemKind.BaseImplementation:
                            var implementationName = BuildOnlyNames.GetMethodName(problem.Other!);
                            ReportError(GetLocation(problem.Type), $"{typeName} implements {markedName}, which is {_attribute}, with {implementationName}, inherited from a base class. "
                                + $"That one body also runs for the base class and its other subclasses, so it can't be stripped for {typeName} alone, and it would ship in {_build} builds. "
                                + $"Mark {implementationName} with {_attribute}, or implement the method in {typeName}.");
                            break;
                        default:
                            throw new ArgumentOutOfRangeException(nameof(problem), problem.Kind, null);
                    }
                }
            }

            /// <summary>
            /// An explicit implementation whose body only forwards to a base class method (Roslyn emits one when that method is non-virtual and in another assembly,
            /// and <c>void IMarked.Run() =&gt; base.Run();</c> looks the same). Stubbing it hides nothing: the base method still ships.
            /// </summary>
            private void ValidateForwarders()
            {
                foreach (var method in _collection.Targets)
                {
                    if (!method.HasOverrides || FindForwardedMethod(method) is not { } forwarded)
                        continue;
                    if (_marks.TryResolve(forwarded, method) is not { } target || !IsBaseType(target.DeclaringType, method.DeclaringType))
                        continue;
                    if (_marks.GetMethodMark(target).Sides.Has(_side) || FindStrippedInterfaceMethod(method) is not { } interfaceMethod)
                        continue;
                    var targetName = BuildOnlyNames.GetMethodName(target);
                    ReportError(GetLocation(method.DeclaringType), $"{BuildOnlyNames.GetTypeName(method.DeclaringType)} implements {BuildOnlyNames.GetMethodName(interfaceMethod)}, "
                        + $"which is {_attribute}, but this implementation only forwards to {targetName}, inherited from a base class. That method still ships in {_build} builds. "
                        + $"Mark {targetName} with {_attribute}, or implement the method in {BuildOnlyNames.GetTypeName(method.DeclaringType)} itself.");
                }
            }

            private MethodDefinition? FindStrippedInterfaceMethod(MethodDefinition method)
            {
                foreach (var overridden in method.Overrides)
                    if (_marks.TryResolve(overridden, method) is { } definition && definition.DeclaringType.IsInterface && _marks.GetMethodMark(definition).Sides.Has(_side))
                        return definition;
                return null;
            }

            private static MethodReference? FindForwardedMethod(MethodDefinition method)
            {
                var instructions = new List<Instruction>();
                foreach (var instruction in method.Body.Instructions)
                    if (instruction.OpCode.Code != Code.Nop)
                        instructions.Add(instruction);
                var i = 0;
                while (i < instructions.Count && IsLoadArgument(instructions[i].OpCode.Code))
                    i++;
                if (i >= instructions.Count || instructions[i].OpCode.Code != Code.Call || instructions[i].Operand is not MethodReference callee)
                    return null;
                var rest = instructions.Count - i - 1;
                // A Debug build returns through a local: stloc.0, br.s, ldloc.0, ret.
                var isForwarder = (rest == 1 && instructions[i + 1].OpCode.Code == Code.Ret)
                    || (rest == 4
                        && instructions[i + 1].OpCode.Code == Code.Stloc_0
                        && instructions[i + 2].OpCode.Code is Code.Br_S or Code.Br
                        && instructions[i + 3].OpCode.Code == Code.Ldloc_0
                        && instructions[i + 4].OpCode.Code == Code.Ret);
                return isForwarder ? callee : null;
            }

            private static bool IsLoadArgument(Code code) =>
                code is Code.Ldarg_0 or Code.Ldarg_1 or Code.Ldarg_2 or Code.Ldarg_3 or Code.Ldarg_S or Code.Ldarg;

            private bool IsBaseType(TypeDefinition candidate, TypeDefinition type)
            {
                var current = type;
                while (current.BaseType != null && _marks.ResolveMarkCapable(current.BaseType, type) is { } baseType)
                {
                    if (baseType.FullName == candidate.FullName && baseType.Module.Assembly.Name.Name == candidate.Module.Assembly.Name.Name)
                        return true;
                    current = baseType;
                }
                return false;
            }

            private string DescribeSource(TypeDefinition type, BuildOnlySides side)
            {
                if (_marks.GetTypeMark(type).ExplicitSides.Has(side))
                    return "on itself or a containing type";
                return _marks.FindInheritedMarkSource(type, side) is { } source ? "inherited from " + BuildOnlyNames.GetTypeName(source) : "inherited";
            }

            private string DescribeSource(MethodDefinition method, BuildOnlySides side)
            {
                if (_marks.GetMethodMark(method).DirectSides.Has(side))
                    return "on itself or its property or event";
                if (_marks.GetTypeMark(method.DeclaringType).Sides.Has(side))
                    return "through " + BuildOnlyNames.GetTypeName(method.DeclaringType);
                return _marks.FindInheritedMarkSource(method, side) is { } source ? "inherited from " + BuildOnlyNames.GetMethodName(source) : "inherited";
            }

            private void ReportError((string File, int Line) location, string message)
            {
                HasErrors = true;
                _logger.LogError(message, location.File, location.Line);
            }

            private static bool HasAttribute(ICustomAttributeProvider provider, string fullName)
            {
                if (!provider.HasCustomAttributes)
                    return false;
                foreach (var attribute in provider.CustomAttributes)
                    if (attribute.AttributeType.FullName == fullName)
                        return true;
                return false;
            }

            private static (string File, int Line) GetLocation(MethodDefinition method)
            {
                if (method.HasBody && method.DebugInformation is { HasSequencePoints: true } debugInformation)
                    foreach (var point in debugInformation.SequencePoints)
                        if (!point.IsHidden)
                            return (point.Document.Url, point.StartLine);
                return ("", 0);
            }

            private static (string File, int Line) GetLocation(TypeDefinition type)
            {
                foreach (var method in type.Methods)
                    if (GetLocation(method) is { Line: > 0 } location)
                        return location;
                return ("", 0);
            }
        }
    }
}
