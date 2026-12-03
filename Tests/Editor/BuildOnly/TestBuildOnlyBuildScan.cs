#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Elympics.Editor.Weaving.BuildOnly;
using Mono.Cecil;
using NUnit.Framework;
using static Elympics.Editor.Tests.BuildOnly.BuildOnlyFixtures;

namespace Elympics.Editor.Tests.BuildOnly
{
    /// <summary>Runs the post-build scan on a fake <c>Managed</c> folder: the fixtures' reference closure, a patched <c>Elympics.dll</c> and stripped fixtures.</summary>
    [Category("BuildOnly")]
    public class TestBuildOnlyBuildScan
    {
        private const string ServerAttribute = "[ElympicsServerBuildOnly]";
        private const string RuntimeAssembly = "Elympics";

        private Dictionary<string, string> _referenceClosure = null!;
        private TempDirectory _managed = null!;

        [OneTimeSetUp]
        public void FindReferenceClosure() => _referenceClosure = FindLoadedReferenceClosure(MainAssembly, NoElympicsAssembly, LinkOnlyAssembly, RuntimeAssembly);

        [SetUp]
        public void CreateManagedDirectory()
        {
            _managed = new TempDirectory("ElympicsTestBuildOnlyBuildScan");
            foreach (var pair in _referenceClosure)
                File.Copy(pair.Value, Path.Combine(_managed.Path, pair.Key + ".dll"));
        }

        [TearDown]
        public void DeleteManagedDirectory() => _managed.Dispose();

        [Test]
        public void ScanOfAStrippedClientBuildReportsStripsAndWarnings()
        {
            WriteRuntime(serverBuild: false, keepServerCode: false);
            WriteStripped(MainAssembly, ClientBuild);
            WriteStripped(NoElympicsAssembly, ClientBuild);

            var scan = RunScan(MainAssembly, NoElympicsAssembly);

            Assert.That(scan.Failures, Is.Empty);
            Assert.That(scan.ServerBuild, Is.False);
            Assert.That(scan.StrippedSide, Is.EqualTo(BuildOnlySides.Server));
            Assert.That(scan.StrippedTypes, Has.Member(MainAssembly + ".ServerOnlyService").And.Member(NoElympicsAssembly + ".ServiceSubclassElsewhere"));
            Assert.That(scan.StrippedMembers, Has.Member(MainAssembly + ".ServerShapes.ReturnInt"));
            Assert.That(scan.Warnings, Has.Exactly(1).StartsWith($"{MainAssembly}.ServerOnlyServiceSubclass was stripped from this client build only because "
                + $"{MainAssembly}.ServerOnlyService is {ServerAttribute}."));
            Assert.That(scan.Warnings, Has.Exactly(1).StartsWith($"{MainAssembly}.ServerShapes.GetNativeSecret is {ServerAttribute}, but it is an extern method "
                + "(native library \"elympics_fixture_native\") with no body to strip, so it ships in this client build."));

            var report = scan.FormatReport();
            foreach (var line in new[]
                     {
                         "- STRIPPED METHODS STILL EXIST AND RETURN DEFAULT:", "- NOT A ROLE CHECK:", "- FIELDS AND SERIALIZED DATA ARE NOT STRIPPED AND NOT PROTECTED:",
                         "- UNMARKED HELPERS STILL SHIP:", "- Single-player and half-remote server modes run the stubs in this build.",
                     })
                Assert.That(report, Does.Contain(line));
            Assert.That(report, Does.Not.Contain("Errors:"));
        }

        [Test]
        public void ScanFailsWhenMarkedCodeShipsUnstripped()
        {
            WriteRuntime(serverBuild: false, keepServerCode: false);

            var scan = RunScan(MainAssembly, LinkOnlyAssembly);

            Assert.That(scan.Failures, Has.Exactly(1).EqualTo($"{MainAssembly}.ServerShapes.ReturnInt is {ServerAttribute}, but its body ships in this client build: "
                + "the Elympics weaver didn't stub it."));
            Assert.That(scan.Failures, Has.Exactly(1).StartsWith($"{LinkOnlyAssembly}.Spawner: the Elympics weaver should have reported a BaseImplementation problem with "
                + $"{MainAssembly}.IMethodMarkedLogic.Run"));
            Assert.That(scan.FormatReport(), Does.Contain("Errors:"));
        }

        [Test]
        public void ScanOfAKeepBuildStripsNothing()
        {
            WriteRuntime(serverBuild: false, keepServerCode: true);

            var scan = RunScan(MainAssembly);

            Assert.That(scan.StrippedSide, Is.Null);
            Assert.That(scan.Failures, Is.Empty);
            Assert.That(scan.FormatReport().Trim(), Is.EqualTo("ELYMPICS_KEEP_SERVER_BUILD_ONLY_CODE is defined, "
                + "so this client build keeps all [ElympicsServerBuildOnly] code: it ships in the build."));
        }

        [Test]
        public void ScanOfAServerBuildChecksClientMarks()
        {
            WriteRuntime(serverBuild: true, keepServerCode: false);
            WriteStripped(MainAssembly, ServerBuild);

            var scan = RunScan(MainAssembly);

            Assert.That(scan.ServerBuild, Is.True);
            Assert.That(scan.StrippedSide, Is.EqualTo(BuildOnlySides.Client));
            Assert.That(scan.Failures, Is.Empty);
            Assert.That(scan.StrippedTypes, Has.Member(MainAssembly + ".ClientOnlyService").And.No.Member(MainAssembly + ".ServerOnlyService"));
            Assert.That(scan.FormatReport(), Does.Not.Contain("Single-player"));
        }

        [Test]
        public void ScanReadsAListedAssemblyFromItsOwnFolder()
        {
            WriteRuntime(serverBuild: false, keepServerCode: false);
            WriteStripped(MainAssembly, ClientBuild);
            WriteStripped(NoElympicsAssembly, ClientBuild);
            using var plugins = new TempDirectory("ElympicsTestBuildOnlyBuildScanPlugins");
            var movedPath = Path.Combine(plugins.Path, MainAssembly + ".dll");
            File.Move(GetManagedPath(MainAssembly), movedPath);

            var scan = BuildOnlyBuildScan.Run(new[] { movedPath, GetManagedPath(NoElympicsAssembly), GetManagedPath(RuntimeAssembly) });

            Assert.That(scan, Is.Not.Null);
            Assert.That(scan!.Failures, Is.Empty);
            Assert.That(scan.StrippedTypes, Has.Member(MainAssembly + ".ServerOnlyService").And.Member(NoElympicsAssembly + ".ServiceSubclassElsewhere"));
        }

        [TestCase(true)]
        [TestCase(false)]
        public void ScanPrefersTheCopyNextToElympicsWhenAnAssemblyIsListedTwice(bool elympicsFolderCopyFirst)
        {
            WriteRuntime(serverBuild: false, keepServerCode: false);
            using var plugins = new TempDirectory("ElympicsTestBuildOnlyBuildScanPlugins");
            var unstrippedPath = Path.Combine(plugins.Path, MainAssembly + ".dll");
            File.Copy(GetManagedPath(MainAssembly), unstrippedPath);
            WriteStripped(MainAssembly, ClientBuild);
            var copies = elympicsFolderCopyFirst ? new[] { GetManagedPath(MainAssembly), unstrippedPath } : new[] { unstrippedPath, GetManagedPath(MainAssembly) };

            var scan = BuildOnlyBuildScan.Run(copies.Append(GetManagedPath(RuntimeAssembly)));

            Assert.That(scan, Is.Not.Null);
            Assert.That(scan!.Failures, Is.Empty);
            Assert.That(scan.StrippedTypes, Has.Member(MainAssembly + ".ServerOnlyService"));
        }

        [Test]
        public void ScanSkipsBuildsWithoutElympics()
        {
            File.Delete(GetManagedPath(RuntimeAssembly));
            Assert.That(RunScanOrNull(MainAssembly), Is.Null);
        }

        [Test]
        public void ScanFailsWhenTheListedElympicsAssemblyIsMissing()
        {
            File.Delete(GetManagedPath(RuntimeAssembly));
            _ = Assert.Throws<InvalidOperationException>(() => RunScanOrNull(MainAssembly, RuntimeAssembly));
        }

        [Test]
        public void ScanFailsWhenAListedScriptAssemblyIsMissing()
        {
            File.Delete(GetManagedPath(MainAssembly));
            _ = Assert.Throws<InvalidOperationException>(() => RunScan(MainAssembly));
        }

        [Test]
        public void ScanFailsWhenElympicsHasNoBuildConstantsAndCodeIsMarked()
        {
            WriteRuntime(serverBuild: null, keepServerCode: false);
            _ = Assert.Throws<InvalidOperationException>(() => RunScanOrNull(MainAssembly, RuntimeAssembly));
        }

        [Test]
        public void ScanFailsWhenElympicsHasNoBuildConstantsAndAListedScriptAssemblyIsMissing()
        {
            WriteRuntime(serverBuild: null, keepServerCode: false);
            File.Delete(GetManagedPath(MainAssembly));
            _ = Assert.Throws<InvalidOperationException>(() => RunScanOrNull(MainAssembly, RuntimeAssembly));
        }

        [Test]
        public void ScanSkipsAnElympicsAssemblyWithoutBuildConstantsWhenNothingIsMarked()
        {
            WriteRuntime(serverBuild: null, keepServerCode: false);
            Assert.That(RunScanOrNull(RuntimeAssembly), Is.Null);
        }

        private BuildOnlyBuildScan RunScan(params string[] fixtures) =>
            RunScanOrNull(fixtures.Append(RuntimeAssembly).ToArray()) ?? throw new AssertionException("BuildOnlyBuildScan.Run returned null.");

        private BuildOnlyBuildScan? RunScanOrNull(params string[] assemblyNames) => BuildOnlyBuildScan.Run(assemblyNames.Select(GetManagedPath));

        private string GetManagedPath(string assemblyName) => Path.Combine(_managed.Path, assemblyName + ".dll");

        private void WriteStripped(string assemblyName, string[] defines)
        {
            using var fixture = new StrippedFixture(assemblyName, defines);
            Assert.That(fixture.GetResult().Modified, Is.True, assemblyName);
            File.WriteAllBytes(Path.Combine(_managed.Path, assemblyName + ".dll"), WriteAssembly(fixture.Stripped).Pe);
        }

        /// <summary>Writes <c>Elympics.dll</c> with the build constants a player build would have; <c>null</c> removes the constant.</summary>
        private void WriteRuntime(bool? serverBuild, bool keepServerCode)
        {
            using var resolver = new LoadedAssemblyResolver();
            using var runtime = AssemblyDefinition.ReadAssembly(typeof(ElympicsVar).Assembly.Location,
                new ReaderParameters { AssemblyResolver = resolver, ReadingMode = ReadingMode.Immediate, InMemory = true });
            var stubs = runtime.MainModule.GetType(typeof(BuildOnlyStubs).FullName);
            var serverField = stubs.Fields.Single(field => field.Name == nameof(BuildOnlyStubs.CompiledForServer));
            if (serverBuild is { } value)
                serverField.Constant = value;
            else
                _ = stubs.Fields.Remove(serverField);
            stubs.Fields.Single(field => field.Name == nameof(BuildOnlyStubs.CompiledToKeepServerBuildOnlyCode)).Constant = keepServerCode;
            runtime.Write(Path.Combine(_managed.Path, RuntimeAssembly + ".dll"));
        }

        private static Dictionary<string, string> FindLoadedReferenceClosure(params string[] roots)
        {
            var loaded = AppDomain.CurrentDomain.GetAssemblies().Where(assembly => !assembly.IsDynamic && !string.IsNullOrEmpty(assembly.Location))
                .GroupBy(assembly => assembly.GetName().Name).ToDictionary(group => group.Key, group => group.First());
            var closure = new Dictionary<string, string>(StringComparer.Ordinal);
            var pending = new Stack<string>(roots);
            while (pending.Count > 0)
            {
                var name = pending.Pop();
                if (closure.ContainsKey(name) || !loaded.TryGetValue(name, out var assembly))
                    continue;
                closure[name] = assembly.Location;
                foreach (var reference in assembly.GetReferencedAssemblies())
                    pending.Push(reference.Name);
            }
            Assert.That(closure.Keys, Is.SupersetOf(roots), "fixture assemblies must be loaded in the Editor");
            return closure;
        }
    }
}
