using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Elympics.Communication.Models.Public;
using Elympics.Replication;
using Elympics.SnapshotAnalysis;
using Elympics.SnapshotAnalysis.Serialization;
using Elympics.Tests.SnapshotAnalysis.Formats;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace Elympics.Tests.SnapshotAnalysis
{
    [TestFixture]
    [Category("Core")]
    public partial class ReplayClientTests
    {
        private const int MaxPlayers = 2;
        private const int LastTick = 40;
        private const long GameStartTick = 5;
        private const int NetworkId = 1;
        private const float PlaySpeed = 60f;
        private const long PingTick = 20;
        private const string SecondMatchmakingKey = "mode";
        /// <summary>Several ticks of real time, to show that nothing more happens.</summary>
        private const float SettleSeconds = 0.25f;
        private static readonly byte[] ExternalGameData = { 9, 8, 7 };

        private GameObject _counterObject;
        private GameObject _clientObject;
        private ReplayCounter _counter;
        private ElympicsGameConfig _config;
        private ElympicsClient _client;
        private ReplayMatchClient _matchClient;
        private readonly Dictionary<long, byte[]> _states = new();
        private List<ElympicsBehaviourMetadata> _metadata;
        private FactoryState _factory;

        [SetUp]
        public void SetUp()
        {
            _config = ScriptableObject.CreateInstance<ElympicsGameConfig>();
            _config.maxPlayers = MaxPlayers;
            ElympicsWorld.Current = new ElympicsWorld(MaxPlayers);
            RecordStates();
            ElympicsWorld.Current = new ElympicsWorld(MaxPlayers);
            _counterObject = CreateCounterObject(out _counter);
            ReplayPlayback.ScaleUnityTimeOverride = true;
        }

        [TearDown]
        public void TearDown()
        {
            if (_clientObject != null)
                Object.DestroyImmediate(_clientObject);
            Object.DestroyImmediate(_counterObject);
            Object.DestroyImmediate(_config);
            ReplayPlayback.IsActive = false;
            ReplayPlayback.ScaleUnityTimeOverride = null;
            ReplayController.Release();
            Time.timeScale = 1;
        }

        [Test]
        public void SpeedChangeSetsTimeScaleAndRaisesTheEventOnce()
        {
            StartClient(CreateReplay());
            var raised = new List<double>();
            _client.Replay.SpeedChanged += raised.Add;

            _client.ReplayControl.SetSpeed(2);

            Assert.That(Time.timeScale, Is.EqualTo(2f));
            Assert.That(raised, Is.EqualTo(new[] { 2.0 }));
            Assert.That(_client.Replay.Speed, Is.EqualTo(2.0));
        }

        [Test]
        public void SettingTheSameSpeedAgainRaisesNoEvent()
        {
            StartClient(CreateReplay());
            var raised = new List<double>();
            _client.Replay.SpeedChanged += raised.Add;

            _client.ReplayControl.SetSpeed(2);
            _client.ReplayControl.SetSpeed(2);

            Assert.That(raised, Is.EqualTo(new[] { 2.0 }));
        }

        [Test]
        public void PauseKeepsTimeScaleAtTheSpeed()
        {
            StartClient(CreateReplay());
            _client.ReplayControl.SetSpeed(2);

            _client.ReplayControl.SetIsPlaying(false);

            Assert.That(Time.timeScale, Is.EqualTo(2f));
            Assert.That(_client.Replay.Speed, Is.EqualTo(2.0));
        }

        [Test]
        public void StartingTheReplaySetsTimeScaleToOne()
        {
            Time.timeScale = 0.7f;

            StartClient(CreateReplay());

            Assert.That(Time.timeScale, Is.EqualTo(1f));
        }

        [Test]
        public void TeardownRestoresTheTimeScaleFromBeforeTheReplay()
        {
            Time.timeScale = 0.7f;
            StartClient(CreateReplay());
            _client.ReplayControl.SetSpeed(3);

            Object.DestroyImmediate(_clientObject);

            Assert.That(Time.timeScale, Is.EqualTo(0.7f));
        }

        [Test]
        public void OptingOutLeavesTimeScaleAloneButTheSpeedStillWorks()
        {
            ReplayPlayback.ScaleUnityTimeOverride = false;
            Time.timeScale = 0.7f;
            StartClient(CreateReplay());
            var raised = new List<double>();
            _client.Replay.SpeedChanged += raised.Add;

            _client.ReplayControl.SetSpeed(3);

            Assert.That(Time.timeScale, Is.EqualTo(0.7f));
            Object.DestroyImmediate(_clientObject);

            Assert.That(Time.timeScale, Is.EqualTo(0.7f));
            Assert.That(raised, Is.EqualTo(new[] { 3.0 }));
            Assert.That(_client.Replay.Speed, Is.EqualTo(3.0));
        }

        [Test]
        public void TimeScaleIsCappedAtOneHundred()
        {
            StartClient(CreateReplay());

            _client.ReplayControl.SetSpeed(500);

            Assert.That(Time.timeScale, Is.EqualTo(100f));
            Assert.That(_client.Replay.Speed, Is.EqualTo(500.0));
        }

        [Test]
        public void ThrowingSpeedHandlerIsLoggedAndTheSpeedStillChanges()
        {
            StartClient(CreateReplay());
            _client.Replay.SpeedChanged += _ => throw new InvalidOperationException("speed handler broke");
            LogAssert.Expect(LogType.Exception, new Regex("speed handler broke"));

            Assert.DoesNotThrow(() => _client.ReplayControl.SetSpeed(2));

            Assert.That(_client.Replay.Speed, Is.EqualTo(2.0));
            Assert.That(Time.timeScale, Is.EqualTo(2f));
        }

        [Test]
        public void ReplayIsAvailableToTheGamesInitialize()
        {
            StartClient(CreateReplay());

            Assert.That(_counter.InitializedAsReplay, Is.True);
        }

        [Test]
        public void DestroyingTheClientReleasesItsControllerAndLeavesTimeScaleAlone()
        {
            var controller = CreateController(CreateReplay());
            Time.timeScale = 1f;

            Object.DestroyImmediate(_clientObject);
            var refusal = controller.SetSpeed(3);

            Assert.That(ReplayController.Current, Is.Null);
            Assert.That(refusal, Is.Not.Null);
            Assert.That(Time.timeScale, Is.EqualTo(1f));
        }

        [Test]
        public void ReplayIsNullOutsideReplays()
        {
            _clientObject = new GameObject("Elympics Client", typeof(ElympicsClient));
            var client = _clientObject.GetComponent<ElympicsClient>();

            Assert.That(client.IsReplay, Is.False);
            Assert.That(client.Replay, Is.Null);
        }

        [Test]
        public void TeardownClearsTheReplayPlaybackFlag()
        {
            ReplayPlayback.IsActive = true;

            ElympicsMatchTeardown.ReleaseStatics();

            Assert.That(ReplayPlayback.IsActive, Is.False);
        }

        [UnityTest]
        public IEnumerator RecordedInputsDriveTheSimulationAndNothingIsSent()
        {
            StartClient(CreateReplay());

            yield return PlayUntil(() => _client.Tick >= LastTick);
            yield return null;

            Assert.That(_counter.Ticks.Value, Is.EqualTo(_client.Tick + 1));
            Assert.That(_counter.Sum.Value, Is.EqualTo(CalculateExpectedSum(_client.Tick)));
            Assert.That(_counter.LiveInputRequests, Is.EqualTo(0), "live input must be ignored");
            Assert.That(_matchClient.DiscardedSendCount, Is.EqualTo(0));
            Assert.That(_client.IsReplay, Is.True);
            Assert.That(ReplayPlayback.IsActive, Is.True);
        }

        [UnityTest]
        public IEnumerator ReplayedMatchHasNoCorrections()
        {
            StartClient(CreateReplay());

            yield return PlayUntil(() => _client.Tick >= LastTick);

            Assert.That(_client.Diagnostics.ReplayedCount, Is.EqualTo(0));
            Assert.That(_client.Diagnostics.ReanchoredCount, Is.LessThanOrEqualTo(1));
        }

        [UnityTest]
        public IEnumerator JoinedStartedAndEndedCallbacksFire()
        {
            StartClient(CreateReplay(), ElympicsPlayer.FromIndex(1));

            yield return PlayUntil(() => _counter.EndedCount > 0);

            Assert.That(_counter.Joined, Is.Not.Null);
            Assert.That(_counter.Joined.IsReplay, Is.True);
            Assert.That(_counter.Joined.PlayerInitialDatas.Select(x => x.Nickname), Is.EquivalentTo(new[] { "first", "second" }));
            Assert.That(_counter.Joined.PlayerInitialDatas.Single(x => x.Player == ElympicsPlayer.FromIndex(1)).CustomData["team"], Is.EqualTo("blue"));
            Assert.That(_counter.StartedTicks, Is.EqualTo(new[] { GameStartTick }));
            Assert.That(_counter.EndedCount, Is.EqualTo(1));
        }

        [UnityTest]
        public IEnumerator ServerRpcIsInvokedOnceWithTheStateOfItsTick()
        {
            StartClientWithPing();

            yield return PlayUntil(() => _client.Tick >= LastTick);

            Assert.That(_counter.Pings, Is.EqualTo(new[] { (PingTick + 1, 77, PingTick + 1) }));
        }

        [UnityTest]
        public IEnumerator ServerRpcRightAfterASeekIsInvokedWithoutDelay()
        {
            StartClientWithPing();
            yield return PlayUntil(() => _client.Tick >= 30);
            _counter.Pings.Clear();

            _client.ReplayControl.JumpToTick(PingTick);
            yield return PlayUntil(() => _counter.Pings.Count > 0);
            yield return PlayUntil(() => _client.Tick >= LastTick);

            Assert.That(_counter.Pings, Is.EqualTo(new[] { (PingTick + 1, 77, PingTick + 1) }));
        }

        [UnityTest]
        public IEnumerator SeekRaisesSeekedOnceWithTheDeliveredTickAfterTheStateIsInstalled()
        {
            StartClient(CreateReplay().CopyWithoutSnapshot(10));
            yield return WaitFor(() => _client.Tick >= 0);
            _client.ReplayControl.SetIsPlaying(false);
            var raised = new List<(long Delivered, long ClientTick, int Sum)>();
            _client.Replay.Seeked += delivered => raised.Add((delivered, _client.Tick, _counter.Sum.Value));

            _client.ReplayControl.JumpToTick(10);
            for (var i = 0; i < 5; i++)
                yield return null;

            Assert.That(raised, Is.EqualTo(new[] { (9L, 9L, CalculateExpectedSum(9)) }));
        }

        [UnityTest]
        public IEnumerator ThrowingSeekedHandlerIsLoggedAndTheSeekStillCompletes()
        {
            StartClient(CreateReplay());
            yield return WaitFor(() => _client.Tick >= 0);
            _client.Replay.Seeked += _ => throw new InvalidOperationException("seeked handler broke");
            LogAssert.Expect(LogType.Exception, new Regex("seeked handler broke"));

            Assert.DoesNotThrow(() => _client.ReplayControl.JumpToTick(10));

            Assert.That(_matchClient.InstalledTick, Is.EqualTo(10));
        }

        [UnityTest]
        public IEnumerator SeekBeforeTheReplayStartsRaisesNoSeeked()
        {
            StartClient(CreateReplay());
            var raised = new List<long>();
            _client.Replay.Seeked += raised.Add;

            _client.ReplayControl.JumpToTick(10);
            Assert.That(_matchClient.HasStarted, Is.False);
            yield return WaitFor(() => _client.Tick >= 0);

            Assert.That(raised, Is.Empty);
            Assert.That(_client.Tick, Is.GreaterThanOrEqualTo(10));
        }

        [UnityTest]
        public IEnumerator MatchEndedFiresOncePerPassToTheEnd()
        {
            StartClient(CreateReplay());
            yield return PlayUntil(() => _counter.EndedCount == 1);
            for (var i = 0; i < 5; i++)
                yield return null;
            Assert.That(_counter.EndedCount, Is.EqualTo(1));

            _client.ReplayControl.JumpToTick(10);
            yield return PlayUntil(() => _counter.EndedCount == 2);
            for (var i = 0; i < 5; i++)
                yield return null;

            Assert.That(_counter.EndedCount, Is.EqualTo(2));
        }

        [UnityTest]
        public IEnumerator RecordedSeedAndExternalDataReachTheGame()
        {
            StartClient(CreateReplay());

            yield return PlayUntil(() => _counter.Joined.PlayerInitialDatas != null);

            Assert.That(_counter.Joined.IsReplay, Is.True);
            Assert.That(_counter.Joined.CustomMatchmakingData, Is.EquivalentTo(new Dictionary<string, string> { { TournamentConst.SeedKey, "12345" }, { SecondMatchmakingKey, "duel" } }));
            Assert.That(_counter.Joined.ExternalGameData, Is.EqualTo(ExternalGameData));
        }

        [UnityTest]
        public IEnumerator PredictableStateOfTickZeroIsInstalledAtReplayStart()
        {
            StartClient(CreateReplay());
            _client.ReplayControl.SetIsPlaying(false);
            yield return WaitFor(() => _client.Tick >= 0 && _counter.SnapRenders > 0);
            yield return new WaitForSecondsRealtime(SettleSeconds);

            Assert.That(_client.Tick, Is.EqualTo(0));
            Assert.That(_counter.Ticks.Value, Is.EqualTo(1));
            Assert.That(_counter.SnapRenders, Is.GreaterThan(0));
        }

        [UnityTest]
        public IEnumerator ReplayStartsAndSeeksNoEarlierThanTheFirstSnapshotSentToThePlayer()
        {
            StartClient(CreateReplay(firstSentTick: 3));
            _client.ReplayControl.SetIsPlaying(false);
            yield return WaitFor(() => _client.Tick >= 0);
            yield return new WaitForSecondsRealtime(SettleSeconds);

            Assert.That(_client.Tick, Is.EqualTo(3));
            Assert.That(_counter.Ticks.Value, Is.EqualTo(4));

            _client.ReplayControl.JumpToTick(1);
            yield return new WaitForSecondsRealtime(SettleSeconds);

            Assert.That(_client.Tick, Is.EqualTo(3));
            Assert.That(_counter.Sum.Value, Is.EqualTo(CalculateExpectedSum(3)));
        }

        [Test]
        public void StartAndSeekInstallOnlyStateVisibleToThePlayer()
        {
            const int hiddenId = NetworkId + 1;
            const int worldId = NetworkId + 2;
            var replay = CreateReplay();
            foreach (var snapshot in replay.Snapshots.Values)
            {
                snapshot.Data[hiddenId] = new byte[] { 1 };
                snapshot.Data[worldId] = new byte[] { 2 };
                snapshot.Metadata.Add(new ElympicsBehaviourMetadata { NetworkId = hiddenId, VisibleFor = ElympicsPlayer.FromIndex(1) });
                snapshot.Metadata.Add(new ElympicsBehaviourMetadata { NetworkId = worldId, VisibleFor = ElympicsPlayer.World });
            }
            var client = new ReplayMatchClient(replay, ElympicsPlayer.FromIndex(0));
            var received = new List<ElympicsSnapshot>();
            client.SnapshotReceived += received.Add;

            client.DeliverInitial();
            _ = client.SeekTo(10);

            Assert.That(received.Select(x => x.Data.Keys.ToArray()), Is.All.EqualTo(new[] { NetworkId }));
            Assert.That(received.Select(x => x.Tick), Is.EqualTo(new long[] { 0, 10 }));
        }

        [Test]
        public void RepeatedInputKeepsTheTickItWasSentFor([Values] bool format_0_2_0)
        {
            const long lastReceivedTick = GameStartTick + 2;
            var replay = CreateReplay();
            var lastReceived = replay.AppliedInputsByTick[(lastReceivedTick, 0)].Input;
            for (var tick = lastReceivedTick + 1; tick <= lastReceivedTick + 3; tick++)
                replay.AppliedInputsByTick[(tick, 0)] = new AppliedInput { Input = lastReceived, IsRepeated = true };
            if (format_0_2_0)
                replay = replay.ToFormat_0_2_0();
            var client = new ReplayMatchClient(replay, ElympicsPlayer.FromIndex(0));

            Assert.IsFalse(client.TryGetInput(GameStartTick - 1, out _));
            Assert.IsTrue(client.TryGetInput(lastReceivedTick + 2, out var repeated));
            Assert.AreEqual(lastReceivedTick, repeated.Tick);
            Assert.IsTrue(client.TryGetInput(lastReceivedTick + 4, out var next));
            Assert.AreEqual(lastReceivedTick + 4, next.Tick);
        }

        [UnityTest]
        public IEnumerator PausedSeekShowsTheSoughtTickWithoutWarnings()
        {
            StartClient(CreateReplay());
            yield return PlayUntil(() => _client.Tick >= 30);
            var warnings = new List<string>();
            void CollectWarning(string message, string stackTrace, LogType type)
            {
                if (type == LogType.Warning)
                    warnings.Add(message);
            }
            Application.logMessageReceived += CollectWarning;
            try
            {
                _client.ReplayControl.SetIsPlaying(false);
                _client.ReplayControl.JumpToTick(10);
                yield return WaitFor(() => _client.Tick == 10);
                yield return new WaitForSecondsRealtime(SettleSeconds);
            }
            finally
            {
                Application.logMessageReceived -= CollectWarning;
            }

            Assert.That(_client.Tick, Is.EqualTo(10));
            Assert.That(_counter.Ticks.Value, Is.EqualTo(11));
            Assert.That(_counter.Sum.Value, Is.EqualTo(CalculateExpectedSum(10)));
            Assert.That(warnings, Is.Empty);
        }

        [UnityTest]
        public IEnumerator SeekingRendersExactlyOneSnapFrame()
        {
            StartClient(CreateReplay());
            yield return PlayUntil(() => _client.Tick >= 30);
            _client.ReplayControl.SetSpeed(1);
            yield return null;
            var before = _counter.SnapRenders;

            _client.ReplayControl.JumpToTick(10);
            yield return WaitFor(() => _counter.SnapRenders > before);
            yield return new WaitForSecondsRealtime(SettleSeconds);

            Assert.That(_counter.SnapRenders - before, Is.EqualTo(1));
        }

        [UnityTest]
        public IEnumerator SeekingToTheSameTickOrTheNextOneDoesNotSnapButFartherDoes()
        {
            StartClient(CreateReplay());
            yield return PlayUntil(() => _client.Tick >= 30);
            _client.ReplayControl.SetIsPlaying(false);
            _client.ReplayControl.JumpToTick(10);
            yield return WaitFor(() => _client.Tick == 10);
            yield return new WaitForSecondsRealtime(SettleSeconds);
            var before = _counter.SnapRenders;

            _client.ReplayControl.JumpToTick(10);
            yield return new WaitForSecondsRealtime(SettleSeconds);
            _client.ReplayControl.JumpToTick(11);
            yield return WaitFor(() => _client.Tick == 11);
            yield return new WaitForSecondsRealtime(SettleSeconds);

            Assert.That(_counter.SnapRenders, Is.EqualTo(before));

            _client.ReplayControl.JumpToTick(20);
            yield return WaitFor(() => _counter.SnapRenders > before);
        }

        [UnityTest]
        public IEnumerator ReconcilingWithoutAMispredictionDoesNotSnap()
        {
            StartClient(CreateReplay());
            _client.ReplayControl.SetSpeed(1);
            yield return WaitFor(() => _client.Tick >= 12);
            yield return new WaitForSecondsRealtime(SettleSeconds);
            var before = _counter.SnapRenders;

            yield return WaitFor(() => _client.Tick >= 30);

            Assert.That(_counter.SnapRenders, Is.EqualTo(before));
        }

        [UnityTest]
        public IEnumerator ReconcilingAMispredictionSnaps()
        {
            var replay = CreateReplay();
            replay.Snapshots[20].Data[NetworkId] = _states[35];
            StartClient(replay);
            _client.ReplayControl.SetSpeed(1);
            yield return WaitFor(() => _client.Tick >= 12);
            yield return new WaitForSecondsRealtime(SettleSeconds);
            var before = _counter.SnapRenders;

            yield return WaitFor(() => _client.Tick >= 30);

            Assert.That(_counter.SnapRenders, Is.GreaterThan(before));
        }

        [UnityTest]
        public IEnumerator SeekingBackRestoresTheRecordedStateAndKeepsPlaying()
        {
            StartClient(CreateReplay());
            yield return PlayUntil(() => _client.Tick >= 30);

            _client.ReplayControl.SetSpeed(1);
            _client.ReplayControl.JumpToTick(10);
            var lowest = long.MaxValue;
            for (var i = 0; i < 20; i++)
            {
                yield return null;
                lowest = Math.Min(lowest, _client.Tick);
            }
            _client.ReplayControl.SetIsPlaying(false);
            yield return null;

            Assert.That(lowest, Is.LessThan(20));
            Assert.That(_counter.Ticks.Value, Is.EqualTo(_client.Tick + 1));
            Assert.That(_counter.Sum.Value, Is.EqualTo(CalculateExpectedSum(_client.Tick)));
        }

        [UnityTest]
        public IEnumerator MissingNetworkIdIsLoggedOnceAndDoesNotThrow()
        {
            var replay = CreateReplay();
            foreach (var snapshot in replay.Snapshots.Values)
            {
                snapshot.Data[99] = new byte[] { 1 };
                snapshot.Metadata.Add(new ElympicsBehaviourMetadata { Name = "Ghost", NetworkId = 99, PredictableFor = ElympicsPlayer.All, VisibleFor = ElympicsPlayer.All, NetUpdateInterval = 1, PrefabName = "" });
            }
            var missingIdWarnings = 0;
            var missingIdWarning = new Regex(@"(?s)Ghost.*99|99.*Ghost");
            void CountWarning(string message, string stackTrace, LogType type)
            {
                if (type == LogType.Warning && missingIdWarning.IsMatch(message))
                    missingIdWarnings++;
            }
            Application.logMessageReceived += CountWarning;
            try
            {
                StartClient(replay);
                yield return PlayUntil(() => _client.Tick >= LastTick);
            }
            finally
            {
                Application.logMessageReceived -= CountWarning;
            }

            Assert.That(_client.Tick, Is.GreaterThanOrEqualTo(LastTick));
            Assert.That(missingIdWarnings, Is.EqualTo(1));
        }

        [UnityTest]
        public IEnumerator RpcRecordedOnTheFirstTickIsInvokedOnTheNextTick()
        {
            const long firstTick = 3;
            StartClientWithPing(firstTick, firstTick);

            yield return PlayUntil(() => _client.Tick >= LastTick);

            Assert.That(_counter.Pings, Is.EqualTo(new[] { (firstTick + 1, 77, firstTick + 1) }));
        }

        [Test]
        public void RpcRecordedOnTheStartTickIsDeliveredByTheFirstAdvance()
        {
            const long firstTick = 3;
            var client = new ReplayMatchClient(CreateReplayWithPing(firstTick, firstTick), ElympicsPlayer.FromIndex(0));
            var delivered = 0;
            client.RpcMessageListReceived += _ => delivered++;

            client.DeliverInitial();
            client.Advance(0);

            Assert.That(delivered, Is.EqualTo(1));
        }

        [Test]
        public void ReplayStartingOnItsLastTickEndsOnce()
        {
            var client = new ReplayMatchClient(CreateReplay(), ElympicsPlayer.FromIndex(0));
            var ended = 0;
            client.MatchEnded += _ => ended++;
            client.RequestStartTick(LastTick);

            client.DeliverInitial();
            client.Advance(0);
            client.Advance(LastTick);
            client.Advance(LastTick + 1);

            Assert.That(ended, Is.EqualTo(1));
        }

        [UnityTest]
        public IEnumerator SeekingBeforeTheGameStartRunsTheStartAgainOnTheNextPass()
        {
            StartClient(CreateReplay());
            yield return PlayUntil(() => _client.Tick >= 10);
            Assert.That(_counter.StartedTicks, Is.EqualTo(new[] { GameStartTick }));

            _client.ReplayControl.JumpToTick(2);
            Assert.That(_client.GameStartTick, Is.EqualTo(GameStartTick));
            yield return PlayUntil(() => _client.Tick >= 10);

            Assert.That(_counter.StartedTicks, Is.EqualTo(new[] { GameStartTick, GameStartTick }));
            Assert.That(_client.GameStartTick, Is.EqualTo(GameStartTick));
            Assert.That(_client.IsGameStarted, Is.True);

            _client.ReplayControl.JumpToTick(8);
            yield return PlayUntil(() => _client.Tick >= 12);

            Assert.That(_counter.StartedTicks, Has.Count.EqualTo(2));
        }

        [UnityTest]
        public IEnumerator SeekingPastTheGameStartToATickWithoutASnapshotThereRunsTheStartAgain()
        {
            var replay = CreateReplay();
            _ = replay.Snapshots.Remove(GameStartTick);
            _ = replay.Snapshots.Remove(GameStartTick + 1);
            StartClient(replay);
            yield return PlayUntil(() => _client.Tick >= 10);
            Assert.That(_counter.StartedTicks, Is.EqualTo(new[] { GameStartTick }));

            _client.ReplayControl.JumpToTick(GameStartTick + 1);
            yield return PlayUntil(() => _client.Tick >= 10);

            Assert.That(_counter.StartedTicks, Is.EqualTo(new[] { GameStartTick, GameStartTick }));
        }

        [Test]
        public void HiddenStateStaysHiddenOnLaterTicksWithoutSentSnapshotRecords()
        {
            const int hiddenId = NetworkId + 1;
            var replay = CreateReplay();
            foreach (var snapshot in replay.Snapshots.Values)
            {
                snapshot.Data[hiddenId] = new byte[] { 1 };
                snapshot.Metadata.Add(new ElympicsBehaviourMetadata { NetworkId = hiddenId, VisibleFor = ElympicsPlayer.FromIndex(1) });
            }
            var client = new ReplayMatchClient(replay, ElympicsPlayer.FromIndex(0));
            var received = new List<ElympicsSnapshot>();
            client.SnapshotReceived += received.Add;

            client.DeliverInitial();
            client.Advance(1);
            client.Advance(2);

            Assert.That(received.Select(x => x.Tick), Is.EqualTo(new long[] { 0, 1, 2 }));
            Assert.That(received.Select(x => x.Data.Keys.ToArray()), Is.All.EqualTo(new[] { NetworkId }));
        }

        [Test]
        public void SnapshotsWithNothingHiddenAreDeliveredAsRecorded()
        {
            var replay = CreateReplay();
            var client = new ReplayMatchClient(replay, ElympicsPlayer.FromIndex(0));
            var received = new List<ElympicsSnapshot>();
            client.SnapshotReceived += received.Add;

            client.DeliverInitial();
            client.Advance(1);

            Assert.That(received[0], Is.SameAs(replay.Snapshots[0]));
            Assert.That(received[1], Is.SameAs(replay.Snapshots[1]));
        }

#if UNITY_EDITOR
        [UnityTest]
        public IEnumerator FileInFormat020Plays()
        {
            var package = UnityEditor.PackageManager.PackageInfo.FindForAssembly(typeof(SnapshotDeserializer).Assembly);
            var path = Path.Combine(package.resolvedPath, "Tests", "Runtime", "SnapshotAnalysis", "Formats", "0.2.0", ReplayFixture_0_2_0.ResourceName);
            using var stream = new MemoryStream(File.ReadAllBytes(path));
            var replay = SnapshotDeserializer.DeserializeSnapshots(stream);
            _counterObject.GetComponent<ElympicsBehaviour>().NetworkId = 7;
            foreach (var snapshot in replay.Snapshots.Values)
                snapshot.Factory = _factory;
            StartClient(replay, ElympicsPlayer.FromIndex(0));
            _client.ReplayControl.SetSpeed(200);

            yield return PlayUntil(() => _counter.EndedCount > 0, 20f);

            Assert.That(_counter.StartedTicks, Is.EqualTo(new[] { ReplayFixture_0_2_0.GameStartTick }));
            Assert.That(_client.Tick, Is.EqualTo(ReplayFixture_0_2_0.LastTick));
            Assert.That(_matchClient.DiscardedSendCount, Is.EqualTo(0));
        }
#endif

        [Test]
        public void PlayerIsChosenByUserIdThenIndexThenLowestHumanPlayer()
        {
            var players = ReplayFixture_0_2_0.CreatePlayers();

            Assert.That(ReplayClientInitializer.SelectPlayer(players, ReplayFixture_0_2_0.SecondUserId, 0).Player, Is.EqualTo(ElympicsPlayer.FromIndex(1)));
            Assert.That(ReplayClientInitializer.SelectPlayer(players, null, 1).Player, Is.EqualTo(ElympicsPlayer.FromIndex(1)));
            Assert.That(ReplayClientInitializer.SelectPlayer(players, null, null).Player, Is.EqualTo(ElympicsPlayer.FromIndex(0)));
            LogAssert.Expect(LogType.Warning, new Regex("user ID"));
            Assert.That(ReplayClientInitializer.SelectPlayer(players, Guid.NewGuid(), 1).Player, Is.EqualTo(ElympicsPlayer.FromIndex(1)));

            players[0].IsBot = true;
            players[1].IsBot = false;
            Assert.That(ReplayClientInitializer.SelectPlayer(players, null, null).Player, Is.EqualTo(ElympicsPlayer.FromIndex(1)));
            players[1].IsBot = true;
            Assert.That(ReplayClientInitializer.SelectPlayer(players, null, null).Player, Is.EqualTo(ElympicsPlayer.FromIndex(0)));
        }

        private void StartClientWithPing(long pingTick = PingTick, long firstSentTick = -1)
        {
            var replay = CreateReplayWithPing(pingTick, firstSentTick, out var rpc);
            StartClient(replay);
            rpc.MethodId = _counterObject.GetComponent<ElympicsBehaviour>().RpcMethods.GetIdOf(new RpcMethod(typeof(ReplayCounter).GetMethod(nameof(ReplayCounter.Ping)), _counter));
        }

        private SnapshotReplayData CreateReplayWithPing(long pingTick, long firstSentTick) => CreateReplayWithPing(pingTick, firstSentTick, out _);

        private SnapshotReplayData CreateReplayWithPing(long pingTick, long firstSentTick, out ElympicsRpcMessage rpc)
        {
            rpc = new ElympicsRpcMessage
            {
                NetworkId = NetworkId,
                Arguments = new object[] { 77 },
                SentOnTick = pingTick,
                ExecuteNotBeforeTick = pingTick,
            };
            return CreateReplay(firstSentTick).CopyWithSentRpcs(new[]
            {
                new SentRpcRecord { Tick = pingTick, Channel = ReplayChannel.Reliable, Messages = new[] { rpc } },
            });
        }

        private IEnumerator PlayUntil(Func<bool> condition, float timeoutSeconds = 10f)
        {
            _client.ReplayControl.SetSpeed(PlaySpeed);
            yield return WaitFor(condition, timeoutSeconds);
        }

        private static IEnumerator WaitFor(Func<bool> condition, float timeoutSeconds = 10f)
        {
            var end = Time.realtimeSinceStartup + timeoutSeconds;
            while (!condition() && Time.realtimeSinceStartup < end)
                yield return null;
            Assert.That(condition(), Is.True, "replay did not reach the expected point in time");
        }

        private void StartClient(SnapshotReplayData replay, ElympicsPlayer? player = null)
        {
            var chosen = ReplayClientInitializer.SelectPlayer(replay.InitData.PlayerData, null, player is { } p ? (int)p : null);
            _matchClient = new ReplayMatchClient(replay, chosen.Player);
            var connectClient = new ReplayMatchConnectClient(_matchClient, ReplayClientInitializer.CreateMatchInitialData(replay.InitData), chosen.UserId);
            _clientObject = new GameObject("Elympics Client", typeof(ElympicsClient), typeof(ElympicsBehavioursManager), typeof(ElympicsFactory));
            _client = _clientObject.GetComponent<ElympicsClient>();
            var manager = _clientObject.GetComponent<ElympicsBehavioursManager>();
            manager.factory = _clientObject.GetComponent<ElympicsFactory>();
            _client.InitializeInternal(_config, connectClient, _matchClient, chosen, manager, MaxPlayers);
        }

        private static CollectorMatchData CreateCollectorMatchData() => new()
        {
            MatchId = Guid.NewGuid(),
            CustomMatchmakingData = new Dictionary<string, string> { { TournamentConst.SeedKey, "12345" }, { SecondMatchmakingKey, "duel" } },
        };

        private static int CalculateInputValue(long tick) => (int)(tick % 7) + 1;

        private static int CalculateExpectedSum(long tick)
        {
            var sum = 0;
            for (var t = GameStartTick; t <= tick; t++)
                sum += CalculateInputValue(t);
            return sum;
        }

        /// <summary>Serializes the counter's state for every tick with a throwaway client, the way a server would have recorded it.</summary>
        private static GameObject CreateCounterObject(out ReplayCounter counter)
        {
            var counterObject = new GameObject("Counter", typeof(ElympicsBehaviour));
            var behaviour = counterObject.GetComponent<ElympicsBehaviour>();
            behaviour.NetworkId = NetworkId;
            behaviour.predictableFor = ElympicsPlayer.All;
            counter = counterObject.AddComponent<ReplayCounter>();
            return counterObject;
        }

        private void RecordStates()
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
                    recordedCounter.Sum.Value = CalculateExpectedSum(tick);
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

        private SnapshotReplayData CreateReplay(long firstSentTick = -1)
        {
            var players = ReplayFixture_0_2_0.CreatePlayers();
            foreach (var player in players)
            {
                player.Nickname = player.Player == ElympicsPlayer.FromIndex(0) ? "first" : "second";
                player.CustomData = new Dictionary<string, string> { { "team", player.Player == ElympicsPlayer.FromIndex(0) ? "red" : "blue" } };
                player.IsBot = false;
            }
            var initData = new SnapshotSaverInitData("0.3.0", "test", "test", "1", MaxPlayers, "test", 1f / 30, CreateCollectorMatchData(), ExternalGameData, players);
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
                SentSnapshots = firstSentTick < 0
                    ? Array.Empty<SentSnapshotRecord>()
                    : Enumerable.Range((int)firstSentTick, LastTick - (int)firstSentTick + 1)
                        .Select(tick => new SentSnapshotRecord { Tick = tick, Player = 0, IdGaps = new[] { NetworkId } })
                        .ToArray(),
                AppliedInputsByTick = inputs,
            };
        }

        private sealed class ReplayCounter : ElympicsMonoBehaviour, IInitializable, IUpdatable, IInputHandler, IClientHandlerGuid, IGameStartHandler, IRenderer
        {
            public ElympicsInt Ticks = new();
            public ElympicsInt Sum = new();
            public int LiveInputRequests { get; private set; }
            public int SnapRenders { get; private set; }

            public void Render(in RenderData renderData)
            {
                if (renderData.Snap)
                    SnapRenders++;
            }
            public MatchInitialData Joined { get; private set; }
            public int EndedCount { get; private set; }
            public List<long> StartedTicks { get; } = new();
            public List<(long Tick, int Value, long Ticks)> Pings { get; } = new();

            public bool? InitializedAsReplay { get; private set; }

            public void Initialize() => InitializedAsReplay = Elympics.IsReplay && Elympics.Replay != null;

            public void ElympicsUpdate()
            {
                Ticks.Value++;
                if (ElympicsBehaviour.TryGetInput(ElympicsPlayer.FromIndex(0), out var reader))
                    Sum.Value += reader.ReadInt32();
            }

            public void OnInputForClient(IInputWriter inputSerializer)
            {
                LiveInputRequests++;
                inputSerializer.Write(999);
            }

            public void OnInputForBot(IInputWriter inputSerializer) { }

            public void OnMatchJoined(MatchInitialData matchInitialData) => Joined = matchInitialData;
            public void OnMatchEnded(Guid matchId) => EndedCount++;
            public void OnGameStarted(long startTick) => StartedTicks.Add(startTick);
            public void OnGameStartMoved(long predictedStartTick, long actualStartTick) { }

            [ElympicsRpc(ElympicsRpcDirection.ServerToPlayers)]
            public void Ping(int value) => Pings.Add((Elympics.Tick, value, Ticks.Value));

            public void ResetForReplay()
            {
                Ticks.Value = 0;
                Sum.Value = 0;
                Pings.Clear();
            }
        }
    }

    internal static class ReplayClientTestExtensions
    {
        public static SnapshotReplayData CopyWithSentRpcs(this SnapshotReplayData data, IReadOnlyList<SentRpcRecord> sentRpcs) => new()
        {
            InitData = data.InitData,
            Snapshots = data.Snapshots,
            GameStartTick = data.GameStartTick,
            AppliedInputs = data.AppliedInputs,
            ReceivedInputPackets = data.ReceivedInputPackets,
            ReceivedRpcPackets = data.ReceivedRpcPackets,
            InvokedRpcs = data.InvokedRpcs,
            SentRpcs = sentRpcs,
            DispatchedCallbacks = data.DispatchedCallbacks,
            SentSnapshots = data.SentSnapshots,
            End = data.End,
            IsTruncated = data.IsTruncated,
            AppliedInputsByTick = data.AppliedInputsByTick,
        };

        public static SnapshotReplayData CopyWithoutSnapshot(this SnapshotReplayData data, long tick) => new()
        {
            InitData = data.InitData,
            Snapshots = data.Snapshots.Where(x => x.Key != tick).ToDictionary(x => x.Key, x => x.Value),
            GameStartTick = data.GameStartTick,
            AppliedInputs = data.AppliedInputs,
            ReceivedInputPackets = data.ReceivedInputPackets,
            ReceivedRpcPackets = data.ReceivedRpcPackets,
            InvokedRpcs = data.InvokedRpcs,
            SentRpcs = data.SentRpcs,
            DispatchedCallbacks = data.DispatchedCallbacks,
            SentSnapshots = data.SentSnapshots.Where(x => x.Tick != tick).ToArray(),
            End = data.End,
            IsTruncated = data.IsTruncated,
            AppliedInputsByTick = data.AppliedInputsByTick,
        };

        /// <summary>Moves the received inputs into each snapshot's input window, as format 0.2.0 stored them.</summary>
        public static SnapshotReplayData ToFormat_0_2_0(this SnapshotReplayData data)
        {
            foreach (var ((tick, player), applied) in data.AppliedInputsByTick!)
                if (!applied.IsRepeated)
                    data.Snapshots[tick].TickToPlayersInputData[player] = new TickToPlayerInput
                    {
                        Data = new Dictionary<long, ElympicsSnapshotPlayerInput> { { tick, new ElympicsSnapshotPlayerInput { Data = applied.Input.Data } } },
                    };
            return new SnapshotReplayData { InitData = data.InitData, Snapshots = data.Snapshots, GameStartTick = data.GameStartTick };
        }
    }
}
