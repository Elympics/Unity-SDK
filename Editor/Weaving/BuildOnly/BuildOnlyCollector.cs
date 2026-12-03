#nullable enable

using System;
using System.Collections.Generic;
using Mono.Cecil;
using Mono.Cecil.Cil;

namespace Elympics.Editor.Weaving.BuildOnly
{
    internal enum StubKind
    {
        /// <summary>Marked directly, or through an overridden or implemented method. Logs on its first call.</summary>
        MarkedMethod,
        /// <summary>A member of a stripped type. Silent.</summary>
        TypeMember,
        /// <summary>A constructor or static constructor of a stripped type. Logs on the first use of the type.</summary>
        TypeConstructor,
        /// <summary>A compiler-generated helper (lambda, local function, state machine) reached from another target. Silent.</summary>
        Generated,
    }

    internal sealed class BuildOnlyCollection
    {
        private readonly Dictionary<MethodDefinition, StubKind> _kinds = new();

        public BuildOnlyCollection(BuildOnlySides strippedSide) => StrippedSide = strippedSide;

        public BuildOnlySides StrippedSide { get; }
        /// <summary>Methods to stub, in collection order.</summary>
        public List<MethodDefinition> Targets { get; } = new();
        /// <summary>Stripped types, not compiler-generated and not nested in another stripped type.</summary>
        public List<TypeDefinition> StrippedTypes { get; } = new();
        /// <summary>Stripped types (nested ones included) whose mark comes only from a base type or an interface.</summary>
        public List<TypeDefinition> InheritedTypes { get; } = new();
        /// <summary>Stripped methods outside stripped types (compiler-generated helpers excluded).</summary>
        public List<MethodDefinition> StrippedMembers { get; } = new();
        /// <summary>Stripped methods outside stripped types whose mark comes only from an overridden or implemented method.</summary>
        public List<MethodDefinition> InheritedMembers { get; } = new();
        /// <summary>extern methods that would be stripped but have no IL body, so they are kept.</summary>
        public List<MethodDefinition> KeptExterns { get; } = new();
        /// <summary>Stripped types without a static constructor; the stripper adds a logging one.</summary>
        public List<TypeDefinition> TypesWithoutStaticConstructor { get; } = new();

        public StubKind GetKind(MethodDefinition method) => _kinds[method];

        public bool Contains(MethodDefinition method) => _kinds.ContainsKey(method);

        public void Add(MethodDefinition method, StubKind kind)
        {
            if (_kinds.ContainsKey(method))
                return;
            _kinds[method] = kind;
            Targets.Add(method);
        }
    }

    internal static class BuildOnlyCollector
    {
        private const string CompilerGeneratedAttributeFullName = "System.Runtime.CompilerServices.CompilerGeneratedAttribute";

        private static readonly HashSet<string> StateMachineAttributeFullNames = new(StringComparer.Ordinal)
        {
            "System.Runtime.CompilerServices.AsyncStateMachineAttribute",
            "System.Runtime.CompilerServices.IteratorStateMachineAttribute",
            "System.Runtime.CompilerServices.AsyncIteratorStateMachineAttribute",
        };

        public static BuildOnlyCollection Collect(ModuleDefinition module, BuildOnlyMarks marks, BuildOnlySides strippedSide)
        {
            var collection = new BuildOnlyCollection(strippedSide);
            foreach (var type in module.GetTypes())
            {
                marks.PrepareType(type);
                var typeMark = marks.GetTypeMark(type);
                var typeStripped = typeMark.Sides.Has(strippedSide);
                var generatedType = IsCompilerGenerated(type);
                if (typeStripped && !generatedType)
                {
                    if (type.DeclaringType == null || !marks.GetTypeMark(type.DeclaringType).Sides.Has(strippedSide))
                        collection.StrippedTypes.Add(type);
                    if (!typeMark.ExplicitSides.Has(strippedSide))
                        collection.InheritedTypes.Add(type);
                    if (CanHaveStaticConstructor(type) && !HasStaticConstructor(type))
                        collection.TypesWithoutStaticConstructor.Add(type);
                }

                foreach (var method in type.Methods)
                {
                    var mark = marks.GetMethodMark(method);
                    if (!mark.Sides.Has(strippedSide))
                        continue;
                    if (!method.HasBody)
                    {
                        if (method.IsPInvokeImpl || method.IsInternalCall)
                            collection.KeptExterns.Add(method);
                        continue;
                    }
                    if (typeStripped)
                    {
                        var kind = generatedType ? StubKind.TypeMember
                            : method.IsConstructor ? StubKind.TypeConstructor
                            : mark.MethodSides.Has(strippedSide) ? StubKind.MarkedMethod
                            : StubKind.TypeMember;
                        collection.Add(method, kind);
                        continue;
                    }
                    collection.Add(method, StubKind.MarkedMethod);
                    if (!generatedType)
                    {
                        collection.StrippedMembers.Add(method);
                        if (!mark.DirectSides.Has(strippedSide))
                            collection.InheritedMembers.Add(method);
                    }
                }
            }

            var pending = new Queue<(MethodDefinition Method, string RootName)>();
            foreach (var target in collection.Targets)
                pending.Enqueue((target, target.Name));
            while (pending.Count > 0)
            {
                var (method, rootName) = pending.Dequeue();
                foreach (var reached in FindGeneratedMethods(method, rootName))
                    if (!collection.Contains(reached))
                    {
                        collection.Add(reached, StubKind.Generated);
                        pending.Enqueue((reached, rootName));
                    }
            }
            return collection;
        }

        public static bool IsCompilerGenerated(TypeDefinition type)
        {
            if (type.Name.StartsWith("<", StringComparison.Ordinal))
                return true;
            if (!type.HasCustomAttributes)
                return false;
            foreach (var attribute in type.CustomAttributes)
                if (attribute.AttributeType.FullName == CompilerGeneratedAttributeFullName)
                    return true;
            return false;
        }

        public static bool CanHaveStaticConstructor(TypeDefinition type) =>
            !type.IsInterface && !type.IsEnum && type.BaseType?.FullName != "System.MulticastDelegate";

        private static bool HasStaticConstructor(TypeDefinition type)
        {
            foreach (var method in type.Methods)
                if (method.IsConstructor && method.IsStatic)
                    return true;
            return false;
        }

        /// <summary>
        /// Lambdas, local functions and state machine methods that belong to <paramref name="method"/>: methods named after the same root member
        /// (<c>&lt;Root&gt;b__…</c>, <c>&lt;Root&gt;g__…</c>) on its owner type or on compiler-generated types nested in it, plus the methods of its state machine.
        /// Constructors are never followed: <c>&lt;&gt;c..cctor</c> builds the lambda cache shared by the whole owner type.
        /// </summary>
        private static IEnumerable<MethodDefinition> FindGeneratedMethods(MethodDefinition method, string rootName)
        {
            var owner = GetOwnerType(method.DeclaringType);
            if (method.HasCustomAttributes)
                foreach (var attribute in method.CustomAttributes)
                    if (StateMachineAttributeFullNames.Contains(attribute.AttributeType.FullName)
                        && attribute.ConstructorArguments.Count == 1
                        && attribute.ConstructorArguments[0].Value is TypeReference stateMachineReference
                        && stateMachineReference.Resolve() is { } stateMachine
                        && stateMachine.Module == method.Module)
                        foreach (var stateMachineMethod in stateMachine.Methods)
                            if (!stateMachineMethod.IsConstructor && stateMachineMethod.HasBody)
                                yield return stateMachineMethod;

            if (!method.HasBody)
                yield break;
            var prefix = "<" + rootName + ">";
            foreach (var instruction in method.Body.Instructions)
            {
                if (instruction.Operand is not MethodReference reference || !IsMethodReferenceOpCode(instruction.OpCode))
                    continue;
                if (BuildOnlyAssemblies.GetAssemblyName(reference.DeclaringType) != method.Module.Assembly.Name.Name)
                    continue;
                var callee = reference.Resolve();
                if (callee == null || callee.IsConstructor || callee.Module != method.Module)
                    continue;
                if (!callee.Name.StartsWith(prefix, StringComparison.Ordinal)
                    || (!callee.Name.Contains(">b__") && !callee.Name.Contains(">g__")))
                    continue;
                if (GetOwnerType(callee.DeclaringType) == owner)
                    yield return callee;
            }
        }

        private static bool IsMethodReferenceOpCode(OpCode opCode) =>
            opCode.Code is Code.Call or Code.Callvirt or Code.Newobj or Code.Ldftn or Code.Ldvirtftn;

        private static TypeDefinition GetOwnerType(TypeDefinition type)
        {
            while (type.DeclaringType != null && IsCompilerGenerated(type))
                type = type.DeclaringType;
            return type;
        }
    }
}
