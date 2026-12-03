#nullable enable

using Mono.Cecil;

namespace Elympics.Editor.Weaving.BuildOnly
{
    /// <summary>References from a woven module to the Elympics runtime, built by hand so the module needn't reference Elympics directly.</summary>
    internal static class BuildOnlyRuntimeReferences
    {
        private const string RuntimeAssemblyName = "Elympics";

        public static MethodReference CreateReportMethodCall(ModuleDefinition module) =>
            CreateReportMethod(module, nameof(BuildOnlyStubs.ReportStrippedMethodCall));

        public static MethodReference CreateReportTypeUse(ModuleDefinition module) =>
            CreateReportMethod(module, nameof(BuildOnlyStubs.ReportStrippedTypeUse));

        public static MethodReference CreateGetEmptySequence(ModuleDefinition module, TypeReference elementType)
        {
            var stubs = CreateRuntimeType(module, typeof(BuildOnlyStubs).Namespace!, nameof(BuildOnlyStubs));
            var method = new MethodReference(nameof(BuildOnlyStubs.GetEmptySequence), module.TypeSystem.Object, stubs) { HasThis = false };
            method.GenericParameters.Add(new GenericParameter("T", method));
            var instance = new GenericInstanceMethod(method);
            instance.GenericArguments.Add(elementType);
            return instance;
        }

        public static CustomAttribute CreateStrippedMarker(ModuleDefinition module)
        {
            var attributeType = CreateRuntimeType(module, typeof(ElympicsServerBuildOnlyStrippedAttribute).Namespace!, nameof(ElympicsServerBuildOnlyStrippedAttribute));
            var constructor = new MethodReference(".ctor", module.TypeSystem.Void, attributeType) { HasThis = true };
            return new CustomAttribute(constructor);
        }

        private static MethodReference CreateReportMethod(ModuleDefinition module, string name)
        {
            var stubs = CreateRuntimeType(module, typeof(BuildOnlyStubs).Namespace!, nameof(BuildOnlyStubs));
            var method = new MethodReference(name, module.TypeSystem.Void, stubs) { HasThis = false };
            method.Parameters.Add(new ParameterDefinition(new ByReferenceType(module.TypeSystem.Boolean)));
            method.Parameters.Add(new ParameterDefinition(module.TypeSystem.String));
            method.Parameters.Add(new ParameterDefinition(module.TypeSystem.Boolean));
            method.Parameters.Add(new ParameterDefinition(module.TypeSystem.Boolean));
            return method;
        }

        private static TypeReference CreateRuntimeType(ModuleDefinition module, string @namespace, string name) =>
            new(@namespace, name, module, GetRuntimeAssemblyReference(module));

        private static AssemblyNameReference GetRuntimeAssemblyReference(ModuleDefinition module)
        {
            foreach (var reference in module.AssemblyReferences)
                if (reference.Name == RuntimeAssemblyName)
                    return reference;
            var created = new AssemblyNameReference(RuntimeAssemblyName, typeof(BuildOnlyStubs).Assembly.GetName().Version);
            module.AssemblyReferences.Add(created);
            return created;
        }
    }
}
