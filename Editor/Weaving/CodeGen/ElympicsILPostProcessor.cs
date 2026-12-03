#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Elympics.Editor.Weaving.Components;
using Elympics.Editor.Weaving.Components.Elympics;
using Elympics.Weaving;
using JetBrains.Annotations;
using Mono.Cecil;
using Unity.CompilationPipeline.Common.Diagnostics;
using Unity.CompilationPipeline.Common.ILPostProcessing;

namespace Elympics.Editor.CodeGen
{
    [UsedImplicitly]
    internal class ElympicsILPostProcessor : ILPostProcessor
    {
        private const string ElympicsAssemblyName = "Elympics";

        public override ILPostProcessor GetInstance() => new ElympicsILPostProcessor();

        public override bool WillProcess(ICompiledAssembly compiledAssembly) =>
            compiledAssembly.References.Any(r => Path.GetFileNameWithoutExtension(r) == ElympicsAssemblyName);

        public override ILPostProcessResult Process(ICompiledAssembly compiledAssembly)
        {
            var diagnostics = new List<DiagnosticMessage>();
            var diagnosticsLogger = new DiagnosticsLogger(diagnostics, $"[Elympics Weaver] Error processing {compiledAssembly.Name}: ");
            try
            {
                using var resolver = new ILPostProcessorAssemblyResolver(compiledAssembly);
                var assemblyDefinition = CompiledAssemblyIO.ReadAssembly(compiledAssembly, resolver);

                if (IsAlreadyProcessed(assemblyDefinition) || !HasAnyRpcMethods(assemblyDefinition))
                    return new ILPostProcessResult(null);

                var components = new ComponentController(new ElympicsRpcComponent());
                components.VisitModule(assemblyDefinition.MainModule);

                return new ILPostProcessResult(CompiledAssemblyIO.WriteAssembly(assemblyDefinition), diagnostics);
            }
            catch (AggregateException ex)
            {
                foreach (var inner in ex.InnerExceptions)
                    diagnosticsLogger.LogException(inner);
                return new ILPostProcessResult(compiledAssembly.InMemoryAssembly, diagnostics);
            }
            catch (Exception ex)
            {
                diagnosticsLogger.LogException(ex);
                return new ILPostProcessResult(compiledAssembly.InMemoryAssembly, diagnostics);
            }
        }

        private static bool IsAlreadyProcessed(AssemblyDefinition assemblyDefinition) =>
            assemblyDefinition.CustomAttributes.Any(a =>
                a.AttributeType.FullName == typeof(ProcessedByElympicsAttribute).FullName);

        /// <remarks>
        /// Only checks top-level types (skips nested classes).
        /// </remarks>
        /// <param name="assemblyDefinition">Assembly to check.</param>
        /// <returns><c>true</c> if the assembly has RPC methods in its top-level classes, <c>false</c> otherwise.</returns>
        private static bool HasAnyRpcMethods(AssemblyDefinition assemblyDefinition) =>
            assemblyDefinition.MainModule.Types
                .SelectMany(t => t.Methods)
                .Any(m => m.HasCustomAttributes &&
                          m.CustomAttributes.Any(a =>
                              a.AttributeType.FullName == typeof(ElympicsRpcAttribute).FullName));
    }
}
