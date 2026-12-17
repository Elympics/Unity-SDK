using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using Elympics.ElympicsSystems;
using Elympics.Replication;
using Elympics.SnapshotAnalysis;
using Elympics.SnapshotAnalysis.Retrievers;
using Elympics.Tests.SnapshotAnalysis.Formats;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace Elympics.Tests.SnapshotAnalysis
{
    [TestFixture]
    [Category("Core")]
    public class ReplayServerTests
    {
        private const int MaxPlayers = 2;
        private const int LastTick = 40;
        private const long GameStartTick = 5;
        private const int NetworkId = 1;
        private const float PlaySpeed = 60f;
        private const long PingTick = 15;
        private const long IgnoredPingTick = 16;
        private const long ConnectTick = 10;
        private const long EndGameTick = 12;
        private const long TamperedTick = 20;
        private const long DisconnectTick = 21;
        private const long InstallFailTick = 25;
        private const long RepeatedTick = 22;
        private const long RecordedDifferenceTick = 18;

        private GameObject _counterObject;
        private GameObject _serverObject;
        private GameObject _clientObject;
        private ServerCounter _counter;
        private ElympicsGameConfig _config;
        private ElympicsServer _server;
        private ReplayResimulationLoop _loop;
        private CapturingManipulator _manipulator;
        private CapturingSink _sink;
        private string _reportPath;
        private string _blockingFile;
        private readonly Dictionary<long, byte[]> _states = new();
        private List<ElympicsBehaviourMetadata> _metadata;
        private FactoryState _factory;
        private IReplayEditorHost _previousHost;
        private ElympicsProcessGlobals _globals;
        private readonly List<bool> _exits = new();

        [SetUp]
        public void SetUp()
        {
            _globals = ElympicsProcessGlobals.Capture();
            _config = ScriptableObject.CreateInstance<ElympicsGameConfig>();
            _config.maxPlayers = MaxPlayers;
            ElympicsWorld.Current = new ElympicsWorld(MaxPlayers);
            RecordStates(-1);
            ElympicsWorld.Current = new ElympicsWorld(MaxPlayers);
            _counterObject = CreateCounterObject(out _counter);
            _manipulator = new CapturingManipulator();
            _sink = new CapturingSink();
            _reportPath = Path.Combine(Application.temporaryCachePath, $"replay-server-test-{Guid.NewGuid():N}.json");
            _previousHost = ReplayControllerHooks.Host;
            ReplayControllerHooks.Host = new TestEditorHost(_manipulator);
        }

        [TearDown]
        public void TearDown()
        {
            ReplayControllerHooks.Host = _previousHost;
            _globals.Restore();
            if (_serverObject != null)
                Object.DestroyImmediate(_serverObject);
            if (_clientObject != null)
                Object.DestroyImmediate(_clientObject);
            Object.DestroyImmediate(_counterObject);
            Object.DestroyImmediate(_config);
            ElympicsBehavioursManager.ResetStatics();
            ElympicsWorld.Current = null;
            if (File.Exists(_reportPath))
                File.Delete(_reportPath);
            if (_blockingFile != null)
                File.Delete(_blockingFile);
        }

        [UnityTest]
        public IEnumerator ADeterministicRecordingReplaysWithoutDivergence()
        {
            var replay = CreateReplay();
            StartServer(replay);

            yield return PlayUntilFinished();

            Assert.That(_loop.Report.DivergenceCount, Is.EqualTo(0));
            Assert.That(_loop.Report.TicksSimulated, Is.EqualTo(LastTick + 1));
            Assert.That(_counter.Sum.Value, Is.EqualTo(CalculateExpectedSum(LastTick)));
            Assert.That(_server.IsReplay, Is.True);
            Assert.That(_server.Replay, Is.Not.Null);
            Assert.That(_server.Replay.Speed, Is.EqualTo(1.0));
            Assert.That(_sink.MatchEndedCount, Is.EqualTo(1));
            var report = ReadReport();
            Assert.That(report.divergences, Is.Empty);
            Assert.That(report.firstDivergentTick, Is.EqualTo(-1));
            Assert.That(report.ticksSimulated, Is.EqualTo(LastTick + 1));
            Assert.That(report.replay.complete, Is.True);
            Assert.That(_sink.FailureMessage, Is.Null);
            Assert.That(_counter.ServerInits, Has.Count.EqualTo(1));
            Assert.That(_counter.ServerInits[0], Is.EqualTo(replay.InitData.PlayerData.Select(x => (int)x.Player)));
        }

        [UnityTest]
        public IEnumerator AReportThatCannotBeWrittenFailsTheMatchBeforeItEnds()
        {
            _blockingFile = _reportPath;
            File.WriteAllText(_blockingFile, string.Empty);
            _reportPath = Path.Combine(_blockingFile, "report.json");
            StartServer(CreateReplay());
            LogAssert.Expect(LogType.Error, new Regex("Could not write the replay divergence report"));

            yield return PlayUntilFinished();

            Assert.That(_sink.MatchEndedCount, Is.EqualTo(1));
            Assert.That(_sink.FailureMessage, Does.Contain("report"));
            Assert.That(_sink.FailedBeforeEnd, Is.True);
        }

        [UnityTest]
        public IEnumerator AReportThatCannotBeFormattedFailsTheMatchAndStillEndsIt()
        {
            StartServer(CreateReplay());
            _loop.BeforeReportWrite = () => throw new InvalidOperationException("report broke");
            LogAssert.Expect(LogType.Exception, new Regex("report broke"));

            yield return PlayUntilFinished();

            Assert.That(_sink.MatchEndedCount, Is.EqualTo(1));
            Assert.That(_sink.FailureMessage, Does.Contain("report"));
            Assert.That(_sink.FailedBeforeEnd, Is.True);
        }

        [UnityTest]
        public IEnumerator AGameExceptionIsReportedAtItsTickAndTheReplayCarriesOn()
        {
            _counter.ThrowAtTick = TamperedTick;
            StartServer(CreateReplay());
            LogAssert.Expect(LogType.Warning, new Regex($"tick {TamperedTick}: network id -1 .*exception"));
            LogAssert.Expect(LogType.Exception, new Regex("game broke"));

            yield return PlayUntilFinished();

            Assert.That(_loop.Report.TicksSimulated, Is.EqualTo(LastTick + 1));
            Assert.That(_sink.MatchEndedCount, Is.EqualTo(1));
            Assert.That(_loop.Report.FirstDivergentTick, Is.EqualTo(TamperedTick));
            var report = ReadReport();
            Assert.That(report.firstDivergentTick, Is.EqualTo(TamperedTick));
            Assert.That(report.divergences, Has.Count.EqualTo(1));
            Assert.That(report.divergences[0].tick, Is.EqualTo(TamperedTick));
            Assert.That(report.divergences[0].field, Is.EqualTo(ReplayDivergenceReport.ExceptionField));
            Assert.That(report.divergences[0].component, Is.EqualTo(nameof(InvalidOperationException)));
            Assert.That(report.divergences[0].resimulated, Is.EqualTo("game broke"));
            Assert.That(_counter.Sum.Value, Is.EqualTo(CalculateExpectedSum(LastTick)));
        }

        [UnityTest]
        public IEnumerator AnExceptionTypeIsReportedOnceAndEveryThrowIsCounted()
        {
            _counter.ThrowAtTick = TamperedTick;
            _counter.ThrowAgainAtTick = TamperedTick + 1;
            StartServer(CreateReplay());
            LogAssert.Expect(LogType.Warning, new Regex($"tick {TamperedTick}: network id -1 .*exception"));
            LogAssert.Expect(LogType.Exception, new Regex("game broke"));

            yield return PlayUntilFinished();

            Assert.That(_loop.Report.ExceptionCount, Is.EqualTo(2));
            Assert.That(_loop.Report.FormatSummary(), Does.Contain(", game exceptions: 2."));
            var report = ReadReport();
            Assert.That(report.gameExceptions, Is.EqualTo(2));
            Assert.That(report.divergences, Has.Count.EqualTo(1));
            Assert.That(report.divergences[0].tick, Is.EqualTo(TamperedTick));
            Assert.That(_loop.Report.BehavioursDiverged, Is.EqualTo(0));
        }

        [UnityTest]
        public IEnumerator ATamperedFieldIsReportedAtItsTickOnce()
        {
            RerecordStates(TamperedTick);
            StartServer(CreateReplay());
            LogAssert.Expect(LogType.Warning, new Regex($"tick {TamperedTick}: network id {NetworkId} .*Sum"));

            yield return PlayUntilFinished();

            Assert.That(_loop.Report.DivergenceCount, Is.EqualTo(1));
            Assert.That(_loop.Report.BehavioursDiverged, Is.EqualTo(1));
            Assert.That(_loop.Report.FirstDivergentTick, Is.EqualTo(TamperedTick));
            var report = ReadReport();
            Assert.That(report.firstDivergentTick, Is.EqualTo(TamperedTick));
            Assert.That(report.divergences, Has.Count.EqualTo(1));
            Assert.That(report.divergences[0].tick, Is.EqualTo(TamperedTick));
            Assert.That(report.divergences[0].field, Is.EqualTo(nameof(ServerCounter.Sum)));
            Assert.That(report.divergences[0].networkId, Is.EqualTo(NetworkId));
            Assert.That(report.divergences[0].resimulated, Is.EqualTo(CalculateExpectedSum(TamperedTick).ToString()));
            Assert.That(report.divergences[0].recorded, Is.EqualTo((CalculateExpectedSum(TamperedTick) + 1000).ToString()));
        }

        [UnityTest]
        public IEnumerator RecordedCallbacksAndInvokedRpcsRunAtTheirTickAndIgnoredRpcsDoNot()
        {
            StartServer(CreateReplayWithLogs());

            yield return PlayUntilFinished();

            Assert.That(_counter.Connected, Is.EqualTo(new[] { (ConnectTick, 1) }));
            Assert.That(_counter.Disconnected, Is.EqualTo(new[] { (DisconnectTick, 1) }));
            Assert.That(_counter.Pings, Is.EqualTo(new[] { (PingTick, 77) }));
            Assert.That(_loop.Report.DivergenceCount, Is.EqualTo(0));
        }

        [UnityTest]
        public IEnumerator GameCodeEndGameOnlyGetsReported()
        {
            _counter.EndGameAtTick = EndGameTick;
            _counter.AnnounceAtTick = EndGameTick;
            StartServer(CreateReplay());

            yield return PlayUntilFinished();

            Assert.That(_loop.Report.GameCodeEndGameTick, Is.EqualTo(EndGameTick));
            Assert.That(_loop.Report.TicksSimulated, Is.EqualTo(LastTick + 1));
            Assert.That(_sink.MatchEndedCount, Is.EqualTo(1));
            Assert.That(ReadReport().ignoredEndGame.tick, Is.EqualTo(EndGameTick));
        }

        [UnityTest]
        public IEnumerator SeekInstallsTheRecordedTickAndContinuesFromTheNextOne()
        {
            StartServer(CreateReplay());
            yield return PlayUntil(() => _loop.Tick >= 30);
            _manipulator.Client.SetIsPlaying(false);
            yield return null;
            var simulatedBefore = _loop.Report.TicksSimulated;

            _manipulator.Client.JumpToTick(10);

            Assert.That(_counter.Sum.Value, Is.EqualTo(CalculateExpectedSum(10)));
            Assert.That(_loop.Tick, Is.EqualTo(11));
            _manipulator.Client.SetIsPlaying(true);
            yield return PlayUntilFinished();

            Assert.That(_loop.Report.DivergenceCount, Is.EqualTo(0));
            Assert.That(_loop.Report.TicksSimulated, Is.GreaterThan(simulatedBefore));
            Assert.That(_counter.Sum.Value, Is.EqualTo(CalculateExpectedSum(LastTick)));
        }

        [UnityTest]
        public IEnumerator SeekBeforeTheLoopStartsInstallsTheTickWhilePaused()
        {
            StartServer(CreateReplay());
            _manipulator.Client.SetIsPlaying(false);
            yield return WaitUntilInitialized();

            _manipulator.Client.JumpToTick(10);

            Assert.That(_counter.Sum.Value, Is.EqualTo(CalculateExpectedSum(10)));
            Assert.That(_loop.Tick, Is.EqualTo(11));
            Assert.That(_loop.Report.TicksSimulated, Is.EqualTo(0));
            _manipulator.Client.SetIsPlaying(true);
            yield return PlayUntilFinished();

            Assert.That(_loop.Report.DivergenceCount, Is.EqualTo(0));
            Assert.That(_counter.Sum.Value, Is.EqualTo(CalculateExpectedSum(LastTick)));
        }

        [UnityTest]
        public IEnumerator SeekAfterInitializationReplacesASeekMadeBeforeIt()
        {
            StartServer(CreateReplay());
            _manipulator.Client.SetIsPlaying(false);
            Assert.That(_server.Initialized, Is.False);
            _manipulator.Client.JumpToTick(20);
            yield return WaitUntilInitialized();

            _manipulator.Client.JumpToTick(10);
            _manipulator.Client.SetIsPlaying(true);
            yield return PlayUntilFinished();

            Assert.That(_loop.Report.TicksSimulated, Is.EqualTo(LastTick - 10));
            Assert.That(_loop.Report.DivergenceCount, Is.EqualTo(0));
        }

        [UnityTest]
        public IEnumerator SeekToTheLastTickFinishesWithoutSimulatingAnotherTick()
        {
            StartServer(CreateReplay());
            yield return WaitUntilInitialized();
            _manipulator.Client.SetIsPlaying(false);
            yield return null;
            var simulatedBefore = _loop.Report.TicksSimulated;

            _manipulator.Client.JumpToTick(LastTick);
            _manipulator.Client.SetIsPlaying(true);
            yield return null;
            yield return null;

            Assert.That(_loop.Finished, Is.True);
            Assert.That(_loop.Report.TicksSimulated, Is.EqualTo(simulatedBefore));
            Assert.That(_counter.Sum.Value, Is.EqualTo(CalculateExpectedSum(LastTick)));
            Assert.That(_sink.MatchEndedCount, Is.EqualTo(1));
        }

        [UnityTest]
        public IEnumerator SeekingToTheLastTickOfAFinishedReplayDoesNotEndTheMatchAgain()
        {
            StartServer(CreateReplay());
            yield return PlayUntilFinished();

            _manipulator.Client.JumpToTick(LastTick);
            yield return null;

            Assert.That(_loop.Finished, Is.True);
            Assert.That(_sink.MatchEndedCount, Is.EqualTo(1));
        }

#if UNITY_EDITOR
        [UnityTest]
        public IEnumerator StateValuesListTheInstalledTicksVariables()
        {
            StartServer(CreateReplay());
            yield return PlayUntil(() => _loop.Tick >= 30);
            _manipulator.Client.SetIsPlaying(false);
            yield return null;

            _manipulator.Client.JumpToTick(10);
            var builder = new System.Text.StringBuilder();
            _counter.ElympicsBehaviour.AppendStateValues(builder);

            Assert.That(builder.ToString(), Does.Contain($"- {nameof(ServerCounter.Sum)} = {CalculateExpectedSum(10)}"));
        }
#endif

        [UnityTest]
        public IEnumerator TheRecordedTickIsAnnouncedToTheManipulator()
        {
            StartServer(CreateReplay());

            yield return PlayUntilFinished();

            Assert.That(_manipulator.LastTick, Is.EqualTo(LastTick));
        }

        [UnityTest]
        public IEnumerator Format020RecordingStillPlaysInTheServerRole()
        {
            StartServer(CreateReplay().ToFormat_0_2_0());

            yield return PlayUntilFinished();

            Assert.That(_loop.Report.TicksSimulated, Is.EqualTo(LastTick + 1));
            Assert.That(_loop.Report.DivergenceCount, Is.EqualTo(0));
            Assert.That(ReadReport().replay.hasRpcLogs, Is.False);
        }

        [UnityTest]
        public IEnumerator TheGameStartHandlerRunsOnceAtTheStartTickAndAgainAfterASeekBeforeIt()
        {
            StartServer(CreateReplay());
            yield return PlayUntilFinished();
            Assert.That(_counter.GameStarts, Is.EqualTo(new[] { GameStartTick }));
            _manipulator.Client.SetIsPlaying(false);
            yield return null;

            _manipulator.Client.JumpToTick(2);
            _manipulator.Client.SetIsPlaying(true);
            yield return PlayUntilFinished();

            Assert.That(_counter.GameStarts, Is.EqualTo(new[] { GameStartTick, GameStartTick }));
            Assert.That(_loop.Report.DivergenceCount, Is.EqualTo(0));
        }

        [UnityTest]
        public IEnumerator ALegacyRecordingRepeatsTheLastInputOnATickWithoutOne()
        {
            RerecordStates(-1, RepeatedTick);
            _counter.InputAbsenceTicks = 1;
            var replay = CreateReplay();
            replay.AppliedInputsByTick[(RepeatedTick, 0)] = new AppliedInput { Input = replay.AppliedInputsByTick[(RepeatedTick - 1, 0)].Input, IsRepeated = true };
            StartServer(replay.ToFormat_0_2_0());

            yield return PlayUntilFinished();

            Assert.That(_loop.Report.DivergenceCount, Is.EqualTo(0));
            Assert.That(_counter.Sum.Value, Is.EqualTo(CalculateExpectedSum(LastTick) + CalculateInputValue(RepeatedTick - 1) - CalculateInputValue(RepeatedTick)));
        }

        [UnityTest]
        public IEnumerator ARecordedTickWithADifferentFactoryIsReportedOnce()
        {
            var replay = CreateReplay();
            var part = new FactoryPartState(3, new DynamicElympicsBehaviourInstancesDataState(0, new Dictionary<int, DynamicElympicsBehaviourInstanceData>()));
            replay.Snapshots[RecordedDifferenceTick].Factory = new FactoryState(new Dictionary<int, FactoryPartState> { { 0, part } });
            StartServer(replay);
            LogAssert.Expect(LogType.Warning, new Regex($"tick {RecordedDifferenceTick}: network id -1 .*factory"));

            yield return PlayUntilFinished();

            var report = ReadReport();
            Assert.That(report.divergences, Has.Count.EqualTo(1));
            Assert.That(report.divergences[0].field, Is.EqualTo(ReplayDivergenceReport.FactoryField));
            Assert.That(report.divergences[0].tick, Is.EqualTo(RecordedDifferenceTick));
        }

        [UnityTest]
        public IEnumerator ARecordedSnapshotWithoutABehaviourIsReportedAsMissing()
        {
            var replay = CreateReplay();
            replay.Snapshots[RecordedDifferenceTick].Data = new Dictionary<int, byte[]>();
            StartServer(replay);
            LogAssert.Expect(LogType.Warning, new Regex($"tick {RecordedDifferenceTick}: network id {NetworkId} .*\\(missing\\)"));

            yield return PlayUntilFinished();

            var report = ReadReport();
            Assert.That(report.divergences, Has.Count.EqualTo(1));
            Assert.That(report.divergences[0].field, Is.EqualTo(ReplayDivergenceReport.MissingField));
            Assert.That(report.divergences[0].resimulated, Is.EqualTo("present"));
            Assert.That(report.divergences[0].recorded, Is.EqualTo("absent"));
        }

        [UnityTest]
        [Timeout(30000)]
        public IEnumerator ARecordedStateThatCannotBeInstalledStopsTheReplayAtItsTickAndFailsTheExit()
        {
            var replay = CreateReplay();
            replay.Snapshots[InstallFailTick].Data = new Dictionary<int, byte[]> { { NetworkId, _states[InstallFailTick].Take(2).ToArray() } };
            _counter.ThrowOnApplyAtTick = InstallFailTick;
            StartServer(replay, true);
            LogAssert.Expect(LogType.Warning, new Regex($"tick {InstallFailTick}: network id {NetworkId} .*\\(layout\\)"));
            LogAssert.Expect(LogType.Warning, new Regex($"tick {InstallFailTick}: network id -1 .*\\(install\\)"));
            LogAssert.Expect(LogType.Error, new Regex("This process runs only the match"));

            yield return PlayUntilFinished();
            for (var i = 0; i < 5; i++)
                yield return null;

            var report = ReadReport();
            Assert.That(report.divergences.Select(x => x.field), Is.EquivalentTo(new[] { ReplayDivergenceReport.LayoutField, ReplayDivergenceReport.InstallField }));
            Assert.That(report.divergences.All(x => x.tick == InstallFailTick), Is.True);
            Assert.That(report.firstDivergentTick, Is.EqualTo(InstallFailTick));
            Assert.That(report.ticksSimulated, Is.EqualTo(InstallFailTick + 1));
            Assert.That(report.gameExceptions, Is.EqualTo(0));
            Assert.That(_loop.Tick, Is.EqualTo(InstallFailTick));
            Assert.That(_exits, Is.EqualTo(new[] { true }));
            Assert.That(_sink.MatchEndedCount, Is.EqualTo(1));
            Assert.That(_sink.FailedBeforeEnd, Is.True);
            Assert.That(_sink.FailureMessage, Does.Contain($"tick {InstallFailTick}"));

            LogAssert.Expect(LogType.Warning, new Regex("ignores jumps"));
            _manipulator.Client.JumpToTick(5);
            _manipulator.Client.JumpToTick(6);
            yield return null;

            Assert.That(_loop.Tick, Is.EqualTo(InstallFailTick));
            Assert.That(_loop.Report.TicksSimulated, Is.EqualTo(InstallFailTick + 1));
            Assert.That(_sink.MatchEndedCount, Is.EqualTo(1));
            Assert.That(_exits, Has.Count.EqualTo(1));
        }

        private void RerecordStates(long tamperedTick, long repeatedTick = -1)
        {
            Object.DestroyImmediate(_counterObject);
            ElympicsWorld.Current = new ElympicsWorld(MaxPlayers);
            RecordStates(tamperedTick, repeatedTick);
            ElympicsWorld.Current = new ElympicsWorld(MaxPlayers);
            _counterObject = CreateCounterObject(out _counter);
        }

        private IEnumerator PlayUntilFinished(float timeoutSeconds = 10f)
        {
            yield return PlayUntil(() => _loop.Finished, timeoutSeconds);
        }

        private IEnumerator PlayUntil(Func<bool> condition, float timeoutSeconds = 10f)
        {
            yield return WaitUntilInitialized();
            _loop.SetSpeed(PlaySpeed);
            var end = Time.realtimeSinceStartup + timeoutSeconds;
            while (!condition() && Time.realtimeSinceStartup < end)
                yield return null;
            Assert.That(condition(), Is.True, "replay did not reach the expected point in time");
        }

        private IEnumerator WaitUntilInitialized()
        {
            var end = Time.realtimeSinceStartup + 5f;
            while (!_server.Initialized && Time.realtimeSinceStartup < end)
                yield return null;
            Assert.That(_server.Initialized, Is.True);
        }

        private void StartServer(SnapshotReplayData replay, bool exitsLikeABatchProcess = false)
        {
            _serverObject = new GameObject("Elympics Server", typeof(ElympicsServer), typeof(ElympicsBehavioursManager), typeof(ElympicsFactory));
            _clientObject = new GameObject("Elympics Client", typeof(ElympicsClient));
            typeof(ElympicsBase).GetField("linkedLogic", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(_clientObject.GetComponent<ElympicsClient>(), Array.Empty<GameObject>());
            _server = _serverObject.GetComponent<ElympicsServer>();
            var manager = _serverObject.GetComponent<ElympicsBehavioursManager>();
            manager.factory = _serverObject.GetComponent<ElympicsFactory>();
            var registry = ScriptableObject.CreateInstance<ElympicsPrefabRegistry>();
            registry.SetContents(Array.Empty<ElympicsPrefabRegistry.Entry>(), new Hash128(1, 2, 3, 4), 1);
            _server.PrefabRegistry = registry;
            var initializer = new ReplayServerInitializer(new InMemoryRetriever(replay), _reportPath) { LifecycleSink = exitsLikeABatchProcess ? new ExitAfterMatchSink((_, isError) => _exits.Add(isError), _sink) : _sink };
            initializer.Initialize(_clientObject.GetComponent<ElympicsClient>(), _server, _config, manager);
            _loop = (ReplayResimulationLoop)_manipulator.Client;
            SetRpcMethodId(replay);
        }

        private void SetRpcMethodId(SnapshotReplayData replay)
        {
            var methodId = _counterObject.GetComponent<ElympicsBehaviour>().RpcMethods.GetIdOf(new RpcMethod(typeof(ServerCounter).GetMethod(nameof(ServerCounter.Ping)), _counter));
            foreach (var message in (replay.ReceivedRpcPackets ?? Array.Empty<ReceivedRpcPacketRecord>()).SelectMany(x => x.Messages))
                message.MethodId = methodId;
        }

        private static int CalculateInputValue(long tick) => (int)(tick % 7) + 1;

        private static int CalculateExpectedSum(long tick)
        {
            var sum = 0;
            for (var t = GameStartTick; t <= tick; t++)
                sum += CalculateInputValue(t);
            return sum;
        }

        private static GameObject CreateCounterObject(out ServerCounter counter)
        {
            var counterObject = new GameObject("Counter", typeof(ElympicsBehaviour));
            var behaviour = counterObject.GetComponent<ElympicsBehaviour>();
            behaviour.NetworkId = NetworkId;
            behaviour.predictableFor = ElympicsPlayer.All;
            counter = counterObject.AddComponent<ServerCounter>();
            return counterObject;
        }

        private void RecordStates(long tamperedTick, long repeatedTick = -1)
        {
            var recorded = CreateCounterObject(out var recordedCounter);
            var host = new GameObject("Recorder", typeof(ElympicsClient), typeof(ElympicsBehavioursManager), typeof(ElympicsFactory));
            try
            {
                var manager = host.GetComponent<ElympicsBehavioursManager>();
                manager.factory = host.GetComponent<ElympicsFactory>();
                var client = host.GetComponent<ElympicsClient>();
                client.InitializeInternal(_config, new PendingMatchConnectClient(), new FakeMatchClient(), new InitialMatchPlayerDataGuid { Player = ElympicsPlayer.FromIndex(0) }, manager, MaxPlayers);
                for (var tick = 0L; tick <= LastTick; tick++)
                {
                    recordedCounter.Ticks.Value = (int)tick + 1;
                    var repeatedShift = repeatedTick >= 0 && tick >= repeatedTick ? CalculateInputValue(repeatedTick - 1) - CalculateInputValue(repeatedTick) : 0;
                    recordedCounter.Sum.Value = CalculateExpectedSum(tick) + repeatedShift + (tick == tamperedTick ? 1000 : 0);
                    manager.CommitVars();
                    var snapshot = manager.GetLocalSnapshot();
                    _states[tick] = snapshot.Data[NetworkId];
                    _factory = snapshot.Factory;
                    if (tick == 0)
                        _metadata = manager.AddMetadataToSnapshot(snapshot).Metadata;
                }
            }
            finally
            {
                Object.DestroyImmediate(host);
                Object.DestroyImmediate(recorded);
            }
        }

        private SnapshotReplayData CreateReplayWithLogs()
        {
            var replay = CreateReplay();
            var first = CreateRpcMessage(77, PingTick);
            var second = CreateRpcMessage(88, IgnoredPingTick);
            return new SnapshotReplayData
            {
                InitData = replay.InitData,
                Snapshots = replay.Snapshots,
                GameStartTick = replay.GameStartTick,
                AppliedInputs = replay.AppliedInputs,
                ReceivedInputPackets = replay.ReceivedInputPackets,
                ReceivedRpcPackets = new[]
                {
                    new ReceivedRpcPacketRecord { Player = 0, Channel = ReplayChannel.Reliable, Ordinal = 0, ArrivalTick = PingTick - 1, Messages = new[] { first }, Outcomes = new[] { ReceivedRpcOutcome.Queued } },
                    new ReceivedRpcPacketRecord { Player = 0, Channel = ReplayChannel.Reliable, Ordinal = 1, ArrivalTick = IgnoredPingTick - 1, Messages = new[] { second }, Outcomes = new[] { ReceivedRpcOutcome.Queued } },
                },
                InvokedRpcs = new[]
                {
                    new RpcInvokeRecord { Tick = PingTick, Player = 0, Channel = ReplayChannel.Reliable, Ordinal = 0, IndexInPacket = 0, Outcome = RpcInvokeOutcome.Invoked },
                    new RpcInvokeRecord { Tick = IgnoredPingTick, Player = 0, Channel = ReplayChannel.Reliable, Ordinal = 1, IndexInPacket = 0, Outcome = RpcInvokeOutcome.Ignored },
                },
                SentRpcs = replay.SentRpcs,
                DispatchedCallbacks = new[]
                {
                    new DispatchedCallbackRecord { Tick = ConnectTick, Kind = ReplayCallbackKind.PlayerConnected, Player = 1 },
                    new DispatchedCallbackRecord { Tick = DisconnectTick, Kind = ReplayCallbackKind.PlayerDisconnected, Player = 1 },
                },
                SentSnapshots = replay.SentSnapshots,
                AppliedInputsByTick = replay.AppliedInputsByTick,
            };
        }

        private static ElympicsRpcMessage CreateRpcMessage(int value, long tick) => new()
        {
            NetworkId = NetworkId,
            Arguments = new object[] { value },
            Sender = 0,
            SentOnTick = tick,
            ExecuteNotBeforeTick = tick,
        };

        private SnapshotReplayData CreateReplay()
        {
            var players = ReplayFixture_0_2_0.CreatePlayers();
            foreach (var player in players)
                player.IsBot = false;
            var collectorData = new CollectorMatchData { MatchId = Guid.NewGuid(), CustomMatchmakingData = new Dictionary<string, string> { { TournamentConst.SeedKey, "12345" } } };
            var initData = new SnapshotSaverInitData("0.3.0", "test", "test", "1", MaxPlayers, "test", 1f / 30, collectorData, Array.Empty<byte>(), players);
            var startUtc = new DateTime(2026, 12, 14, 12, 0, 0, DateTimeKind.Utc);
            var snapshots = new Dictionary<long, ElympicsSnapshotWithMetadata>();
            var inputs = new Dictionary<(long Tick, int Player), AppliedInput>();
            for (var tick = 0L; tick <= LastTick; tick++)
            {
                snapshots[tick] = new ElympicsSnapshotWithMetadata(tick, startUtc.AddMilliseconds(tick * 33), _factory,
                    new Dictionary<int, byte[]> { { NetworkId, _states[tick] } },
                    new Dictionary<int, TickToPlayerInput>(),
                    startUtc.AddMilliseconds(tick * 33 + 3),
                    _metadata.Select(x => x).ToList());
                if (tick < GameStartTick)
                    continue;
                inputs[(tick, 0)] = new AppliedInput
                {
                    Input = new ElympicsInput
                    {
                        Tick = tick,
                        Player = ElympicsPlayer.FromIndex(0),
                        Data = new List<KeyValuePair<int, byte[]>> { new(NetworkId, BitConverter.GetBytes(CalculateInputValue(tick))) },
                    },
                };
            }
            return new SnapshotReplayData
            {
                InitData = initData,
                Snapshots = snapshots,
                GameStartTick = GameStartTick,
                AppliedInputs = Array.Empty<AppliedInputRecord>(),
                ReceivedInputPackets = Array.Empty<ReceivedInputPacketRecord>(),
                ReceivedRpcPackets = Array.Empty<ReceivedRpcPacketRecord>(),
                InvokedRpcs = Array.Empty<RpcInvokeRecord>(),
                SentRpcs = Array.Empty<SentRpcRecord>(),
                DispatchedCallbacks = Array.Empty<DispatchedCallbackRecord>(),
                SentSnapshots = Array.Empty<SentSnapshotRecord>(),
                AppliedInputsByTick = inputs,
            };
        }

        private sealed class InMemoryRetriever : SnapshotAnalysisRetriever
        {
            public InMemoryRetriever(SnapshotReplayData replay) => Replay = replay;
        }

        private sealed class CapturingManipulator : IReplayManipulator
        {
            public IReplayManipulatorClient Client { get; private set; }
            public long LastTick { get; private set; } = -1;

            public void LoadReplay(IReplayManipulatorClient replayClient, SnapshotReplayData replay) => Client = replayClient;
            public void UnloadReplay() { }
            public void SetCurrentTick(long tick) => LastTick = tick;
        }

        private ReplayDivergenceReport.ReportData ReadReport() => JsonUtility.FromJson<ReplayDivergenceReport.ReportData>(File.ReadAllText(_reportPath));

        private sealed class TestEditorHost : IReplayEditorHost
        {
            private readonly IReplayManipulator _manipulator;

            public TestEditorHost(IReplayManipulator manipulator) => _manipulator = manipulator;

            public IReplayManipulator GetManipulator() => _manipulator;
            public bool UseServerView => false;
        }

        private sealed class CapturingSink : IElympicsMatchLifecycleSink
        {
            public int MatchEndedCount { get; private set; }
            public string FailureMessage { get; private set; }
            public bool FailedBeforeEnd { get; private set; }

            public void SceneInitializationFailed(ElympicsLaunchErrorCode code, string message) { }
            public void MatchJoined() { }
            public void JoinFailed(string message) { }
            public void MatchEnded(Guid matchId)
            {
                FailedBeforeEnd = FailureMessage != null;
                MatchEndedCount++;
            }
            public void Disconnected(bool byServer) { }
            public void MatchFailed(string message) => FailureMessage = message;
        }

        private sealed class ServerCounter : ElympicsMonoBehaviour, IUpdatable, IInputHandler, IServerHandlerGuid, IGameStartHandler, IStateSerializationHandler
        {
            public ElympicsInt Ticks = new();
            public ElympicsInt Sum = new();
            public long EndGameAtTick = -1;
            public long AnnounceAtTick = -1;
            public long ThrowAtTick = -1;
            public long ThrowAgainAtTick = -1;
            public int InputAbsenceTicks;
            public long ThrowOnApplyAtTick = -1;
            public List<(long Tick, int Player)> Connected { get; } = new();
            public List<(long Tick, int Value)> Pings { get; } = new();
            public List<(long Tick, int Player)> Disconnected { get; } = new();
            public List<long> GameStarts { get; } = new();
            public List<int[]> ServerInits { get; } = new();

            public void ElympicsUpdate()
            {
                if (Elympics.Tick == ThrowAtTick || Elympics.Tick == ThrowAgainAtTick)
                    throw new InvalidOperationException("game broke");
                Ticks.Value++;
                if (ElympicsBehaviour.TryGetInput(ElympicsPlayer.FromIndex(0), out var reader, InputAbsenceTicks))
                    Sum.Value += reader.ReadInt32();
                if (Elympics.Tick == AnnounceAtTick)
                    Announce();
                if (Elympics.Tick == EndGameAtTick)
                    Elympics.EndGame();
            }

            public void OnInputForClient(IInputWriter inputSerializer) { }
            public void OnInputForBot(IInputWriter inputSerializer) { }
            public void OnServerInit(InitialMatchPlayerDatasGuid initialMatchPlayerDatas) => ServerInits.Add(initialMatchPlayerDatas.Select(x => (int)x.Player).ToArray());
            public void OnPlayerConnected(ElympicsPlayer player) => Connected.Add((Elympics.Tick, (int)player));
            public void OnPlayerDisconnected(ElympicsPlayer player) => Disconnected.Add((Elympics.Tick, (int)player));
            public void OnGameStarted(long startTick) => GameStarts.Add(startTick);
            public void OnPreStateSerialize() { }

            public void OnPostStateDeserialize()
            {
                if (Elympics.Tick == ThrowOnApplyAtTick)
                    throw new InvalidOperationException("state broke");
            }

            [ElympicsRpc(ElympicsRpcDirection.PlayerToServer)]
            public void Ping(int value) => Pings.Add((Elympics.Tick, value));

            [ElympicsRpc(ElympicsRpcDirection.ServerToPlayers)]
            public void Announce() { }
        }
    }
}
