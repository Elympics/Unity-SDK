#nullable enable

using System;
using System.Collections.Generic;
using Mono.Cecil;
using static Elympics.Editor.Weaving.BuildOnly.BuildOnlyMethodMatcher;

namespace Elympics.Editor.Weaving.BuildOnly
{
    /// <summary>
    /// Resolves which build-only marks apply to types and methods, inheritance included: containing types, base types,
    /// implemented interfaces, overridden methods and implemented interface methods, across assemblies.
    /// The walk stops at assemblies that can't hold marks (<see cref="BuildOnlyAssemblies"/>).
    /// </summary>
    internal sealed class BuildOnlyMarks
    {
        private static readonly string ServerAttributeFullName = typeof(ElympicsServerBuildOnlyAttribute).FullName!;
        private static readonly string ClientAttributeFullName = typeof(ElympicsClientBuildOnlyAttribute).FullName!;

        private readonly Dictionary<TypeDefinition, TypeMark> _typeMarks = new();
        private readonly Dictionary<MethodDefinition, MethodMark> _methodMarks = new();
        private readonly Dictionary<TypeDefinition, InterfaceMap> _interfaceMaps = new();
        private readonly Dictionary<MethodDefinition, List<MethodDefinition>> _linkedMethods = new();
        private readonly HashSet<string> _reportedUnresolved = new(StringComparer.Ordinal);
        private readonly List<UnresolvedReference> _unresolved = new();
        private readonly List<LinkProblem> _linkProblems = new();

        /// <summary>Types the walk needed but couldn't resolve. A mark on them, or on their members, would be missed.</summary>
        public IReadOnlyList<UnresolvedReference> Unresolved => _unresolved;

        /// <summary>Overrides and interface implementations that can't be linked safely; a problem only when its marked method is stripped.
        /// Checking a problem can add problems of referenced assemblies, so iterate it by index.</summary>
        public IReadOnlyList<LinkProblem> LinkProblems => _linkProblems;

        /// <summary>
        /// Whether a build that strips <paramref name="strippedSide"/> has anything to do in <paramref name="module"/>: a mark to apply, or a link problem to report.
        /// A mark declared in another assembly can leave nothing but a link problem here.
        /// </summary>
        public static bool HasAnyActiveMark(ModuleDefinition module, BuildOnlyMarks marks, BuildOnlySides strippedSide)
        {
            foreach (var type in module.GetTypes())
            {
                marks.PrepareType(type);
                if (marks.GetTypeMark(type).Sides.Has(strippedSide))
                    return true;
                foreach (var method in type.Methods)
                    if (marks.GetMethodMark(method).Sides.Has(strippedSide))
                        return true;
            }
            for (var i = 0; i < marks.LinkProblems.Count; i++)
                if (marks.IsActiveLinkProblem(marks.LinkProblems[i], module, strippedSide))
                    return true;
            return false;
        }

        /// <summary>Whether <paramref name="problem"/> must fail a build of <paramref name="module"/> that strips <paramref name="strippedSide"/>.</summary>
        public bool IsActiveLinkProblem(LinkProblem problem, ModuleDefinition module, BuildOnlySides strippedSide) =>
            problem.Type.Module == module
            && GetMethodMark(problem.MarkedMethod).Sides.Has(strippedSide)
            && (problem.Exemption == null || !GetMethodMark(problem.Exemption).Sides.Has(strippedSide))
            && (problem.Kind != LinkProblemKind.MissingImplementation || !GetTypeMark(problem.Type).Sides.Has(strippedSide));

        public static BuildOnlySides GetDirectSides(ICustomAttributeProvider provider)
        {
            if (!provider.HasCustomAttributes)
                return BuildOnlySides.None;
            var sides = BuildOnlySides.None;
            foreach (var attribute in provider.CustomAttributes)
            {
                var name = attribute.AttributeType.FullName;
                if (name == ServerAttributeFullName)
                    sides |= BuildOnlySides.Server;
                else if (name == ClientAttributeFullName)
                    sides |= BuildOnlySides.Client;
            }
            return sides;
        }

        public TypeMark GetTypeMark(TypeDefinition type)
        {
            if (_typeMarks.TryGetValue(type, out var mark))
                return mark;
            _typeMarks[type] = default;

            var explicitSides = GetDirectSides(type);
            if (type.DeclaringType != null)
                explicitSides |= GetTypeMark(type.DeclaringType).Sides;
            var inheritedSides = BuildOnlySides.None;
            if (type.BaseType != null && ResolveMarkCapable(type.BaseType, type) is { } baseType)
                inheritedSides |= GetTypeMark(baseType).Sides;
            foreach (var implementation in type.Interfaces)
                if (ResolveMarkCapable(implementation.InterfaceType, type) is { } interfaceType)
                    inheritedSides |= GetTypeMark(interfaceType).Sides;

            mark = new TypeMark(explicitSides | inheritedSides, explicitSides);
            _typeMarks[type] = mark;
            return mark;
        }

        /// <summary>The nearest base type or interface that passes <paramref name="side"/> on to <paramref name="type"/>, for messages.</summary>
        public TypeDefinition? FindInheritedMarkSource(TypeDefinition type, BuildOnlySides side)
        {
            if (type.BaseType != null && ResolveMarkCapable(type.BaseType, type) is { } baseType && GetTypeMark(baseType).Sides.Has(side))
                return GetTypeMark(baseType).ExplicitSides.Has(side) ? baseType : FindInheritedMarkSource(baseType, side) ?? baseType;
            foreach (var implementation in type.Interfaces)
                if (ResolveMarkCapable(implementation.InterfaceType, type) is { } interfaceType && GetTypeMark(interfaceType).Sides.Has(side))
                    return GetTypeMark(interfaceType).ExplicitSides.Has(side) ? interfaceType : FindInheritedMarkSource(interfaceType, side) ?? interfaceType;
            return null;
        }

        public MethodMark GetMethodMark(MethodDefinition method)
        {
            if (_methodMarks.TryGetValue(method, out var mark))
                return mark;
            _methodMarks[method] = default;

            var directSides = GetDirectSides(method) | GetAccessorOwnerSides(method);
            var inheritedSides = BuildOnlySides.None;
            foreach (var linked in FindLinkedMethods(method))
                inheritedSides |= GetMethodMark(linked).Sides;
            var typeSides = GetTypeMark(method.DeclaringType).Sides;

            mark = new MethodMark(directSides | inheritedSides | typeSides, directSides, directSides | inheritedSides);
            _methodMarks[method] = mark;
            return mark;
        }

        /// <summary>The nearest overridden or implemented method that passes <paramref name="side"/> on to <paramref name="method"/>, for messages.</summary>
        public MethodDefinition? FindInheritedMarkSource(MethodDefinition method, BuildOnlySides side)
        {
            foreach (var linked in FindLinkedMethods(method))
            {
                var mark = GetMethodMark(linked);
                if (mark.Sides.Has(side))
                    return mark.DirectSides.Has(side) ? linked : FindInheritedMarkSource(linked, side) ?? linked;
            }
            return null;
        }

        /// <summary>Computes the interface map of <paramref name="type"/>, which records its <see cref="LinkProblems"/>.</summary>
        public void PrepareType(TypeDefinition type) => _ = GetInterfaceMap(type);

        /// <summary>The methods that <paramref name="method"/> overrides or implements directly (one level).</summary>
        public IReadOnlyList<MethodDefinition> FindLinkedMethods(MethodDefinition method)
        {
            if (_linkedMethods.TryGetValue(method, out var linked))
                return linked;
            linked = new List<MethodDefinition>();
            _linkedMethods[method] = linked;
            foreach (var overridden in method.Overrides)
                if (IsMarkCapable(overridden.DeclaringType) && TryResolve(overridden, method) is { } definition)
                    linked.Add(definition);
            if (method.IsVirtual && !method.IsNewSlot && FindOverriddenMethod(method) is { } baseMethod)
                linked.Add(baseMethod);
            if (GetInterfaceMap(method.DeclaringType).Implementations.TryGetValue(method, out var interfaceMethods))
                linked.AddRange(interfaceMethods);
            return linked;
        }

        private static BuildOnlySides GetAccessorOwnerSides(MethodDefinition method)
        {
            if (method.SemanticsAttributes == MethodSemanticsAttributes.None)
                return BuildOnlySides.None;
            var type = method.DeclaringType;
            foreach (var property in type.Properties)
                if (property.GetMethod == method || property.SetMethod == method || (property.HasOtherMethods && property.OtherMethods.Contains(method)))
                    return GetDirectSides(property);
            foreach (var @event in type.Events)
                if (@event.AddMethod == method || @event.RemoveMethod == method || @event.InvokeMethod == method
                    || (@event.HasOtherMethods && @event.OtherMethods.Contains(method)))
                    return GetDirectSides(@event);
            return BuildOnlySides.None;
        }

        private MethodDefinition? FindOverriddenMethod(MethodDefinition method)
        {
            var signature = GetSignatureKey(method, null);
            List<MethodDefinition>? nearMisses = null;
            foreach (var (baseType, arguments) in EnumerateBaseTypes(method.DeclaringType))
                foreach (var candidate in baseType.Methods)
                {
                    if (candidate.Name != method.Name || !candidate.IsVirtual || candidate.IsStatic)
                        continue;
                    if (GetSignatureKey(candidate, arguments) == signature)
                        return candidate;
                    if (candidate.Parameters.Count == method.Parameters.Count && candidate.GenericParameters.Count == method.GenericParameters.Count)
                        (nearMisses ??= new List<MethodDefinition>()).Add(candidate);
                }
            if (nearMisses != null)
                foreach (var candidate in nearMisses)
                    _linkProblems.Add(new LinkProblem(LinkProblemKind.UnmatchedOverride, method.DeclaringType, candidate, method, method));
            return null;
        }

        private InterfaceMap GetInterfaceMap(TypeDefinition type)
        {
            if (_interfaceMaps.TryGetValue(type, out var map))
                return map;
            map = new InterfaceMap();
            _interfaceMaps[type] = map;
            if (type.IsInterface || !type.HasInterfaces)
                return map;

            foreach (var (interfaceType, interfaceReference) in EnumerateInterfaces(type))
            {
                var arguments = interfaceReference is GenericInstanceType instance ? instance.GenericArguments : null;
                var interfaceKey = GetKey(interfaceReference);
                foreach (var interfaceMethod in interfaceType.Methods)
                {
                    if (interfaceMethod.IsStatic || !interfaceMethod.IsVirtual)
                        continue;
                    var implementation = FindImplementation(type, interfaceKey, interfaceMethod, arguments, out var hasNameMatch, out var reachedExternalBase);
                    if (implementation == null)
                    {
                        if (interfaceMethod.IsAbstract && !type.IsAbstract && (hasNameMatch || !reachedExternalBase))
                            _linkProblems.Add(new LinkProblem(LinkProblemKind.MissingImplementation, type, interfaceMethod, null, null));
                        continue;
                    }
                    if (implementation.DeclaringType == type)
                    {
                        if (!map.Implementations.TryGetValue(implementation, out var implemented))
                            map.Implementations[implementation] = implemented = new List<MethodDefinition>();
                        implemented.Add(interfaceMethod);
                    }
                    else
                        _linkProblems.Add(new LinkProblem(LinkProblemKind.BaseImplementation, type, interfaceMethod, implementation, implementation));
                }
            }
            return map;
        }

        private IEnumerable<(TypeDefinition Type, TypeReference Reference)> EnumerateInterfaces(TypeDefinition type)
        {
            var seen = new HashSet<string>(StringComparer.Ordinal);
            var pending = new Stack<(TypeReference Reference, IList<TypeReference>? Arguments)>();
            for (var i = type.Interfaces.Count - 1; i >= 0; i--)
                pending.Push((type.Interfaces[i].InterfaceType, null));
            while (pending.Count > 0)
            {
                var (reference, arguments) = pending.Pop();
                var substituted = Substitute(reference, arguments);
                if (!seen.Add(GetKey(substituted)) || ResolveMarkCapable(substituted, type) is not { } definition)
                    continue;
                yield return (definition, substituted);
                var nestedArguments = substituted is GenericInstanceType instance ? instance.GenericArguments : null;
                foreach (var nested in definition.Interfaces)
                    pending.Push((nested.InterfaceType, nestedArguments));
            }
        }

        private MethodDefinition? FindImplementation(TypeDefinition type, string interfaceKey, MethodDefinition interfaceMethod, IList<TypeReference>? interfaceArguments,
            out bool hasNameMatch, out bool reachedExternalBase)
        {
            var signature = GetSignatureKey(interfaceMethod, interfaceArguments);
            hasNameMatch = false;
            reachedExternalBase = true;
            TypeDefinition? last = null;
            foreach (var (level, arguments) in EnumerateSelfAndBaseTypes(type))
            {
                last = level;
                foreach (var candidate in level.Methods)
                    foreach (var overridden in candidate.Overrides)
                        if (overridden.Name == interfaceMethod.Name
                            && GetKey(Substitute(overridden.DeclaringType, arguments)) == interfaceKey
                            && TryResolve(overridden, candidate) is { } resolved && IsSameMethod(resolved, interfaceMethod))
                            return candidate;
                foreach (var candidate in level.Methods)
                {
                    if (candidate.Name != interfaceMethod.Name || candidate.IsStatic || !candidate.IsPublic)
                        continue;
                    if (GetSignatureKey(candidate, arguments) == signature)
                        return candidate;
                    hasNameMatch = true;
                }
            }
            if (last?.BaseType == null || last.BaseType.FullName is "System.Object" or "System.ValueType")
                reachedExternalBase = false;
            return null;
        }

        private IEnumerable<(TypeDefinition Type, IList<TypeReference>? Arguments)> EnumerateSelfAndBaseTypes(TypeDefinition type)
        {
            yield return (type, null);
            foreach (var level in EnumerateBaseTypes(type))
                yield return level;
        }

        /// <summary>Base types with their generic arguments expressed in the context of <paramref name="type"/>, up to the first one that can't hold marks.</summary>
        private IEnumerable<(TypeDefinition Type, IList<TypeReference>? Arguments)> EnumerateBaseTypes(TypeDefinition type)
        {
            var current = type;
            IList<TypeReference>? arguments = null;
            while (current.BaseType != null)
            {
                var substituted = Substitute(current.BaseType, arguments);
                if (ResolveMarkCapable(substituted, type) is not { } definition)
                    yield break;
                arguments = substituted is GenericInstanceType instance ? instance.GenericArguments : null;
                yield return (definition, arguments);
                current = definition;
            }
        }

        public TypeDefinition? ResolveMarkCapable(TypeReference reference, TypeDefinition context)
        {
            if (!IsMarkCapable(reference))
                return null;
            TypeDefinition? definition;
            try
            {
                definition = reference.Resolve();
            }
            catch (Exception)
            {
                definition = null;
            }
            if (definition == null)
                ReportUnresolved(reference.FullName, BuildOnlyAssemblies.GetAssemblyName(reference), context);
            return definition;
        }

        public MethodDefinition? TryResolve(MethodReference reference, MethodDefinition context)
        {
            MethodDefinition? definition;
            try
            {
                definition = reference.Resolve();
            }
            catch (Exception)
            {
                definition = null;
            }
            if (definition == null)
                ReportUnresolved(reference.FullName, BuildOnlyAssemblies.GetAssemblyName(reference.DeclaringType), context.DeclaringType);
            return definition;
        }

        private static bool IsMarkCapable(TypeReference reference) => BuildOnlyAssemblies.IsMarkCapable(reference);

        private void ReportUnresolved(string name, string assembly, TypeDefinition context)
        {
            if (_reportedUnresolved.Add(name))
                _unresolved.Add(new UnresolvedReference(name, assembly, context));
        }

        private sealed class InterfaceMap
        {
            public readonly Dictionary<MethodDefinition, List<MethodDefinition>> Implementations = new();
        }
    }

    internal readonly struct TypeMark
    {
        /// <summary>Every mark that applies, inherited ones included.</summary>
        public readonly BuildOnlySides Sides;
        /// <summary>Marks on the type itself or on a containing type.</summary>
        public readonly BuildOnlySides ExplicitSides;

        public TypeMark(BuildOnlySides sides, BuildOnlySides explicitSides) => (Sides, ExplicitSides) = (sides, explicitSides);
    }

    internal readonly struct MethodMark
    {
        /// <summary>Every mark that applies: the method's own, inherited from overridden or implemented methods, and its type's.</summary>
        public readonly BuildOnlySides Sides;
        /// <summary>Marks on the method itself, or on its property or event.</summary>
        public readonly BuildOnlySides DirectSides;
        /// <summary><see cref="DirectSides"/> plus marks inherited from overridden or implemented methods, without type marks.</summary>
        public readonly BuildOnlySides MethodSides;

        public MethodMark(BuildOnlySides sides, BuildOnlySides directSides, BuildOnlySides methodSides) =>
            (Sides, DirectSides, MethodSides) = (sides, directSides, methodSides);
    }

    internal readonly struct UnresolvedReference
    {
        public readonly string Name;
        public readonly string Assembly;
        public readonly TypeDefinition Context;

        public UnresolvedReference(string name, string assembly, TypeDefinition context) => (Name, Assembly, Context) = (name, assembly, context);
    }

    internal enum LinkProblemKind
    {
        /// <summary>An override whose base method has the same name and arity but no matching signature: the matcher may have failed.</summary>
        UnmatchedOverride,
        /// <summary>A non-abstract type with no implementation found for an interface method.</summary>
        MissingImplementation,
        /// <summary>An interface method implemented by a base class method, whose one body also serves types that aren't stripped.</summary>
        BaseImplementation,
    }

    internal readonly struct LinkProblem
    {
        public readonly LinkProblemKind Kind;
        public readonly TypeDefinition Type;
        /// <summary>The problem matters only when this method's marks include the stripped side.</summary>
        public readonly MethodDefinition MarkedMethod;
        public readonly MethodDefinition? Other;
        /// <summary>No problem when this method's marks include the stripped side too.</summary>
        public readonly MethodDefinition? Exemption;

        public LinkProblem(LinkProblemKind kind, TypeDefinition type, MethodDefinition markedMethod, MethodDefinition? other, MethodDefinition? exemption) =>
            (Kind, Type, MarkedMethod, Other, Exemption) = (kind, type, markedMethod, other, exemption);
    }
}
