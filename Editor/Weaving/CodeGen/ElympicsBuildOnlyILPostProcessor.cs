#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using Elympics.Editor.Weaving.BuildOnly;
using JetBrains.Annotations;
using Unity.CompilationPipeline.Common.Diagnostics;
using Unity.CompilationPipeline.Common.ILPostProcessing;

namespace Elympics.Editor.CodeGen
{
    /// <summary>
    /// Stubs <see cref="ElympicsServerBuildOnlyAttribute"/> code in client player builds and <see cref="ElympicsClientBuildOnlyAttribute"/> code in server player builds.
    /// Never runs for the Editor. Unity chains post-processors by class name, so this one runs before <see cref="ElympicsILPostProcessor"/>.
    /// All decisions are in <see cref="BuildOnlyStripper.Process"/>, which the tests call directly.
    /// </summary>
    [UsedImplicitly]
    internal class ElympicsBuildOnlyILPostProcessor : ILPostProcessor
    {
        private const string EditorDefine = "UNITY_EDITOR";

        public override ILPostProcessor GetInstance() => new ElympicsBuildOnlyILPostProcessor();

        public override bool WillProcess(ICompiledAssembly compiledAssembly) =>
            !compiledAssembly.Defines.Contains(EditorDefine) && BuildOnlyAssemblies.IsMarkCapable(compiledAssembly.Name);

        public override ILPostProcessResult Process(ICompiledAssembly compiledAssembly)
        {
            if (BuildOnlyStripper.GetStrippedSide(compiledAssembly.Defines) == null)
                return new ILPostProcessResult(null!);

            var diagnostics = new List<DiagnosticMessage>();
            var logger = new DiagnosticsLogger(diagnostics, $"[Elympics Build-Only Stripping] {compiledAssembly.Name}: ");
            try
            {
                using var resolver = new ILPostProcessorAssemblyResolver(compiledAssembly, searchReferenceDirectories: true);
                using var assemblyDefinition = CompiledAssemblyIO.ReadAssembly(compiledAssembly, resolver);
                var result = BuildOnlyStripper.Process(assemblyDefinition.MainModule, compiledAssembly.Defines, logger);
                if (result == null || result.HasErrors || !result.Modified)
                    return CreateUnchangedResult(compiledAssembly, diagnostics);
                return new ILPostProcessResult(CompiledAssemblyIO.WriteAssembly(assemblyDefinition), diagnostics);
            }
            catch (AggregateException ex)
            {
                foreach (var inner in ex.InnerExceptions)
                    logger.LogException(inner);
                return CreateUnchangedResult(compiledAssembly, diagnostics);
            }
            catch (Exception ex)
            {
                logger.LogException(ex);
                return CreateUnchangedResult(compiledAssembly, diagnostics);
            }
        }

        /// <summary>Passes the input through unchanged, so the diagnostics are reported without a rewritten assembly.</summary>
        private static ILPostProcessResult CreateUnchangedResult(ICompiledAssembly compiledAssembly, List<DiagnosticMessage> diagnostics) =>
            new(diagnostics.Count > 0 ? compiledAssembly.InMemoryAssembly : null!, diagnostics);
    }
}
