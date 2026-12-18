using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Elympics.SnapshotAnalysis;
using Elympics.SnapshotAnalysis.Retrievers;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace Elympics.Tests.SnapshotAnalysis
{
    public partial class ReplayClientTests
    {
        private const long RecordedEndTick = 38;

        private ReplayController CreateController(SnapshotReplayData replay, bool startPaused = false)
        {
            StartClient(replay);
            var chosen = ReplayClientInitializer.SelectPlayer(replay.InitData.PlayerData, null, null);
            return ReplayController.Start(_client.ReplayControl, _matchClient, replay, chosen.UserId, startPaused);
        }

        private ReplayController StartAnotherController(SnapshotReplayData replay)
        {
            var chosen = ReplayClientInitializer.SelectPlayer(replay.InitData.PlayerData, null, null);
            return ReplayController.Start(_client.ReplayControl, _matchClient, replay, chosen.UserId, false);
        }

        private SnapshotReplayData CreateCompleteReplay() => CreateReplay().CopyWithEnd(new ReplayEndRecord { EndTick = RecordedEndTick, PackageCount = 1 });

        private IEnumerator WaitUntilInstalledAndDrawn(ReplayController controller)
        {
            yield return WaitFor(() => controller.IsDrawing && _client.Tick >= 0 && _counter.SnapRenders > 0);
            yield return new WaitForSecondsRealtime(SettleSeconds);
        }

        [Test]
        public void StateOfAFileWithoutEndRecordIsCut()
        {
            var controller = CreateController(CreateReplay());

            Assert.That(controller.FirstTick, Is.EqualTo(0));
            Assert.That(controller.LastTick, Is.EqualTo(LastTick));
            Assert.That(controller.CutTick, Is.EqualTo(LastTick));
            Assert.That(controller.MarkTick, Is.EqualTo(GameStartTick));
            Assert.That(controller.TickMs, Is.EqualTo(1000d / 30).Within(0.01));
            Assert.That(controller.FirstProgress, Is.EqualTo(-(double)GameStartTick / (LastTick - GameStartTick)).Within(1e-9));
            Assert.That(controller.At, Is.EqualTo(GameStartTick));
            Assert.That(controller.IsDrawing, Is.False, "nothing is installed yet");
            Assert.That(controller.HasEnded, Is.False);
        }

        [Test]
        public void StateOfACompleteFileHasNoCut()
        {
            var controller = CreateController(CreateCompleteReplay());

            Assert.That(controller.LastTick, Is.EqualTo(RecordedEndTick));
            Assert.That(controller.CutTick, Is.Null);
            Assert.That(controller.EndTick, Is.EqualTo(RecordedEndTick));
            Assert.That(controller.MarkTick, Is.EqualTo(GameStartTick));
        }

        [UnityTest]
        public IEnumerator MarkAtOrAfterTheEndMeansTheGameNeverStartedAndTheReplayOpensAtTheFirstTick([Values(0, 10)] int pastEnd)
        {
            var controller = CreateController(CreateReplay().CopyWithGameStartTick(LastTick + pastEnd));

            Assert.That(controller.MarkTick, Is.Null);
            Assert.That(controller.At, Is.EqualTo(controller.FirstTick));
            Assert.That(controller.Play(), Is.Null);
            yield return WaitUntilInstalledAndDrawn(controller);

            Assert.That(controller.MoveToProgress(0.5), Is.Null);

            var middle = (controller.FirstTick + controller.EndTick) / 2;
            yield return WaitFor(() => controller.At <= middle && controller.At >= middle - 2);
        }

        [Test]
        public void MissingMarkIsNullAndProgressStartsAtZero()
        {
            var controller = CreateController(CreateReplay().CopyWithGameStartTick(null));

            Assert.That(controller.MarkTick, Is.Null);
            Assert.That(controller.FirstProgress, Is.EqualTo(0));
        }

        [Test]
        public void FactsComeFromTheRecording()
        {
            var replay = CreateReplay();
            var controller = CreateController(replay);

            Assert.That(controller.Facts.GameId, Is.EqualTo("test"));
            Assert.That(controller.Facts.VersionName, Is.EqualTo("1"));
            Assert.That(controller.Facts.VersionId, Is.Empty);
            Assert.That(controller.Facts.MatchId, Is.EqualTo(replay.InitData.CollectorMatchData.MatchId.ToString()));
            Assert.That(controller.Facts.ShownUserId, Is.EqualTo(ReplayClientInitializer.SelectPlayer(replay.InitData.PlayerData, null, null).UserId.ToString()));
        }

        [UnityTest]
        public IEnumerator PausedReplayOpensAtTheGameStart()
        {
            var controller = CreateController(CreateReplay(), startPaused: true);

            yield return WaitUntilInstalledAndDrawn(controller);

            Assert.That(controller.IsPlaying, Is.False);
            Assert.That(controller.At, Is.EqualTo(GameStartTick));
            Assert.That(_client.Tick, Is.EqualTo(GameStartTick));
            Assert.That(_counter.Ticks.Value, Is.EqualTo(GameStartTick + 1));
            Assert.That(_counter.Sum.Value, Is.EqualTo(CalculateExpectedSum(GameStartTick)));
        }

        [UnityTest]
        public IEnumerator PlayingReplayExecutesItsFirstTickAfterTheGameStart()
        {
            var controller = CreateController(CreateReplay());
            Assert.That(controller.IsPlaying, Is.True);

            yield return PlayUntil(() => _client.Tick >= GameStartTick + 3);

            Assert.That(_counter.Ticks.Value, Is.EqualTo(_client.Tick + 1), "no tick before the game start was executed");
            Assert.That(_counter.Sum.Value, Is.EqualTo(CalculateExpectedSum(_client.Tick)));
            Assert.That(controller.At, Is.GreaterThan(GameStartTick));
        }

        [UnityTest]
        public IEnumerator TicksBeforeTheOpeningTickStayReachable()
        {
            var controller = CreateController(CreateReplay(), startPaused: true);
            yield return WaitUntilInstalledAndDrawn(controller);

            Assert.That(controller.MoveTo(controller.FirstTick), Is.Null);
            yield return WaitFor(() => controller.IsDrawing);

            Assert.That(controller.At, Is.EqualTo(0));
            Assert.That(_counter.Ticks.Value, Is.EqualTo(1));
        }

        [Test]
        public void SpeedOutsideTheAllowedSetIsRefused()
        {
            var controller = CreateController(CreateReplay());

            foreach (var speed in new[] { 0, 0.3, 3, 16, -1, double.NaN, double.PositiveInfinity })
                Assert.That(controller.SetSpeed(speed), Is.Not.Null, $"speed {speed}");
            Assert.That(controller.Speed, Is.EqualTo(1));

            foreach (var speed in new[] { 0.25, 0.5, 1, 2, 4, 8 })
            {
                Assert.That(controller.SetSpeed(speed), Is.Null);
                Assert.That(controller.Speed, Is.EqualTo(speed));
            }
        }

        [UnityTest]
        public IEnumerator MoveOutsideTheRangeIsRefusedAndRunsNothing()
        {
            var controller = CreateController(CreateReplay(), startPaused: true);
            yield return WaitUntilInstalledAndDrawn(controller);
            var ticks = _counter.Ticks.Value;

            Assert.That(controller.MoveTo(-1), Is.Not.Null);
            Assert.That(controller.MoveTo(LastTick + 1), Is.Not.Null);
            yield return new WaitForSecondsRealtime(SettleSeconds);

            Assert.That(controller.ConsumeMoved(), Is.False);
            Assert.That(controller.IsDrawing, Is.True, "no jump was requested");
            Assert.That(controller.At, Is.EqualTo(GameStartTick));
            Assert.That(_client.Tick, Is.EqualTo(GameStartTick));
            Assert.That(_counter.Ticks.Value, Is.EqualTo(ticks));
        }

        [UnityTest]
        public IEnumerator MoveToTheEndWhilePausedRaisesEndedOnce()
        {
            var controller = CreateController(CreateReplay(), startPaused: true);
            var ended = new List<(ReplayEndReason Reason, long At)>();
            controller.Ended += (reason, at) => ended.Add((reason, at));
            yield return WaitUntilInstalledAndDrawn(controller);

            Assert.That(controller.MoveTo(controller.EndTick), Is.Null);
            yield return WaitFor(() => controller.HasEnded);
            yield return new WaitForSecondsRealtime(SettleSeconds);

            Assert.That(ended, Is.EqualTo(new[] { (ReplayEndReason.Cut, (long)LastTick) }));
            Assert.That(controller.IsPlaying, Is.False);
            Assert.That(controller.At, Is.EqualTo(LastTick));
        }

        [UnityTest]
        public IEnumerator OpeningAtTheMarkRunsOnGameStartedOnce()
        {
            var controller = CreateController(CreateReplay());
            Assert.That(controller.At, Is.EqualTo(GameStartTick));

            yield return PlayUntil(() => _client.Tick >= GameStartTick + 3);

            Assert.That(_counter.StartedTicks, Is.EqualTo(new[] { GameStartTick }));
        }

        [UnityTest]
        public IEnumerator ClosedControllerRefusesEveryCommandAndTouchesNothing()
        {
            var controller = CreateController(CreateReplay(), startPaused: true);
            yield return WaitUntilInstalledAndDrawn(controller);
            var ticks = _counter.Ticks.Value;

            ReplayController.Release();

            Assert.That(controller.Play(), Is.EqualTo("replay closed"));
            Assert.That(controller.Stop(), Is.EqualTo("replay closed"));
            Assert.That(controller.SetSpeed(2), Is.EqualTo("replay closed"));
            Assert.That(controller.MoveTo(10), Is.EqualTo("replay closed"));
            Assert.That(controller.MoveToProgress(0.5), Is.EqualTo("replay closed"));
            Assert.That(controller.ConsumeMoved(), Is.False);
            yield return new WaitForSecondsRealtime(SettleSeconds);

            Assert.That(controller.Speed, Is.EqualTo(1));
            Assert.That(controller.IsPlaying, Is.False);
            Assert.That(_counter.Ticks.Value, Is.EqualTo(ticks));
        }

        [Test]
        public void MoveBeforeTheStartChangesOnlyTheOpeningTickAndIsNotReportedAsMoved()
        {
            var controller = CreateController(CreateReplay(), startPaused: true);
            Assert.That(controller.At, Is.EqualTo(GameStartTick));

            Assert.That(controller.MoveTo(10), Is.Null);

            Assert.That(controller.ConsumeMoved(), Is.False);
            Assert.That(controller.IsDrawing, Is.False);
            RaiseInstalled(10);
            Assert.That(controller.At, Is.EqualTo(10), "the replay opens at the requested tick");
        }

        [Test]
        public void StaticsAreClearedWithTheSubsystemRegistrationReset()
        {
            var raised = 0;
            _ = CreateController(CreateReplay());
            void RecordStarted(ReplayController _) => raised++;
            void RecordFailure(string _) => raised++;
            ReplayController.Started += RecordStarted;
            ReplayController.FailedToStart += RecordFailure;
            try
            {
                ReplayController.ResetStatics();

                Assert.That(ReplayController.Current, Is.Null);
                ReplayController.RaiseFailedToStart("after reset");
                _ = StartAnotherController(CreateReplay());
                Assert.That(raised, Is.Zero);
            }
            finally
            {
                ReplayController.Started -= RecordStarted;
                ReplayController.FailedToStart -= RecordFailure;
            }
        }

        [Test]
        public void MoveBeyondTheRecordedEndIsRefused() =>
            Assert.That(CreateController(CreateCompleteReplay()).MoveTo(RecordedEndTick + 1), Is.Not.Null);

        [Test]
        public void NonFiniteProgressIsRefused()
        {
            var controller = CreateController(CreateReplay());

            Assert.That(controller.MoveToProgress(double.NaN), Is.Not.Null);
            Assert.That(controller.MoveToProgress(double.PositiveInfinity), Is.Not.Null);
            Assert.That(controller.MoveToProgress(double.NegativeInfinity), Is.Not.Null);
            Assert.That(controller.ConsumeMoved(), Is.False);
        }

        [UnityTest]
        public IEnumerator ProgressIsClampedAndConvertedToTheNearestTick()
        {
            var controller = CreateController(CreateReplay(), startPaused: true);
            yield return WaitUntilInstalledAndDrawn(controller);

            foreach (var (progress, expectedTick) in new[] { (0.0, GameStartTick), (1.0, 40L), (7.0, 40L), (-100.0, 0L), (0.5, 23L) })
            {
                Assert.That(controller.MoveToProgress(progress), Is.Null);
                Assert.That(controller.At, Is.EqualTo(expectedTick), $"progress {progress}");
                Assert.That(controller.Progress, Is.EqualTo((double)(expectedTick - GameStartTick) / (LastTick - GameStartTick)).Within(1e-9));
                yield return WaitFor(() => controller.IsDrawing);
            }
        }

        [UnityTest]
        public IEnumerator MoveKeepsThePlayingStateAndReportsMovedOnce()
        {
            var controller = CreateController(CreateReplay(), startPaused: true);
            yield return WaitUntilInstalledAndDrawn(controller);

            Assert.That(controller.MoveTo(10), Is.Null);

            Assert.That(controller.ConsumeMoved(), Is.True);
            Assert.That(controller.ConsumeMoved(), Is.False);
            Assert.That(controller.IsDrawing, Is.False, "the moved state is not drawn yet");
            Assert.That(controller.IsPlaying, Is.False);
            yield return WaitFor(() => controller.IsDrawing);
            Assert.That(controller.At, Is.EqualTo(10));
            Assert.That(_counter.Ticks.Value, Is.EqualTo(11));
            Assert.That(controller.IsPlaying, Is.False);

            Assert.That(controller.Play(), Is.Null);
            Assert.That(controller.MoveTo(20), Is.Null);
            Assert.That(controller.IsPlaying, Is.True);
        }

        [UnityTest]
        public IEnumerator PlayAndStopAreIdempotent()
        {
            var controller = CreateController(CreateReplay(), startPaused: true);
            yield return WaitUntilInstalledAndDrawn(controller);

            Assert.That(controller.Stop(), Is.Null);
            Assert.That(controller.IsPlaying, Is.False);
            Assert.That(controller.Play(), Is.Null);
            Assert.That(controller.Play(), Is.Null);
            Assert.That(controller.IsPlaying, Is.True);
            Assert.That(controller.Stop(), Is.Null);
            Assert.That(controller.Stop(), Is.Null);
            Assert.That(controller.IsPlaying, Is.False);
        }

        [UnityTest]
        public IEnumerator EndedFiresOnceStopsPlaybackAndPlayAtTheEndIsRefused()
        {
            var controller = CreateController(CreateReplay());
            var ended = new List<(ReplayEndReason Reason, long At)>();
            controller.Ended += (reason, at) => ended.Add((reason, at));

            yield return PlayUntil(() => controller.HasEnded);
            yield return null;

            Assert.That(ended, Is.EqualTo(new[] { (ReplayEndReason.Cut, (long)LastTick) }));
            Assert.That(controller.IsPlaying, Is.False);
            Assert.That(controller.At, Is.EqualTo(LastTick));
            Assert.That(controller.Play(), Is.Not.Null);

            Assert.That(controller.MoveTo(10), Is.Null);
            yield return PlayUntil(() => controller.IsDrawing);
            Assert.That(controller.HasEnded, Is.False);
            Assert.That(controller.Play(), Is.Null);
            yield return PlayUntil(() => _counter.EndedCount == 2);
            for (var i = 0; i < 5; i++)
                yield return null;

            Assert.That(ended, Has.Count.EqualTo(1));
            Assert.That(controller.IsPlaying, Is.False);
            Assert.That(controller.HasEnded, Is.True);
        }

        [UnityTest]
        public IEnumerator EndedOfACompleteFileIsLastAtTheRecordedEnd()
        {
            var controller = CreateController(CreateCompleteReplay());
            var ended = new List<(ReplayEndReason Reason, long At)>();
            controller.Ended += (reason, at) => ended.Add((reason, at));

            yield return PlayUntil(() => controller.HasEnded);

            Assert.That(ended, Is.EqualTo(new[] { (ReplayEndReason.Last, RecordedEndTick) }));
            Assert.That(controller.At, Is.EqualTo(RecordedEndTick));
        }

        [UnityTest]
        public IEnumerator AtNeverLeavesTheRange()
        {
            var controller = CreateController(CreateCompleteReplay());
            var seen = new List<long>();

            _client.ReplayControl.SetSpeed(PlaySpeed);
            while (!controller.HasEnded)
            {
                seen.Add(controller.At);
                yield return null;
            }
            yield return null;
            seen.Add(controller.At);

            Assert.That(seen, Has.All.InRange(controller.FirstTick, controller.EndTick));

            _client.ReplayControl.ReportTick(controller.EndTick + 1);
            Assert.That(controller.At, Is.EqualTo(controller.EndTick), "an executed tick past the end");
            _client.ReplayControl.ReportTick(controller.FirstTick - 1);
            Assert.That(controller.At, Is.EqualTo(controller.FirstTick), "an executed tick before the start");
            RaiseInstalled(controller.EndTick + 1);
            Assert.That(controller.At, Is.EqualTo(controller.EndTick), "an installed tick past the end");
        }

        private void RaiseInstalled(long tick)
        {
            _matchClient.RaiseInstalled(tick);
        }

        [Test]
        public void CurrentAndStartedAreSetAtStartAndClearedAtTeardown()
        {
            Time.timeScale = 0.7f;
            ReplayController announced = null;
            void RecordStarted(ReplayController started) => announced = started;
            ReplayController.Started += RecordStarted;
            try
            {
                Assert.That(ReplayController.Current, Is.Null);

                var controller = CreateController(CreateReplay());

                Assert.That(ReplayController.Current, Is.SameAs(controller));
                Assert.That(announced, Is.SameAs(controller));

                Assert.That(controller.SetSpeed(2), Is.Null);
                Assert.That(Time.timeScale, Is.EqualTo(2f));

                ElympicsMatchTeardown.ReleaseStatics();

                Assert.That(ReplayController.Current, Is.Null);
                Assert.That(Time.timeScale, Is.EqualTo(0.7f));
            }
            finally
            {
                ReplayController.Started -= RecordStarted;
            }
        }

        [Test]
        public void SecondStartWithoutTeardownDetachesTheFirstController()
        {
            var first = CreateController(CreateReplay());

            var second = StartAnotherController(CreateReplay());

            Assert.That(ReplayController.Current, Is.SameAs(second));
            Assert.That(first.SetSpeed(2), Is.Not.Null);
            Assert.That(first.Play(), Is.Not.Null);
            Assert.That(second.SetSpeed(2), Is.Null);
        }

        [Test]
        public void FailedToStartReachesItsSubscribers()
        {
            string reason = null;
            void RecordFailure(string failure) => reason = failure;
            ReplayController.FailedToStart += RecordFailure;
            try
            {
                ReplayController.RaiseFailedToStart("could not download");
            }
            finally
            {
                ReplayController.FailedToStart -= RecordFailure;
            }

            Assert.That(reason, Is.EqualTo("could not download"));
        }

        [Test]
        public void ASubscriberThatThrowsDoesNotBreakTheStart()
        {
            static void RecordStarted(ReplayController _) => throw new InvalidOperationException("subscriber");
            ReplayController.Started += RecordStarted;
            try
            {
                LogAssert.Expect(LogType.Exception, new System.Text.RegularExpressions.Regex("subscriber"));
                Assert.That(CreateController(CreateReplay()), Is.Not.Null);
            }
            finally
            {
                ReplayController.Started -= RecordStarted;
            }
        }

        internal static void ClearLinkedLogic(ElympicsBase elympicsBase) =>
            typeof(ElympicsBase).GetField("linkedLogic", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).SetValue(elympicsBase, Array.Empty<GameObject>());

        private GameSceneLaunchContext CreateLaunchContext(SnapshotReplayLaunchData data, Action<GameSceneInitializer> adopt)
        {
            _clientObject = new GameObject("Elympics Client", typeof(ElympicsClient), typeof(ElympicsBehavioursManager), typeof(ElympicsFactory));
            _client = _clientObject.GetComponent<ElympicsClient>();
            var manager = _clientObject.GetComponent<ElympicsBehavioursManager>();
            manager.factory = _clientObject.GetComponent<ElympicsFactory>();
            var serverObject = new GameObject("Elympics Server", typeof(ElympicsServer));
            ClearLinkedLogic(serverObject.GetComponent<ElympicsServer>());
            return new GameSceneLaunchContext(_client, serverObject.GetComponent<ElympicsServer>(), _config, manager, data.Preloaded, adopt);
        }

        private sealed class OpeningManipulatorHost : IReplayEditorHost
        {
            public IReplayManipulator GetManipulator() => new OpeningManipulator();
            public bool UseServerView => false;
        }

        private sealed class OpeningManipulator : IReplayManipulator
        {
            public void LoadReplay(IReplayManipulatorClient replayClient, SnapshotReplayData replay)
            {
                replayClient.JumpToTick(replay.Snapshots.Keys.Min());
                replayClient.SetIsPlaying(false);
            }

            public void UnloadReplay() { }
            public void SetCurrentTick(long tick) { }
        }

        private sealed class ThrowingManipulatorHost : IReplayEditorHost
        {
            public IReplayManipulator GetManipulator() => new ThrowingManipulator();
            public bool UseServerView => false;
        }

        private sealed class ThrowingManipulator : IReplayManipulator
        {
            public void LoadReplay(IReplayManipulatorClient replayClient, SnapshotReplayData replay) => throw new InvalidOperationException("load");
            public void UnloadReplay() { }
            public void SetCurrentTick(long tick) { }
        }

        [UnityTest]
        public IEnumerator ManipulatorLoadFailureRaisesNoStartedAndLeavesNoController()
        {
#if UNITY_SERVER
            Assert.Ignore("A server build launches ReplayServerInitializer, which has no manipulator.");
#endif
            var data = new SnapshotReplayLaunchData(new InMemorySnapshotAnalysisRetriever(CreateReplay()), null, null, true);
            var started = 0;
            void RecordStarted(ReplayController _) => started++;
            var previousHost = ReplayControllerHooks.Host;
            var fixedDeltaTime = Time.fixedDeltaTime;
            GameSceneInitializer initializer = null;
            var context = CreateLaunchContext(data, adopted => initializer = adopted);
            ReplayControllerHooks.Host = new ThrowingManipulatorHost();
            ReplayController.Started += RecordStarted;
            try
            {
                _ = Assert.Throws<InvalidOperationException>(() => data.Launch(context));

                Assert.That(started, Is.EqualTo(0));
                Assert.That(ReplayController.Current, Is.Null);
            }
            finally
            {
                ReplayController.Started -= RecordStarted;
                initializer?.Dispose();
                ReplayControllerHooks.Host = previousHost;
                Time.fixedDeltaTime = fixedDeltaTime;
            }
            yield break;
        }

        [Test]
        public void AFailureAfterStartedReleasesTheControllerInsteadOfRaisingFailedToStart()
        {
            var failures = new List<string>();
            void RecordFailure(string reason) => failures.Add(reason);
            var controller = CreateController(CreateReplay());
            ReplayController.FailedToStart += RecordFailure;
            try
            {
                ReplayController.ReportLaunchFailure("late");

                Assert.That(failures, Is.Empty);
                Assert.That(ReplayController.Current, Is.Null);
                Assert.That(controller.Play(), Is.EqualTo("replay closed"));
            }
            finally
            {
                ReplayController.FailedToStart -= RecordFailure;
            }
        }

        [Test]
        public void AFailureBeforeStartedRaisesFailedToStartOnce()
        {
            var failures = new List<string>();
            void RecordFailure(string reason) => failures.Add(reason);
            ReplayController.FailedToStart += RecordFailure;
            try
            {
                ReplayController.ReportLaunchFailure("early");

                Assert.That(failures, Is.EqualTo(new[] { "early" }));
            }
            finally
            {
                ReplayController.FailedToStart -= RecordFailure;
            }
        }

        [UnityTest]
        public IEnumerator InstalledManipulatorOpensTheReplayAtTheFirstTickPaused()
        {
#if UNITY_SERVER
            Assert.Ignore("A server build launches ReplayServerInitializer, which has no manipulator.");
#endif
            var data = new SnapshotReplayLaunchData(new InMemorySnapshotAnalysisRetriever(CreateReplay()), null, null, false);
            var previousHost = ReplayControllerHooks.Host;
            var fixedDeltaTime = Time.fixedDeltaTime;
            GameSceneInitializer initializer = null;
            var context = CreateLaunchContext(data, adopted => initializer = adopted);
            ReplayControllerHooks.Host = new OpeningManipulatorHost();
            try
            {
                _ = data.Launch(context);
                var controller = ReplayController.Current!;

                Assert.That(controller.MarkTick, Is.EqualTo(GameStartTick));
                yield return WaitUntilInstalledAndDrawn(controller);

                Assert.That(controller.At, Is.EqualTo(controller.FirstTick));
                Assert.That(controller.IsPlaying, Is.False);
                Assert.That(_client.Tick, Is.EqualTo(controller.FirstTick));
            }
            finally
            {
                initializer?.Dispose();
                ReplayControllerHooks.Host = previousHost;
                Time.fixedDeltaTime = fixedDeltaTime;
            }
        }

        [UnityTest]
        public IEnumerator PreloadedLaunchOpensPausedAtTheGameStartAsTheChosenUser()
        {
#if UNITY_SERVER
            Assert.Ignore("A server build launches ReplayServerInitializer instead of the client initializer.");
#endif
            var replay = CreateReplay();
            var shown = replay.InitData.PlayerData[1].UserId;
            var data = new SnapshotReplayLaunchData(new InMemorySnapshotAnalysisRetriever(replay), shown, null, true);
            Assert.That(data.TryValidate(_config, ElympicsLaunchPlatform.Current, out _), Is.True);

            var fixedDeltaTime = Time.fixedDeltaTime;
            GameSceneInitializer initializer = null;
            var previousHost = ReplayControllerHooks.Host;
            ReplayControllerHooks.Host = null;
            var context = CreateLaunchContext(data, adopted => initializer = adopted);
            try
            {
                _ = data.Launch(context);
                var controller = ReplayController.Current!;

                Assert.That(controller, Is.Not.Null);
                Assert.That(controller.Facts.ShownUserId, Is.EqualTo(shown.ToString()));
                Assert.That(controller.IsPlaying, Is.False);

                yield return WaitUntilInstalledAndDrawn(controller);

                Assert.That(controller.At, Is.EqualTo(GameStartTick));
                Assert.That(_counter.Ticks.Value, Is.EqualTo(GameStartTick + 1));
                Assert.That(_client.ReplayControl.IsPlaying, Is.False);
            }
            finally
            {
                initializer?.Dispose();
                ReplayControllerHooks.Host = previousHost;
                Time.fixedDeltaTime = fixedDeltaTime;
            }
        }
    }

    internal static class ReplayControllerTestExtensions
    {
        public static SnapshotReplayData CopyWithEnd(this SnapshotReplayData data, ReplayEndRecord end) => data.CopyWith(data.GameStartTick, end);

        public static SnapshotReplayData CopyWithGameStartTick(this SnapshotReplayData data, long? gameStartTick) => data.CopyWith(gameStartTick, data.End);

        private static SnapshotReplayData CopyWith(this SnapshotReplayData data, long? gameStartTick, ReplayEndRecord end) => new()
        {
            InitData = data.InitData,
            Snapshots = data.Snapshots,
            GameStartTick = gameStartTick,
            AppliedInputs = data.AppliedInputs,
            ReceivedInputPackets = data.ReceivedInputPackets,
            ReceivedRpcPackets = data.ReceivedRpcPackets,
            InvokedRpcs = data.InvokedRpcs,
            SentRpcs = data.SentRpcs,
            DispatchedCallbacks = data.DispatchedCallbacks,
            SentSnapshots = data.SentSnapshots,
            End = end,
            IsTruncated = data.IsTruncated,
            AppliedInputsByTick = data.AppliedInputsByTick,
        };
    }
}
