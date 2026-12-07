using System.Reflection;
using System.Runtime.CompilerServices;

[assembly: AssemblyCompany("Elympics")]
[assembly: AssemblyProduct("Elympics SDK")]
[assembly: AssemblyVersion("0.31.0.0")]
[assembly: InternalsVisibleTo("Elympics.Editor.Tests")]
[assembly: InternalsVisibleTo("Elympics.Editor.UnityCli")]
[assembly: InternalsVisibleTo("ElympicsPlayPad.Editor")]
[assembly: InternalsVisibleTo("ElympicsPlayPad.Editor.UnityCli")]
// games-build-pipeline's injected BuildCommand.cs calls BuildTools.BuildServerLinux(BuildOptions), BuildTools.EnginePath,
// WebGLUploader.PrepareStreamingAssetsFiles and StreamingAssetsLayout.AddressableVariants. Changing them breaks game CI builds.
[assembly: InternalsVisibleTo("Elympics.Editor.BuildPipeline")]
