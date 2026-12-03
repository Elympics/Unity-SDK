#nullable enable

using System.IO;
using Mono.Cecil;
using Mono.Cecil.Cil;
using Unity.CompilationPipeline.Common.ILPostProcessing;

namespace Elympics.Editor.CodeGen
{
    internal static class CompiledAssemblyIO
    {
        public static AssemblyDefinition ReadAssembly(ICompiledAssembly compiledAssembly, IAssemblyResolver resolver)
        {
            var pdbData = compiledAssembly.InMemoryAssembly.PdbData;
            // not using var to prevent the "Cannot access a closed Stream" exception
            // instead, InMemory = true is used in ReaderParameters
            var peStream = new MemoryStream(compiledAssembly.InMemoryAssembly.PeData);
            var pdbStream = pdbData != null ? new MemoryStream(pdbData) : null;

            try
            {
                var readerParameters = new ReaderParameters
                {
                    ReadingMode = ReadingMode.Immediate,
                    InMemory = true,
                    AssemblyResolver = resolver,
                    ReadSymbols = pdbStream != null,
                    SymbolReaderProvider = pdbStream != null ? new PortablePdbReaderProvider() : null,
                    SymbolStream = pdbStream,
                };
                return AssemblyDefinition.ReadAssembly(peStream, readerParameters);
            }
            catch
            {
                // retry without symbols if portable PDB reading fails
                peStream.Position = 0;
                return AssemblyDefinition.ReadAssembly(peStream, new ReaderParameters
                {
                    ReadingMode = ReadingMode.Immediate,
                    InMemory = true,
                    AssemblyResolver = resolver,
                });
            }
        }

        public static InMemoryAssembly WriteAssembly(AssemblyDefinition assemblyDefinition)
        {
            var outPe = new MemoryStream();
            var outPdb = new MemoryStream();
            assemblyDefinition.Write(outPe, new WriterParameters
            {
                WriteSymbols = true,
                SymbolWriterProvider = new PortablePdbWriterProvider(),
                SymbolStream = outPdb,
            });
            return new InMemoryAssembly(outPe.ToArray(), outPdb.ToArray());
        }
    }
}
