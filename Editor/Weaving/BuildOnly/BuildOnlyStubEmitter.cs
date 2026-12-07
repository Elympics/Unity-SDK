#nullable enable

using System;
using System.Collections.Generic;
using Mono.Cecil;
using Mono.Cecil.Cil;

namespace Elympics.Editor.Weaving.BuildOnly
{
    /// <summary>Replaces method bodies with stubs that do nothing and return <c>default</c>, logging where <see cref="StubKind"/> says so.</summary>
    internal sealed class BuildOnlyStubEmitter
    {
        internal const string ReportedFlagPrefix = "<ElympicsStubReported>k__";
        private const string TaskFullName = "System.Threading.Tasks.Task";
        private static readonly string StubsTypeFullName = typeof(BuildOnlyStubs).FullName!;

        private readonly ModuleDefinition _module;
        private readonly bool _serverSide;
        private readonly bool _asError;
        private readonly MethodReference _reportMethodCall;
        private readonly MethodReference _reportTypeUse;
        private readonly Dictionary<TypeDefinition, FieldReference> _typeFlags = new();
        private readonly Dictionary<TypeDefinition, int> _flagCounts = new();

        public BuildOnlyStubEmitter(ModuleDefinition module, BuildOnlySides strippedSide, bool asError)
        {
            _module = module;
            _serverSide = strippedSide == BuildOnlySides.Server;
            _asError = asError;
            _reportMethodCall = BuildOnlyRuntimeReferences.CreateReportMethodCall(module);
            _reportTypeUse = BuildOnlyRuntimeReferences.CreateReportTypeUse(module);
        }

        /// <summary>Whether <see cref="Stub"/> can keep a base or <c>this</c> constructor call; struct constructors need none.</summary>
        public static bool HasBaseConstructorCall(MethodDefinition constructor) =>
            constructor.DeclaringType.IsValueType || FindBaseConstructorCall(constructor.DeclaringType, constructor.Body.Instructions) >= 0;

        /// <summary>
        /// Whether the body of <paramref name="method"/> holds only what <see cref="Stub"/> or <see cref="AddStaticConstructor"/> emits: a kept base or <c>this</c>
        /// constructor call, a report call, defaults and <c>ret</c>. The post-build scan uses it to catch bodies that weren't stubbed.
        /// </summary>
        public static bool IsStubShaped(MethodDefinition method)
        {
            if (!method.HasBody || method.Body.HasExceptionHandlers)
                return false;
            var instructions = method.Body.Instructions;
            if (instructions.Count == 0 || instructions[^1].OpCode.Code != Code.Ret)
                return false;
            var constructorCalls = 0;
            for (var i = 0; i < instructions.Count; i++)
            {
                var instruction = instructions[i];
                var allowed = instruction.OpCode.Code switch
                {
                    Code.Ldarg_0 or Code.Ldarg_1 or Code.Ldarg_2 or Code.Ldarg_3 or Code.Ldarg_S or Code.Ldarg
                        or Code.Ldloc_0 or Code.Ldloc_1 or Code.Ldloc_2 or Code.Ldloc_3 or Code.Ldloc_S or Code.Ldloc or Code.Ldloca_S or Code.Ldloca
                        or Code.Ldnull or Code.Ldc_I4_0 or Code.Conv_I8 or Code.Conv_I or Code.Conv_U or Code.Initobj or Code.Ret => true,
                    Code.Ldc_R4 => instruction.Operand is 0f,
                    Code.Ldc_R8 => instruction.Operand is 0d,
                    Code.Ldc_I4_1 => IsReportArgument(instructions, i),
                    Code.Ldsflda => instruction.Operand is FieldReference field && field.Name.StartsWith(ReportedFlagPrefix, StringComparison.Ordinal),
                    Code.Ldstr => i > 0 && instructions[i - 1].OpCode.Code == Code.Ldsflda,
                    Code.Call => instruction.Operand is MethodReference callee && IsStubCall(method, callee, ref constructorCalls),
                    Code.Castclass => i > 0 && instructions[i - 1].Operand is MethodReference previous && IsGetEmptySequenceCall(previous),
                    _ => false,
                };
                if (!allowed)
                    return false;
            }
            return true;
        }

        private static bool IsReportArgument(IList<Instruction> instructions, int index)
        {
            for (var k = index + 1; k < instructions.Count && k <= index + 2; k++)
            {
                var code = instructions[k].OpCode.Code;
                if (code == Code.Call)
                    return instructions[k].Operand is MethodReference callee && IsReportCall(callee);
                if (code is not (Code.Ldc_I4_0 or Code.Ldc_I4_1))
                    return false;
            }
            return false;
        }

        private static bool IsStubCall(MethodDefinition method, MethodReference callee, ref int constructorCalls)
        {
            if (IsReportCall(callee) || IsGetEmptySequenceCall(callee))
                return true;
            if (callee.DeclaringType.FullName == TaskFullName)
                return callee.Name is "get_CompletedTask" or "FromResult";
            if (callee.Name != ".ctor" || !method.IsConstructor || method.IsStatic || constructorCalls++ > 0)
                return false;
            var calleeTypeName = callee.DeclaringType.GetElementType().FullName;
            return calleeTypeName == method.DeclaringType.FullName || calleeTypeName == method.DeclaringType.BaseType?.GetElementType().FullName;
        }

        private static bool IsReportCall(MethodReference callee) =>
            callee.DeclaringType.FullName == StubsTypeFullName
            && callee.Name is nameof(BuildOnlyStubs.ReportStrippedMethodCall) or nameof(BuildOnlyStubs.ReportStrippedTypeUse);

        private static bool IsGetEmptySequenceCall(MethodReference callee) =>
            callee.DeclaringType.FullName == StubsTypeFullName && callee.Name == nameof(BuildOnlyStubs.GetEmptySequence);

        public void Stub(MethodDefinition method, StubKind kind)
        {
            var original = new List<Instruction>(method.Body.Instructions);
            ClearBody(method);
            var il = method.Body.GetILProcessor();

            if (method.IsConstructor && !method.IsStatic)
                EmitBaseConstructorCall(method, original, il);

            if (kind == StubKind.MarkedMethod)
                EmitReport(il, _reportMethodCall, CreateFlag(method.DeclaringType), BuildOnlyNames.GetMethodName(method));
            else if (kind == StubKind.TypeConstructor)
                EmitReport(il, _reportTypeUse, GetTypeFlag(method.DeclaringType), BuildOnlyNames.GetTypeName(method.DeclaringType));

            if (!method.IsConstructor)
            {
                foreach (var parameter in method.Parameters)
                    if (parameter.IsOut && StripModifiers(parameter.ParameterType) is ByReferenceType byReference)
                    {
                        EmitLoadArgument(il, method, parameter);
                        il.Emit(OpCodes.Initobj, StripModifiers(byReference.ElementType));
                    }
                EmitDefault(il, method, method.ReturnType);
            }
            il.Emit(OpCodes.Ret);
        }

        public MethodDefinition AddStaticConstructor(TypeDefinition type)
        {
            var staticConstructor = new MethodDefinition(".cctor",
                MethodAttributes.Private | MethodAttributes.HideBySig | MethodAttributes.SpecialName | MethodAttributes.RTSpecialName | MethodAttributes.Static,
                _module.TypeSystem.Void);
            staticConstructor.Body.GetILProcessor().Emit(OpCodes.Ret);
            type.Methods.Add(staticConstructor);
            return staticConstructor;
        }

        private static void ClearBody(MethodDefinition method)
        {
            var body = method.Body;
            body.Instructions.Clear();
            body.ExceptionHandlers.Clear();
            body.Variables.Clear();
            if (method.HasCustomDebugInformations)
                method.CustomDebugInformations.Clear();
            var debugInformation = method.DebugInformation;
            debugInformation.SequencePoints.Clear();
            debugInformation.Scope = null;
            if (debugInformation.HasCustomDebugInformations)
                debugInformation.CustomDebugInformations.Clear();
        }

        private static int FindBaseConstructorCall(TypeDefinition type, IList<Instruction> instructions)
        {
            var baseTypeName = type.BaseType?.GetElementType().FullName;
            for (var i = 0; i < instructions.Count; i++)
            {
                if (instructions[i].OpCode.Code != Code.Call || instructions[i].Operand is not MethodReference { Name: ".ctor" } callee)
                    continue;
                var calleeTypeName = callee.DeclaringType.GetElementType().FullName;
                if (calleeTypeName == type.FullName || calleeTypeName == baseTypeName)
                    return i;
            }
            return -1;
        }

        private void EmitBaseConstructorCall(MethodDefinition constructor, IList<Instruction> original, ILProcessor il)
        {
            var type = constructor.DeclaringType;
            il.Emit(OpCodes.Ldarg_0);
            if (type.IsValueType)
            {
                il.Emit(OpCodes.Initobj, GetSelfReference(type));
                return;
            }

            var callIndex = FindBaseConstructorCall(type, original);
            if (callIndex < 0)
                throw new InvalidOperationException($"{BuildOnlyNames.GetMethodName(constructor)} has no base or this constructor call to keep.");
            var callee = (MethodReference)original[callIndex].Operand;
            var argumentCount = callee.Parameters.Count;
            if (AreArgumentLoadsOnly(original, callIndex, argumentCount))
                for (var k = callIndex - argumentCount; k < callIndex; k++)
                    il.Append(original[k].Operand is ParameterDefinition parameter ? il.Create(original[k].OpCode, parameter) : il.Create(original[k].OpCode));
            else
            {
                var typeArguments = callee.DeclaringType is GenericInstanceType instance ? instance.GenericArguments : null;
                foreach (var parameter in callee.Parameters)
                    EmitArgumentDefault(il, constructor, BuildOnlyMethodMatcher.Substitute(parameter.ParameterType, typeArguments));
            }
            il.Emit(OpCodes.Call, callee);
        }

        /// <summary>Whether the call at <paramref name="callIndex"/> gets <c>this</c> and then only its constructor's own arguments, unchanged.</summary>
        private static bool AreArgumentLoadsOnly(IList<Instruction> instructions, int callIndex, int argumentCount)
        {
            var thisIndex = callIndex - argumentCount - 1;
            if (thisIndex < 0 || instructions[thisIndex].OpCode.Code != Code.Ldarg_0)
                return false;
            for (var k = thisIndex + 1; k < callIndex; k++)
            {
                var instruction = instructions[k];
                var isArgumentLoad = instruction.OpCode.Code switch
                {
                    Code.Ldarg_1 or Code.Ldarg_2 or Code.Ldarg_3 => true,
                    Code.Ldarg_S or Code.Ldarg => instruction.Operand is ParameterDefinition { Index: >= 0 },
                    _ => false,
                };
                if (!isArgumentLoad)
                    return false;
            }
            return true;
        }

        private void EmitReport(ILProcessor il, MethodReference report, FieldReference flag, string name)
        {
            il.Emit(OpCodes.Ldsflda, flag);
            il.Emit(OpCodes.Ldstr, name);
            il.Emit(_serverSide ? OpCodes.Ldc_I4_1 : OpCodes.Ldc_I4_0);
            il.Emit(_asError ? OpCodes.Ldc_I4_1 : OpCodes.Ldc_I4_0);
            il.Emit(OpCodes.Call, report);
        }

        private FieldReference GetTypeFlag(TypeDefinition type)
        {
            if (!_typeFlags.TryGetValue(type, out var flag))
                _typeFlags[type] = flag = CreateFlag(type);
            return flag;
        }

        private FieldReference CreateFlag(TypeDefinition type)
        {
            _ = _flagCounts.TryGetValue(type, out var count);
            _flagCounts[type] = count + 1;
            var field = new FieldDefinition(ReportedFlagPrefix + count, FieldAttributes.Private | FieldAttributes.Static, _module.TypeSystem.Boolean);
            type.Fields.Add(field);
            return type.HasGenericParameters ? new FieldReference(field.Name, field.FieldType, GetSelfReference(type)) : field;
        }

        private void EmitArgumentDefault(ILProcessor il, MethodDefinition method, TypeReference type)
        {
            if (StripModifiers(type) is ByReferenceType byReference)
            {
                var local = AddLocal(method, StripModifiers(byReference.ElementType));
                EmitLoadLocalAddress(il, local);
                return;
            }
            EmitDefault(il, method, type);
        }

        private void EmitDefault(ILProcessor il, MethodDefinition method, TypeReference type)
        {
            type = StripModifiers(type);
            if (type.MetadataType == MetadataType.Void)
                return;
            if (TryGetSequenceElementType(type) is { } elementType)
            {
                il.Emit(OpCodes.Call, BuildOnlyRuntimeReferences.CreateGetEmptySequence(_module, elementType));
                il.Emit(OpCodes.Castclass, type);
                return;
            }
            if (type.FullName == "System.Threading.Tasks.Task")
            {
                il.Emit(OpCodes.Call, new MethodReference("get_CompletedTask", type, type) { HasThis = false });
                return;
            }
            if (type is GenericInstanceType instance && instance.GenericArguments.Count == 1 && instance.ElementType.FullName == "System.Threading.Tasks.Task`1")
            {
                EmitDefault(il, method, instance.GenericArguments[0]);
                il.Emit(OpCodes.Call, CreateFromResult(instance));
                return;
            }
            var metadataType = type.MetadataType;
            if (metadataType == MetadataType.Single)
            {
                il.Emit(OpCodes.Ldc_R4, 0f);
                return;
            }
            if (metadataType == MetadataType.Double)
            {
                il.Emit(OpCodes.Ldc_R8, 0d);
                return;
            }
            if (metadataType is MetadataType.Boolean or MetadataType.Char or MetadataType.SByte or MetadataType.Byte or MetadataType.Int16 or MetadataType.UInt16
                or MetadataType.Int32 or MetadataType.UInt32 or MetadataType.Int64 or MetadataType.UInt64 or MetadataType.IntPtr or MetadataType.UIntPtr
                or MetadataType.Pointer or MetadataType.FunctionPointer)
            {
                il.Emit(OpCodes.Ldc_I4_0);
                if (metadataType is MetadataType.Int64 or MetadataType.UInt64)
                    il.Emit(OpCodes.Conv_I8);
                else if (metadataType == MetadataType.IntPtr)
                    il.Emit(OpCodes.Conv_I);
                else if (metadataType is MetadataType.UIntPtr or MetadataType.Pointer or MetadataType.FunctionPointer)
                    il.Emit(OpCodes.Conv_U);
                return;
            }
            if (type.IsGenericParameter || IsValueType(type))
            {
                var local = AddLocal(method, type);
                EmitLoadLocalAddress(il, local);
                il.Emit(OpCodes.Initobj, type);
                EmitLoadLocal(il, local);
                return;
            }
            il.Emit(OpCodes.Ldnull);
        }

        /// <summary>The element type if <paramref name="type"/> is an iterator return type (<c>object</c> for the non-generic ones), otherwise <c>null</c>.</summary>
        private TypeReference? TryGetSequenceElementType(TypeReference type)
        {
            if (type.FullName is "System.Collections.IEnumerator" or "System.Collections.IEnumerable")
                return _module.TypeSystem.Object;
            if (type is GenericInstanceType { GenericArguments: { Count: 1 } arguments } instance && instance.ElementType.FullName is
                    "System.Collections.Generic.IEnumerator`1" or "System.Collections.Generic.IEnumerable`1"
                    or "System.Collections.Generic.IAsyncEnumerator`1" or "System.Collections.Generic.IAsyncEnumerable`1")
                return arguments[0];
            return null;
        }

        private MethodReference CreateFromResult(GenericInstanceType taskOfResult)
        {
            var task = new TypeReference("System.Threading.Tasks", "Task", _module, taskOfResult.ElementType.Scope);
            var fromResult = new MethodReference("FromResult", _module.TypeSystem.Void, task) { HasThis = false };
            var resultParameter = new GenericParameter("TResult", fromResult);
            fromResult.GenericParameters.Add(resultParameter);
            var openReturnType = new GenericInstanceType(taskOfResult.ElementType);
            openReturnType.GenericArguments.Add(resultParameter);
            fromResult.ReturnType = openReturnType;
            fromResult.Parameters.Add(new ParameterDefinition(resultParameter));
            var instance = new GenericInstanceMethod(fromResult);
            instance.GenericArguments.Add(taskOfResult.GenericArguments[0]);
            return instance;
        }

        private static bool IsValueType(TypeReference type)
        {
            if (type is GenericInstanceType instance)
                return IsValueType(instance.ElementType);
            if (type.IsValueType)
                return true;
            if (type is TypeSpecification)
                return false;
            try
            {
                return type.Resolve()?.IsValueType ?? false;
            }
            catch (AssemblyResolutionException)
            {
                return false;
            }
        }

        private static VariableDefinition AddLocal(MethodDefinition method, TypeReference type)
        {
            var local = new VariableDefinition(type);
            method.Body.Variables.Add(local);
            method.Body.InitLocals = true;
            return local;
        }

        private static void EmitLoadLocalAddress(ILProcessor il, VariableDefinition local)
        {
            if (local.Index <= byte.MaxValue)
                il.Emit(OpCodes.Ldloca_S, local);
            else
                il.Emit(OpCodes.Ldloca, local);
        }

        private static void EmitLoadLocal(ILProcessor il, VariableDefinition local)
        {
            switch (local.Index)
            {
                case 0:
                    il.Emit(OpCodes.Ldloc_0);
                    return;
                case 1:
                    il.Emit(OpCodes.Ldloc_1);
                    return;
                case 2:
                    il.Emit(OpCodes.Ldloc_2);
                    return;
                case 3:
                    il.Emit(OpCodes.Ldloc_3);
                    return;
                default:
                    il.Emit(local.Index <= byte.MaxValue ? OpCodes.Ldloc_S : OpCodes.Ldloc, local);
                    return;
            }
        }

        private static void EmitLoadArgument(ILProcessor il, MethodDefinition method, ParameterDefinition parameter)
        {
            var index = parameter.Index + (method.HasThis ? 1 : 0);
            switch (index)
            {
                case 0:
                    il.Emit(OpCodes.Ldarg_0);
                    return;
                case 1:
                    il.Emit(OpCodes.Ldarg_1);
                    return;
                case 2:
                    il.Emit(OpCodes.Ldarg_2);
                    return;
                case 3:
                    il.Emit(OpCodes.Ldarg_3);
                    return;
                default:
                    il.Emit(index <= byte.MaxValue ? OpCodes.Ldarg_S : OpCodes.Ldarg, parameter);
                    return;
            }
        }

        internal static TypeReference StripModifiers(TypeReference type)
        {
            while (type is IModifierType modifier)
                type = modifier.ElementType;
            return type;
        }

        private static TypeReference GetSelfReference(TypeDefinition type)
        {
            if (!type.HasGenericParameters)
                return type;
            var instance = new GenericInstanceType(type);
            foreach (var parameter in type.GenericParameters)
                instance.GenericArguments.Add(parameter);
            return instance;
        }
    }
}
