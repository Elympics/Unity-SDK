#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Elympics.Cysharp.Threading.Tasks;
using Elympics.Editor.Weaving.BuildOnly;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using static Elympics.Editor.Tests.BuildOnly.BuildOnlyFixtures;

namespace Elympics.Editor.Tests.BuildOnly
{
    [Category("BuildOnly")]
    public class TestBuildOnlyStripping
    {
        private const string ServerAttribute = "[ElympicsServerBuildOnly]";

        private StrippedFixture _client = null!;

        [OneTimeSetUp]
        public void StripClientBuild() => _client = new StrippedFixture(MainAssembly, ClientBuild);

        [OneTimeTearDown]
        public void DisposeClientBuild() => _client.Dispose();

        private static readonly object[] MarkedMethodStubs =
        {
            new object[] { "ReturnVoid", "ReturnVoid", new[] { "ret" } },
            new object[] { "ReturnInt", "ReturnInt", new[] { "ldc.i4.0", "ret" } },
            new object[] { "ReturnLong", "ReturnLong", new[] { "ldc.i4.0", "conv.i8", "ret" } },
            new object[] { "ReturnFloat", "ReturnFloat", new[] { "ldc.r4 0", "ret" } },
            new object[] { "ReturnDouble", "ReturnDouble", new[] { "ldc.r8 0", "ret" } },
            new object[] { "ReturnBool", "ReturnBool", new[] { "ldc.i4.0", "ret" } },
            new object[] { "ReturnString", "ReturnString", new[] { "ldnull", "ret" } },
            new object[] { "ReturnStruct", "ReturnStruct", new[] { "ldloca.s V_0", "initobj ShapeStruct", "ldloc.0", "ret" } },
            new object[] { "ReturnGeneric", "ReturnGeneric", new[] { "ldloca.s V_0", "initobj T", "ldloc.0", "ret" } },
            new object[] { "TryGet", "TryGet", new[] { "ldarg.1", "initobj Int32", "ldarg.2", "initobj String", "ldc.i4.0", "ret" } },
            new object[] { "ReturnTask", "ReturnTask", new[] { "call Task::get_CompletedTask", "ret" } },
            new object[] { "ReturnTaskOfIntAsync", "ReturnTaskOfIntAsync", new[] { "ldc.i4.0", "call Task::FromResult<Int32>", "ret" } },
            new object[] { "ReturnUniTaskAsync", "ReturnUniTaskAsync", new[] { "ldloca.s V_0", "initobj UniTask", "ldloc.0", "ret" } },
            new object[] { "ReturnUniTaskOfInt", "ReturnUniTaskOfInt", new[] { "ldloca.s V_0", "initobj UniTask`1<Int32>", "ldloc.0", "ret" } },
            new object[] { "ReturnIterator", "ReturnIterator", new[] { "call BuildOnlyStubs::GetEmptySequence<Object>", "castclass IEnumerator", "ret" } },
            new object[] { "ReturnSequence", "ReturnSequence", new[] { "call BuildOnlyStubs::GetEmptySequence<Int32>", "castclass IEnumerable`1<Int32>", "ret" } },
            new object[]
            {
                "ReturnAsyncSequence", "ReturnAsyncSequence", new[] { "call BuildOnlyStubs::GetEmptySequence<Int32>", "castclass IAsyncEnumerable`1<Int32>", "ret" },
            },
            new object[] { "UseLambdas", "UseLambdas", new[] { "ldc.i4.0", "ret" } },
            new object[] { "ReturnBlob", "ReturnBlob", new[] { "ldnull", "ret" } },
            new object[] { "get_Property", "Property (get)", new[] { "ldc.i4.0", "ret" } },
            new object[] { "get_AutoProperty", "AutoProperty (get)", new[] { "ldc.i4.0", "ret" } },
            new object[] { "set_AutoProperty", "AutoProperty (set)", new[] { "ret" } },
            new object[] { "add_Event", "Event (add)", new[] { "ret" } },
            new object[] { "remove_Event", "Event (remove)", new[] { "ret" } },
        };

        [TestCaseSource(nameof(MarkedMethodStubs))]
        public void MarkedMethodStubsMatchGoldenIl(string methodName, string reportedName, string[] defaults)
        {
            var expected = CreateMethodReport("ServerShapes." + reportedName, serverSide: true, asError: false).Concat(defaults);
            Assert.That(BuildOnlyIl.FormatBody(_client.GetStrippedMethod("ServerShapes", methodName)), Is.EqualTo(expected));
        }

        [Test]
        public void StrippedTypeStubsMatchGoldenIl()
        {
            var serviceReport = CreateTypeReport("ServerOnlyService");
            Assert.That(FormatStrippedBody("ServerOnlyService", "Compute"), Is.EqualTo(new[] { "ldc.i4.0", "ret" }), "type members stay silent");
            Assert.That(FormatStrippedBody("ServerOnlyService", ".ctor"), Is.EqualTo(new[] { "ldarg.0", "call Object::.ctor" }.Concat(serviceReport).Append("ret")));
            Assert.That(FormatStrippedBody("ServerOnlyService", ".cctor"), Is.EqualTo(serviceReport.Append("ret")));
            Assert.That(FormatStrippedBody("ServerOnlyPlain", ".cctor"), Is.EqualTo(CreateTypeReport("ServerOnlyPlain").Append("ret")), "an added static constructor");
            Assert.That(FormatStrippedBody("ServerOnlyServiceSubclass", ".ctor"),
                Is.EqualTo(new[] { "ldarg.0", "call ServerOnlyService::.ctor" }.Concat(CreateTypeReport("ServerOnlyServiceSubclass")).Append("ret")));
            Assert.That(FormatStrippedBody("MarkedGeneric`1", "Get"), Is.EqualTo(new[] { "ldloca.s V_0", "initobj T", "ldloc.0", "ret" }));
            Assert.That(FormatStrippedBody("IServerLogicWithDefault", "Compute"), Is.EqualTo(new[] { "ldc.i4.0", "ret" }));
            Assert.That(FormatStrippedBody("VirtualDerived", "Compute"), Is.EqualTo(CreateMethodReport("VirtualDerived.Compute", true, false).Append("ldc.i4.0").Append("ret")));
        }

        [Test]
        public void ServerBuildStubsReportTheClientMark()
        {
            using var server = new StrippedFixture(MainAssembly, ServerBuild);
            Assert.That(BuildOnlyIl.FormatBody(server.GetStrippedMethod("ClientShapes", "ReturnInt")),
                Is.EqualTo(CreateMethodReport("ClientShapes.ReturnInt", serverSide: false, asError: false).Append("ldc.i4.0").Append("ret")));
            Assert.That(BuildOnlyIl.FormatBody(server.GetStrippedMethod("ServerShapes", "ReturnInt")),
                Is.EqualTo(BuildOnlyIl.FormatBody(server.GetOriginalType("ServerShapes").Methods.Single(method => method.Name == "ReturnInt"))));
        }

        [Test]
        public void DevelopmentBuildStubsReportAsErrors()
        {
            using var development = new StrippedFixture(MainAssembly, DevelopmentClientBuild);
            Assert.That(BuildOnlyIl.FormatBody(development.GetStrippedMethod("ServerShapes", "ReturnInt")),
                Is.EqualTo(CreateMethodReport("ServerShapes.ReturnInt", serverSide: true, asError: true).Append("ldc.i4.0").Append("ret")));
        }

        [Test]
        public void GeneratedAndTypeMemberStubsDoNotReport()
        {
            var collection = _client.GetResult().Collection;
            foreach (var target in collection.Targets)
            {
                var reports = BuildOnlyIl.FormatBody(target).Any(line => line.StartsWith("call BuildOnlyStubs::Report", StringComparison.Ordinal));
                var kind = collection.GetKind(target);
                Assert.That(reports, Is.EqualTo(kind is StubKind.MarkedMethod or StubKind.TypeConstructor), $"{target.FullName} ({kind})");
            }
        }

        [TestCase(false)]
        [TestCase(true)]
        public void EveryTargetIsStubShapedAndNoOriginalBodyIs(bool serverBuild)
        {
            using var fixture = new StrippedFixture(MainAssembly, serverBuild ? ServerBuild : ClientBuild);
            var canary = serverBuild ? ClientCanary : ServerCanary;
            var collection = fixture.GetResult().Collection;
            var originals = fixture.Original.MainModule.GetTypes().SelectMany(type => type.Methods).ToDictionary(method => method.FullName);
            foreach (var target in collection.Targets)
            {
                Assert.That(BuildOnlyStubEmitter.IsStubShaped(target), Is.True, target.FullName);
                if (BuildOnlyIl.HasStringStartingWith(originals[target.FullName], canary))
                    Assert.That(BuildOnlyStubEmitter.IsStubShaped(originals[target.FullName]), Is.False, "original " + target.FullName);
            }
            foreach (var type in collection.TypesWithoutStaticConstructor)
                Assert.That(BuildOnlyStubEmitter.IsStubShaped(type.Methods.Single(method => method.Name == ".cctor")), Is.True, type.FullName);
        }

        private static readonly object[] CanaryCases =
        {
            new object[] { MainAssembly, false, ServerCanary, ClientCanary },
            new object[] { MainAssembly, true, ClientCanary, ServerCanary },
            new object[] { NoElympicsAssembly, false, ServerCanary, KeptText },
        };

        [TestCaseSource(nameof(CanaryCases))]
        public void StrippedAssemblyHoldsNoTextOfStrippedCode(string assemblyName, bool serverBuild, string strippedText, string keptText)
        {
            using var fixture = new StrippedFixture(assemblyName, serverBuild ? ServerBuild : ClientBuild);
            Assert.That(fixture.GetResult().Modified, Is.True);
            Assert.That(ContainsText(File.ReadAllBytes(GetPath(assemblyName)), strippedText), Is.True, "the fixture must hold the text before stripping");

            var methodsWithText = fixture.Stripped.MainModule.GetTypes().SelectMany(type => type.Methods)
                .Where(method => BuildOnlyIl.HasStringStartingWith(method, strippedText)).Select(method => method.FullName);
            Assert.That(methodsWithText, Is.Empty);
            var (pe, pdb) = WriteAssembly(fixture.Stripped);
            Assert.That(ContainsText(pe, strippedText), Is.False, "PE");
            Assert.That(ContainsText(pdb, strippedText), Is.False, "PDB");
            Assert.That(ContainsText(pe, keptText), Is.True, "kept code");
        }

        [Test]
        public void StrippedAssemblyDropsDataBlobsOnlyStrippedCodeUsed()
        {
            var original = File.ReadAllBytes(GetPath(MainAssembly));
            foreach (var suffix in new byte[] { 49, 50, 51, 72 })
                Assert.That(ContainsBytes(original, CreateBlob(suffix)), Is.True, $"the fixture must hold blob {suffix} before stripping");

            using var fixture = new StrippedFixture(MainAssembly, ClientBuild);
            var (stripped, _) = WriteAssembly(fixture.Stripped);
            Assert.That(ContainsBytes(stripped, CreateBlob(49)), Is.False, "static field initializer of a stripped type");
            Assert.That(ContainsBytes(stripped, CreateBlob(50)), Is.False, "instance field initializer of a stripped type");
            Assert.That(ContainsBytes(stripped, CreateBlob(51)), Is.False, "marked method");
            Assert.That(ContainsBytes(stripped, CreateBlob(72)), Is.True, "a blob that unmarked code shares");
        }

        [Test]
        public void StrippingChangesOnlyTargetBodies()
        {
            var targets = new HashSet<string>(_client.GetResult().Collection.Targets.Select(method => method.FullName));
            var originalTypes = _client.Original.MainModule.GetTypes().ToDictionary(type => type.FullName);
            var strippedTypes = _client.Stripped.MainModule.GetTypes().ToList();
            Assert.That(strippedTypes.Select(type => type.FullName), Is.EquivalentTo(originalTypes.Keys));

            foreach (var strippedType in strippedTypes)
            {
                var originalType = originalTypes[strippedType.FullName];
                var originalFields = new HashSet<string>(originalType.Fields.Select(field => field.Name));
                foreach (var field in strippedType.Fields.Where(field => !originalFields.Contains(field.Name)))
                {
                    Assert.That(field.Name, Does.StartWith(BuildOnlyStubEmitter.ReportedFlagPrefix), strippedType.FullName);
                    Assert.That(field.IsStatic, Is.True, field.FullName);
                }

                var originalMethods = originalType.Methods.ToDictionary(method => method.FullName);
                foreach (var method in strippedType.Methods)
                {
                    if (!originalMethods.TryGetValue(method.FullName, out var original))
                        Assert.That(method.Name, Is.EqualTo(".cctor"), "added " + method.FullName);
                    else if (!targets.Contains(method.FullName))
                        Assert.That(BuildOnlyIl.FormatBody(method), Is.EqualTo(BuildOnlyIl.FormatBody(original)), method.FullName);
                }
            }
        }

        [Test]
        public void CollectionCoversExplicitAndInheritedMarks()
        {
            var collection = _client.GetResult().Collection;
            Assert.That(_client.Logger.Errors, Is.Empty);
            Assert.That(_client.Logger.Warnings, Is.Empty);

            Assert.That(collection.StrippedTypes.Select(BuildOnlyNames.GetTypeName), Is.SupersetOf(CreateNames(MainAssembly, "ServerOnlyService", "ServerOnlyPlain",
                "ExplicitlyMarkedSubclass", "ServerOnlyBehaviour", "ServerOnlyAbstract", "MarkedGeneric`1", "IServerLogic", "IServerLogicWithDefault",
                "ServerOnlyServiceSubclass", "ServerOnlyConcrete", "ServerLogic")));
            Assert.That(collection.StrippedTypes.Select(BuildOnlyNames.GetTypeName), Has.None.EqualTo(MainAssembly + ".ServerShapes").And.None.EqualTo(MainAssembly + ".ClientOnlyService"));
            Assert.That(collection.InheritedTypes.Select(BuildOnlyNames.GetTypeName),
                Is.SupersetOf(CreateNames(MainAssembly, "ServerOnlyServiceSubclass", "ServerOnlyConcrete", "ServerLogic", "ServerLogicThroughChild", "ServerLogicThroughBase", "UsesDefault"))
                    .And.None.EqualTo(MainAssembly + ".ExplicitlyMarkedSubclass"));

            var members = collection.StrippedMembers.Select(BuildOnlyNames.GetMethodName).ToList();
            Assert.That(members, Is.SupersetOf(CreateNames(MainAssembly, "ServerShapes.ReturnInt", "ServerShapes.Property (get)", "VirtualBase`1.Compute",
                "VirtualDerived.Compute", "AbstractMarkedMethodOverride.Compute", "InParameterBase.Read", "InParameterDerived.Read", "MethodMarkedLogic.Run",
                "GenericHolder`1.Get", "GenericMarkedImplementation.Produce", "GenericMethodImplementation.Do", "ParityBehaviour.ApplyServerRules")));
            foreach (var kept in CreateNames(MainAssembly, "VirtualDerived.Keep", "MethodMarkedLogic.Keep", "ServerShapes.ReturnSharedBlobUnmarked",
                         "ServerShapes.RaiseEvent", "ParityBehaviour.RaiseServerEvent", "ParityBehaviour.ShowClientEffects", "ClientShapes.ReturnInt"))
                Assert.That(members, Has.None.EqualTo(kept));
            Assert.That(collection.InheritedMembers.Select(BuildOnlyNames.GetMethodName), Is.SupersetOf(CreateNames(MainAssembly, "VirtualDerived.Compute",
                "AbstractMarkedMethodOverride.Compute", "InParameterDerived.Read", "MethodMarkedLogic.Run", "GenericMarkedImplementation.Produce",
                "GenericMethodImplementation.Do")).And.None.EqualTo(MainAssembly + ".ServerShapes.ReturnInt"));
            Assert.That(collection.KeptExterns.Select(BuildOnlyNames.GetMethodName),
                Is.EquivalentTo(CreateNames(MainAssembly, "ServerShapes.NativeSecret", "ServerOnlyService.NativeCompute")));
        }

        [Test]
        public void MarksInheritedFromAnotherAssemblyAreStripped()
        {
            using var fixture = new StrippedFixture(NoElympicsAssembly, ClientBuild);
            var result = fixture.GetResult();
            Assert.That(fixture.Logger.Errors, Is.Empty);
            Assert.That(result.Modified, Is.True);
            Assert.That(result.StrippedServerCode, Is.True);
            Assert.That(result.Collection.InheritedTypes.Select(BuildOnlyNames.GetTypeName),
                Is.SupersetOf(CreateNames(NoElympicsAssembly, "DerivedServerOnlyBehaviour", "ServiceSubclassElsewhere", "ServerLogicElsewhere")));
            Assert.That(result.Collection.InheritedMembers.Select(BuildOnlyNames.GetMethodName),
                Is.SupersetOf(CreateNames(NoElympicsAssembly, "VirtualOverrideElsewhere.Compute", "MethodMarkedLogicElsewhere.Run")));
            var members = result.Collection.StrippedMembers.Select(BuildOnlyNames.GetMethodName).ToList();
            Assert.That(members, Has.None.EqualTo(NoElympicsAssembly + ".MethodMarkedLogicElsewhere.Keep").And.None.EqualTo(NoElympicsAssembly + ".PlainBase.Run"));
        }

        [Test]
        public void BaseClassImplementationOfAMarkedMethodFailsEvenWithoutMarks()
        {
            using var fixture = new StrippedFixture(LinkOnlyAssembly, ClientBuild);
            var result = fixture.GetResult();
            Assert.That(result.HasErrors, Is.True);
            Assert.That(result.Modified, Is.False);
            Assert.That(fixture.Logger.Errors, Has.Exactly(1).Contains($"{LinkOnlyAssembly}.Spawner implements {MainAssembly}.IMethodMarkedLogic.Run, which is {ServerAttribute}, "
                + $"with {LinkOnlyAssembly}.SpawnerBase.Run, inherited from a base class."));
            Assert.That(fixture.Logger.Errors, Has.None.Contains("MarkedBaseSpawner"));
        }

        private const string Invalid = InvalidAssembly + ".";

        private static readonly string[] InvalidMarkErrors =
        {
            $"{Invalid}RpcAndMark.Fire is an [ElympicsRpc] and is {ServerAttribute}",
            $"{Invalid}BothMarks.Both is both {ServerAttribute}",
            $"{Invalid}ClientImplementationOfServerInterface is both {ServerAttribute}",
            $"{Invalid}ClientSubclassOfServerType is both {ServerAttribute}",
            $"{Invalid}RefReturn.Get returns by reference",
            $"{Invalid}ServerOnlyWithVar is {ServerAttribute} but declares the ElympicsVar field Value.",
            $"{Invalid}ServerOnlyWithInheritedVar is {ServerAttribute} but inherits from {Invalid}VarHolderBase the ElympicsVar field Inherited.",
            $"{Invalid}ServerOnlyWithSerializedVar is {ServerAttribute} but declares the ElympicsVar field serialized.",
            $"{Invalid}ForwardedBaseImplementation implements {MainAssembly}.IMethodMarkedLogic.Run, which is {ServerAttribute}, "
            + $"but this implementation only forwards to {NoElympicsAssembly}.PlainBase.Run, inherited from a base class.",
            $"{Invalid}SameAssemblyBaseImplementation implements {MainAssembly}.IMethodMarkedLogic.Run, which is {ServerAttribute}, "
            + $"with {Invalid}SameAssemblyBase.Run, inherited from a base class.",
        };

        [TestCaseSource(nameof(InvalidMarkErrors))]
        public void InvalidMarksFailTheBuild(string error)
        {
            using var fixture = new StrippedFixture(InvalidAssembly, ClientBuild);
            Assert.That(fixture.GetResult().HasErrors, Is.True);
            Assert.That(fixture.Logger.Errors, Has.Exactly(1).Contains(error));
        }

        [Test]
        public void InvalidAssemblyIsLeftUnchanged()
        {
            using var fixture = new StrippedFixture(InvalidAssembly, ClientBuild);
            Assert.That(fixture.GetResult().Modified, Is.False);
            var originals = fixture.Original.MainModule.GetTypes().SelectMany(type => type.Methods).ToDictionary(method => method.FullName);
            var stripped = fixture.Stripped.MainModule.GetTypes().SelectMany(type => type.Methods).ToList();
            Assert.That(stripped.Select(method => method.FullName), Is.EquivalentTo(originals.Keys));
            foreach (var method in stripped)
                Assert.That(BuildOnlyIl.FormatBody(method), Is.EqualTo(BuildOnlyIl.FormatBody(originals[method.FullName])), method.FullName);
        }

        [Test]
        public void NothingIsStrippedWithoutActiveMarksOrWithTheKeepDefine()
        {
            using var keep = new StrippedFixture(MainAssembly, KeepServerCodeBuild);
            Assert.That(keep.Result, Is.Null, "keep define");
            using var server = new StrippedFixture(NoElympicsAssembly, ServerBuild);
            Assert.That(server.Result, Is.Null, "no client marks");
        }

        [Test]
        public void OnlyClientBuildsWithStrippedServerCodeCarryTheMarker()
        {
            using var client = new StrippedFixture(MainAssembly, ClientBuild);
            Assert.That(client.GetResult().StrippedServerCode, Is.True);
            Assert.That(BuildOnlyStubs.HasServerBuildOnlyStrippedMarker(new[] { client.LoadStripped() }), Is.True);

            using var server = new StrippedFixture(MainAssembly, ServerBuild);
            Assert.That(server.GetResult().StrippedServerCode, Is.False);
            Assert.That(BuildOnlyStubs.HasServerBuildOnlyStrippedMarker(new[] { server.LoadStripped() }), Is.False);
            Assert.That(BuildOnlyStubs.HasServerBuildOnlyStrippedMarker(new[] { typeof(ElympicsVar).Assembly }), Is.False);
        }

        [Test]
        public void StubsReturnDefaultsAndRunNoOriginalCode()
        {
            using var fixture = new StrippedFixture(MainAssembly, ClientBuild);
            var assembly = fixture.LoadStripped();
            var shapesType = assembly.GetType(MainAssembly + ".ServerShapes", true);
            var shapes = Activator.CreateInstance(shapesType);
            object? CallMethod(string name, params object?[] arguments) => shapesType.GetMethod(name)!.Invoke(shapes, arguments);

            Assert.That(CallMethod("ReturnVoid"), Is.Null);
            Assert.That(CallMethod("ReturnInt"), Is.EqualTo(0));
            Assert.That(CallMethod("ReturnLong"), Is.EqualTo(0L));
            Assert.That(CallMethod("ReturnFloat"), Is.EqualTo(0f));
            Assert.That(CallMethod("ReturnDouble"), Is.EqualTo(0d));
            Assert.That(CallMethod("ReturnBool"), Is.EqualTo(false));
            Assert.That(CallMethod("ReturnString"), Is.Null);
            var shape = CallMethod("ReturnStruct")!;
            Assert.That(shape.GetType().GetField("Number").GetValue(shape), Is.EqualTo(0));
            Assert.That(shape.GetType().GetField("Text").GetValue(shape), Is.Null);
            Assert.That(shapesType.GetMethod("ReturnGeneric")!.MakeGenericMethod(typeof(int)).Invoke(shapes, new object[] { 5 }), Is.EqualTo(0));
            Assert.That(shapesType.GetMethod("ReturnGeneric")!.MakeGenericMethod(typeof(string)).Invoke(shapes, new object[] { "value" }), Is.Null);

            var outArguments = new object?[] { 7, "value" };
            Assert.That(shapesType.GetMethod("TryGet")!.Invoke(shapes, outArguments), Is.EqualTo(false));
            Assert.That(outArguments[0], Is.EqualTo(0), "out int");
            Assert.That(outArguments[1], Is.Null, "out string");

            Assert.That(((Task)CallMethod("ReturnTask")!).Status, Is.EqualTo(TaskStatus.RanToCompletion));
            var taskOfInt = (Task<int>)CallMethod("ReturnTaskOfIntAsync")!;
            Assert.That(taskOfInt.Status, Is.EqualTo(TaskStatus.RanToCompletion));
            Assert.That(taskOfInt.Result, Is.EqualTo(0));
            Assert.That(((UniTask)CallMethod("ReturnUniTaskAsync")!).Status, Is.EqualTo(UniTaskStatus.Succeeded));
            var uniTaskOfInt = (UniTask<int>)CallMethod("ReturnUniTaskOfInt")!;
            Assert.That(uniTaskOfInt.Status, Is.EqualTo(UniTaskStatus.Succeeded));
            Assert.That(uniTaskOfInt.GetAwaiter().GetResult(), Is.EqualTo(0));
            var iterator = (System.Collections.IEnumerator)CallMethod("ReturnIterator")!;
            Assert.That(iterator.MoveNext(), Is.False, "a coroutine over it ends at once");
            Assert.That(((IEnumerable<int>)CallMethod("ReturnSequence")!).ToArray(), Is.Empty);
            var asyncEnumerator = ((IAsyncEnumerable<int>)CallMethod("ReturnAsyncSequence")!).GetAsyncEnumerator();
            var moveNext = asyncEnumerator.MoveNextAsync();
            Assert.That(moveNext.IsCompletedSuccessfully && !moveNext.Result, Is.True, "await foreach over it ends at once");
            Assert.That(CallMethod("UseLambdas", 3), Is.EqualTo(0));
            Assert.That(CallMethod("ReturnBlob"), Is.Null);
            Assert.That(CallMethod("ReturnSharedBlobUnmarked"), Is.EqualTo(CreateBlob(72)), "unmarked code keeps working");

            Assert.That(shapesType.GetProperty("Property")!.GetValue(shapes), Is.EqualTo(0));
            shapesType.GetProperty("AutoProperty")!.SetValue(shapes, 5);
            Assert.That(shapesType.GetProperty("AutoProperty")!.GetValue(shapes), Is.EqualTo(0));
            var handlerCalls = 0;
            shapesType.GetEvent("Event")!.AddEventHandler(shapes, new Action(() => handlerCalls++));
            _ = CallMethod("RaiseEvent");
            Assert.That(handlerCalls, Is.EqualTo(0), "event subscriptions are dropped");

            Assert.That(assembly.GetType(MainAssembly + ".FixtureLog", true).GetField("Calls").GetValue(null), Is.EqualTo(0), "no stripped body ran");
        }

        [Test]
        public void EachStubLogsAWarningOnItsFirstCallOnly()
        {
            using var fixture = new StrippedFixture(MainAssembly, ClientBuild);
            var shapesType = fixture.LoadStripped().GetType(MainAssembly + ".ServerShapes", true);
            var shapes = Activator.CreateInstance(shapesType);

            var warnings = CollectFixtureWarnings(() =>
            {
                for (var i = 0; i < 2; i++)
                {
                    _ = shapesType.GetMethod("ReturnInt")!.Invoke(shapes, null);
                    _ = shapesType.GetMethod("ReturnLong")!.Invoke(shapes, null);
                    _ = shapesType.GetProperty("Property")!.GetValue(shapes);
                }
            });

            Assert.That(warnings, Has.Count.EqualTo(3));
            foreach (var member in new[] { "ReturnInt", "ReturnLong", "Property (get)" })
                Assert.That(warnings, Has.Exactly(1).StartsWith($"{MainAssembly}.ServerShapes.{member} is {ServerAttribute}, so its body was stripped from this client build."));
        }

        [Test]
        public void DevelopmentBuildStubsLogAnErrorOnce()
        {
            using var fixture = new StrippedFixture(MainAssembly, DevelopmentClientBuild);
            var shapesType = fixture.LoadStripped().GetType(MainAssembly + ".ServerShapes", true);
            var shapes = Activator.CreateInstance(shapesType);

            LogAssert.Expect(LogType.Error, new Regex("^" + Regex.Escape($"{MainAssembly}.ServerShapes.ReturnInt is {ServerAttribute}, so its body was stripped")));
            Assert.That(shapesType.GetMethod("ReturnInt")!.Invoke(shapes, null), Is.EqualTo(0));
            Assert.That(shapesType.GetMethod("ReturnInt")!.Invoke(shapes, null), Is.EqualTo(0));
            LogAssert.NoUnexpectedReceived();
        }

        [Test]
        public void StrippedTypeLogsOnItsFirstUseOnly()
        {
            using var fixture = new StrippedFixture(MainAssembly, ClientBuild);
            var assembly = fixture.LoadStripped();
            var serviceType = assembly.GetType(MainAssembly + ".ServerOnlyService", true);
            var plainType = assembly.GetType(MainAssembly + ".ServerOnlyPlain", true);

            var warnings = CollectFixtureWarnings(() =>
            {
                var first = Activator.CreateInstance(serviceType);
                var second = Activator.CreateInstance(serviceType);
                Assert.That(serviceType.GetMethod("Compute")!.Invoke(first, null), Is.EqualTo(0));
                Assert.That(serviceType.GetField("StaticText")!.GetValue(null), Is.Null, "static field initializers are stripped");
                Assert.That(serviceType.GetField("InstanceBlob")!.GetValue(second), Is.Null, "instance field initializers are stripped");
                Assert.That(plainType.GetMethod("ComputeStatic")!.Invoke(null, null), Is.EqualTo(0));
            });

            Assert.That(warnings, Has.Count.EqualTo(2));
            Assert.That(warnings, Has.Exactly(1).StartsWith($"{MainAssembly}.ServerOnlyService is {ServerAttribute}, so all its code was stripped from this client build"));
            Assert.That(warnings, Has.Exactly(1).StartsWith($"{MainAssembly}.ServerOnlyPlain is {ServerAttribute}, so all its code was stripped from this client build"));
        }

        [Test]
        public void StrippingKeepsTheElympicsVarLayoutOfComponents()
        {
            using var original = new StrippedFixture(MainAssembly, KeepServerCodeBuild);
            Assert.That(original.Result, Is.Null);
            using var stripped = new StrippedFixture(MainAssembly, ClientBuild);
            var originalVars = DescribeElympicsVars(original.LoadStripped().GetType(MainAssembly + ".ParityBehaviour", true));
            var strippedVars = DescribeElympicsVars(stripped.LoadStripped().GetType(MainAssembly + ".ParityBehaviour", true));
            Assert.That(originalVars, Has.Count.EqualTo(3), string.Join("\n", originalVars));
            Assert.That(strippedVars, Is.EqualTo(originalVars));
        }

        private string[] FormatStrippedBody(string typeName, string methodName) => BuildOnlyIl.FormatBody(_client.GetStrippedMethod(typeName, methodName));

        private static IEnumerable<string> CreateMethodReport(string member, bool serverSide, bool asError) =>
            CreateReport(nameof(BuildOnlyStubs.ReportStrippedMethodCall), MainAssembly + "." + member, serverSide, asError);

        private static IEnumerable<string> CreateTypeReport(string type) =>
            CreateReport(nameof(BuildOnlyStubs.ReportStrippedTypeUse), MainAssembly + "." + type, true, false);

        private static IEnumerable<string> CreateReport(string reportMethod, string name, bool serverSide, bool asError) => new[]
        {
            "ldsflda " + BuildOnlyIl.Flag,
            "ldstr \"" + name + "\"",
            serverSide ? "ldc.i4.1" : "ldc.i4.0",
            asError ? "ldc.i4.1" : "ldc.i4.0",
            "call BuildOnlyStubs::" + reportMethod,
        };

        private static IEnumerable<string> CreateNames(string assemblyName, params string[] names) => names.Select(name => assemblyName + "." + name);

        private static byte[] CreateBlob(byte last) => new byte[] { 69, 76, 89, 77, 80, 73, 67, 83, 95, 66, 76, 79, 66, 95, 83, last };

        private static List<string> CollectFixtureWarnings(Action action)
        {
            var warnings = new List<string>();
            void CollectMessage(string condition, string stackTrace, LogType type)
            {
                if (type == LogType.Warning && condition.StartsWith(MainAssembly + ".", StringComparison.Ordinal))
                    warnings.Add(condition);
            }

            Application.logMessageReceived += CollectMessage;
            try
            {
                action();
            }
            finally
            {
                Application.logMessageReceived -= CollectMessage;
            }
            return warnings;
        }

        /// <summary>The <see cref="ElympicsVar"/> fields a fresh component exposes to <c>ElympicsBehaviour</c>, which collects them the same way.</summary>
        private static List<string> DescribeElympicsVars(Type componentType)
        {
            var component = Activator.CreateInstance(componentType);
            var lines = new List<string>();
            foreach (var field in componentType.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
            {
                if (!typeof(ElympicsVar).IsAssignableFrom(field.FieldType))
                    continue;
                var value = (ElympicsVar?)field.GetValue(component);
                var state = value switch
                {
                    null => "null",
                    ElympicsInt number => $"int {number.Value}",
                    ElympicsBool flag => $"bool {flag.Value}",
                    ElympicsArray<ElympicsInt> array => $"array of {array.Values.Count}: {string.Join(",", array.Values.Select(item => item.Value))}",
                    _ => value.GetType().FullName,
                };
                lines.Add($"{field.Name}: {field.FieldType.FullName}, {state}, synchronized {value?.EnabledSynchronization}");
            }
            return lines;
        }
    }
}
