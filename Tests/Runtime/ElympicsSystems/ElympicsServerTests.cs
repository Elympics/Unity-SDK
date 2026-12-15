using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Text.RegularExpressions;
using Elympics.ElympicsSystems;
using Elympics.Replication;
using GameEngineCore;
using MessagePack;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace Elympics.Tests
{
    [TestFixture]
    [Category("Core")]
    public class ElympicsServerTests
    {
        private const int MaxPlayers = 2;

        private GameObject _serverObject;
        private TickableElympicsServer _server;
        private RecordingServerUpdateLoop _updateLoop;
        private List<int> _submittedPlayers;

        [SetUp]
        public void SetUp()
        {
            ElympicsWorld.Current = new ElympicsWorld(MaxPlayers);
            _sentMessages.Clear();
            _serverObject = new GameObject("Elympics Server", typeof(TickableElympicsServer), typeof(ElympicsBehavioursManager), typeof(ElympicsFactory));
            _server = _serverObject.GetComponent<TickableElympicsServer>();
            var behavioursManager = _serverObject.GetComponent<ElympicsBehavioursManager>();
            behavioursManager.factory = _serverObject.GetComponent<ElympicsFactory>();
            var config = ScriptableObject.CreateInstance<ElympicsGameConfig>();
            config.maxPlayers = MaxPlayers;
            _updateLoop = new RecordingServerUpdateLoop();
            _server.InitializeInternal(config, null!, behavioursManager, new NullServerPlayerHandler(), null!, _updateLoop);
            // Delays the start, so that tests can act before it.
            SetConfigField("startDelayAfterReadySeconds", 1f);
            behavioursManager.InitializeInternal(_server, MaxPlayers);
            _server.MarkInitialized();
            _submittedPlayers = new List<int>();
            _server.Score.PlayerScoreUpdated += (playerIndex, _, _, _, _) => _submittedPlayers.Add(playerIndex);
        }

        [TearDown]
        public void TearDown()
        {
            LogAssert.ignoreFailingMessages = false;
            Object.DestroyImmediate(_serverObject);
        }

        [Test]
        public void TicksAreFinalizedWhenScoreIsNeverEnabled()
        {
            for (var i = 0; i < 3; i++)
                Assert.DoesNotThrow(_server.RunTick);

            Assert.That(_updateLoop.FinalizedTicks, Is.EqualTo(3));
            Assert.That(_submittedPlayers, Is.Empty);
        }

        [Test]
        public void ScoreEnabledBeforeTheStartIsSubmittedForAllPlayersAtTheStart()
        {
            _server.RunTick();
            _server.Score.Enable();
            _server.Score[1] = 5f;

            _server.RunTick();
            Assert.That(_submittedPlayers, Is.Empty);

            for (var i = 0; i < 100 && !_server.IsGameStarted; i++)
                _server.RunTick();
            _server.RunTick();

            Assert.That(_server.IsGameStarted, Is.True);
            Assert.That(_submittedPlayers, Is.EqualTo(new[] { 0, 1 }));
        }

        [Test]
        public void FinalScoresAreSubmittedOncePerPlayerInTheGameEndingTick()
        {
            for (var i = 0; i < 100 && !_server.IsGameStarted; i++)
                _server.RunTick();
            _server.RunTick();
            Assert.That(_submittedPlayers, Is.EqualTo(new[] { 0, 1 }));
            _submittedPlayers.Clear();

            _server.Score[1] = 5f;
            _server.EndGame();
            _server.RunTick();

            Assert.That(_submittedPlayers, Is.EqualTo(new[] { 0, 1 }));
        }

        [Test]
        public void GameStartIsScheduledOnlyOnceAllHumanPlayersAreReady()
        {
            SetHumanPlayers(0, 1);

            _server.RunTick();
            Assert.That(_server.GameStartTick, Is.Null);

            MarkPlayerReady(0);
            _server.RunTick();
            Assert.That(_server.GameStartTick, Is.Null, "One of two players is ready.");

            MarkPlayerReady(1);
            var tickOfScheduling = _server.Tick;
            _server.RunTick();

            Assert.That(_server.GameStartTick, Is.EqualTo(tickOfScheduling + _server.Config.GetStartDelayTicks(2, true)));
        }

        [TestCase(0f)]
        [TestCase(0.5f)]
        public void SingleHumanGameStartsAtTheReadyTickPlusTheConfiguredDelay(float delaySeconds)
        {
            SetConfigField("startDelayAfterReadySeconds", delaySeconds);
            SetHumanPlayers(0);
            RunTicks(3);

            var readyTick = _server.Tick + 4;
            MarkPlayerReady(0, readyTick);
            _server.RunTick();

            Assert.That(_server.GameStartTick, Is.EqualTo(readyTick + _server.Config.GameStartDelayTicks));
        }

        [Test]
        public void MultiHumanGameStartsAtTheLastReadyTickPlusTheFloor()
        {
            SetConfigField("startDelayAfterReadySeconds", 0f);
            SetHumanPlayers(0, 1);
            MarkPlayerReady(0, _server.Tick + 20);
            _server.RunTick();

            var lastReadyTick = _server.Tick + 3;
            MarkPlayerReady(1, lastReadyTick);
            _server.RunTick();

            Assert.That(_server.GameStartTick, Is.EqualTo(lastReadyTick + _server.Config.GetStartDelayTicks(2, true)));
        }

        [TestCase(1)]
        [TestCase(2)]
        public void LateReadyStartsTheGameTheDelayAfterTheCurrentTick(int humanCount)
        {
            SetConfigField("startDelayAfterReadySeconds", 0f);
            SetHumanPlayers(humanCount == 1 ? new[] { 0 } : new[] { 0, 1 });
            RunTicks(10);
            for (var i = 0; i < humanCount; i++)
                MarkPlayerReady(i, _server.Tick - 3);

            var tickOfScheduling = _server.Tick;
            _server.RunTick();

            var expectedDelay = _server.Config.GetStartDelayTicks(humanCount, true);
            Assert.That(_server.GameStartTick, Is.EqualTo(tickOfScheduling + expectedDelay));
        }

        [Test]
        public void RpcsFromAPredictedStartMovedByALateReadyAreIgnoredWithoutTheWarning()
        {
            SetConfigField("startDelayAfterReadySeconds", 0f);
            SetHumanPlayers(0);
            RunTicks(10);
            var predictedStartTick = _server.Tick - 3;
            MarkPlayerReady(0, predictedStartTick);
            _server.RunTick();

            LogAssert.Expect(LogType.Log, new Regex("the start its late ready message asked for"));
            Assert.That(_server.ShouldIgnorePlayerRpc(CreateRpc(sender: 0, sentOnTick: predictedStartTick + 1)), Is.True);
            LogAssert.Expect(LogType.Warning, new Regex("Ignoring player RPCs sent before the game start"));
            Assert.That(_server.ShouldIgnorePlayerRpc(CreateRpc(sender: 0, sentOnTick: predictedStartTick - 1)), Is.True);
        }

        [Test]
        public void ReadyFarInTheFutureIsClamped()
        {
            SetConfigField("startDelayAfterReadySeconds", 0f);
            SetHumanPlayers(0);
            MarkPlayerReady(0, _server.Tick + 10_000);

            var tickOfScheduling = _server.Tick;
            _server.RunTick();

            Assert.That(_server.GameStartTick, Is.EqualTo(tickOfScheduling + _server.Config.PredictionHorizonTicks));
        }

        [Test]
        public void LocalModeStartsTheConfiguredDelayAfterMarkReadyWithoutTheFloor()
        {
            typeof(ElympicsServer).GetProperty("HandlingClientsInServer", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(_server, true);
            SetConfigField("startDelayAfterReadySeconds", 0f);
            SetHumanPlayers(0, 1);
            _server.MarkReady();

            var tickOfScheduling = _server.Tick;
            _server.RunTick();

            Assert.That(_server.GameStartTick, Is.EqualTo(tickOfScheduling + _server.Config.GameStartDelayTicks));
            Assert.That(_server.GameStartTick, Is.LessThan(tickOfScheduling + _server.Config.GetStartDelayTicks(2, true)));
        }

        [Test]
        public void StartDelayIsSentOnlyToTheLastNotReadyPlayerAndOnlyOnce()
        {
            SetHumanPlayers(0, 1);
            Connect(0, 1);
            AttachRecordingAdapter();
            RunTicks(2);
            Assert.That(_sentMessages, Is.Empty, "Two players aren't ready.");

            MarkPlayerReady(0);
            RunTicks(3);

            Assert.That(_sentMessages, Has.Count.EqualTo(1));
            Assert.That(_sentMessages[0].Player, Is.EqualTo(1));
            Assert.That(((ElympicsStartDelayMessage)_sentMessages[0].Message).DelayTicks, Is.EqualTo(_server.Config.GetStartDelayTicks(2, true)));
        }

        [UnityTest]
        public IEnumerator StartDelayIsSentAgainWhenTheLastNotReadyPlayerReconnects()
        {
            SetHumanPlayers(0, 1);
            Connect(0, 1);
            AttachRecordingAdapter();
            MarkPlayerReady(0);
            _server.RunTick();

            yield return DisconnectThroughTheCallback(1);
            Connect(1);
            _server.RunTick();

            Assert.That(_sentMessages.ConvertAll(sent => $"{sent.Player}:{sent.Message.GetType().Name}"), Is.EqualTo(new[] { "1:ElympicsStartDelayMessage", "1:ElympicsStartDelayMessage" }));
        }

        [UnityTest]
        public IEnumerator StartDelayIsSentAgainWhenTheLastNotReadyPlayerRejoinsWithoutAReportedDisconnect()
        {
            SetHumanPlayers(0, 1);
            Connect(0, 1);
            AttachRecordingAdapter();
            MarkPlayerReady(0);
            _server.RunTick();

            yield return ConnectThroughTheCallback(1);
            _server.RunTick();

            Assert.That(_sentMessages.ConvertAll(sent => $"{sent.Player}:{sent.Message.GetType().Name}"), Is.EqualTo(new[] { "1:ElympicsStartDelayMessage", "1:ElympicsStartDelayMessage" }));
        }

        [Test]
        public void StartDelayIsNotSentToADisconnectedPlayerUntilItConnects()
        {
            SetHumanPlayers(0, 1);
            Connect(0);
            AttachRecordingAdapter();
            MarkPlayerReady(0);

            RunTicks(2);
            Assert.That(_sentMessages, Is.Empty);

            Connect(1);
            _server.RunTick();

            Assert.That(_sentMessages, Has.Count.EqualTo(1));
            Assert.That(_sentMessages[0].Player, Is.EqualTo(1));
        }

        [TestCase(0f)]
        [TestCase(0.5f)]
        public void StartDelayOfASingleHumanIsTheConfiguredDelayTheStartIsScheduledWith(float delaySeconds)
        {
            SetConfigField("startDelayAfterReadySeconds", delaySeconds);
            SetHumanPlayers(0);
            Connect(0);
            AttachRecordingAdapter();
            _server.RunTick();
            var advertisedDelay = ((ElympicsStartDelayMessage)_sentMessages[0].Message).DelayTicks;

            var readyTick = _server.Tick + 2;
            MarkPlayerReady(0, readyTick);
            _server.RunTick();

            Assert.That(advertisedDelay, Is.EqualTo(_server.Config.GameStartDelayTicks));
            Assert.That(_server.GameStartTick - readyTick, Is.EqualTo(advertisedDelay));
        }

        [Test]
        public void StartIsSentToEveryConnectedHumanOnceWhenScheduled()
        {
            SetHumanPlayers(0, 1);
            Connect(0, 1);
            AttachRecordingAdapter();
            MarkPlayerReady(0);
            RunTicks(2);
            _sentMessages.Clear();

            MarkPlayerReady(1);
            RunTicks(3);

            Assert.That(_sentMessages, Has.Count.EqualTo(2));
            Assert.That(_sentMessages.ConvertAll(sent => sent.Player), Is.EquivalentTo(new[] { 0, 1 }));
            Assert.That(_sentMessages.TrueForAll(sent => ((ElympicsGameStartMessage)sent.Message).StartTick == _server.GameStartTick));
        }

        [Test]
        public void StartIsSentToAPlayerConnectingAfterItWasScheduled()
        {
            SetHumanPlayers(0, 1);
            Connect(0);
            AttachRecordingAdapter();
            MarkPlayerReady(0);
            MarkPlayerReady(1);
            RunTicks(2);
            Assert.That(_sentMessages.ConvertAll(sent => sent.Player), Is.EqualTo(new[] { 0 }));

            Connect(1);
            _server.RunTick();

            Assert.That(_sentMessages.ConvertAll(sent => sent.Player), Is.EqualTo(new[] { 0, 1 }));
            Assert.That(_sentMessages[1].Message, Is.TypeOf<ElympicsGameStartMessage>());
        }

        [UnityTest]
        public IEnumerator StartIsSentAgainToAPlayerThatReconnects()
        {
            SetHumanPlayers(0, 1);
            Connect(0, 1);
            AttachRecordingAdapter();
            MarkPlayerReady(0);
            MarkPlayerReady(1);
            RunTicks(2);
            _sentMessages.Clear();

            yield return DisconnectThroughTheCallback(1);
            Connect(1);
            _server.RunTick();

            Assert.That(_sentMessages, Has.Count.EqualTo(1));
            Assert.That(_sentMessages[0].Player, Is.EqualTo(1));
            Assert.That(((ElympicsGameStartMessage)_sentMessages[0].Message).StartTick, Is.EqualTo(_server.GameStartTick));
        }

        [UnityTest]
        public IEnumerator StartIsSentAgainToAPlayerThatRejoinsWithoutAReportedDisconnect()
        {
            SetHumanPlayers(0, 1);
            Connect(0, 1);
            AttachRecordingAdapter();
            MarkPlayerReady(0);
            MarkPlayerReady(1);
            RunTicks(2);
            _sentMessages.Clear();

            yield return ConnectThroughTheCallback(1);
            _server.RunTick();

            Assert.That(_sentMessages, Has.Count.EqualTo(1));
            Assert.That(_sentMessages[0].Player, Is.EqualTo(1));
            Assert.That(((ElympicsGameStartMessage)_sentMessages[0].Message).StartTick, Is.EqualTo(_server.GameStartTick));
        }

        [Test]
        public void StartMessagesAreNotSentInLocalMode()
        {
            typeof(ElympicsServer).GetProperty("HandlingClientsInServer", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(_server, true);
            SetHumanPlayers(0, 1);
            Connect(0, 1);
            AttachRecordingAdapter();
            _server.MarkReady();

            RunTicks(5);

            Assert.That(_server.GameStartTick, Is.Not.Null);
            Assert.That(_sentMessages, Is.Empty);
        }

        [Test]
        public void WithoutReconciliationTheStartIsNotPredictedAndHasTheFloor()
        {
            SetConfigField("reconciliationFrequency", ElympicsGameConfig.ReconciliationFrequencyEnum.Never);
            SetConfigField("startDelayAfterReadySeconds", 0f);
            SetHumanPlayers(0);
            Connect(0);
            AttachRecordingAdapter();
            _server.RunTick();
            Assert.That(_sentMessages, Is.Empty, "No start delay is sent when the client doesn't predict.");

            var readyTick = _server.Tick;
            MarkPlayerReady(0, readyTick);
            _server.RunTick();

            Assert.That(_server.GameStartTick, Is.EqualTo(readyTick + _server.Config.PredictionHorizonTicks));
            Assert.That(_sentMessages, Has.Count.EqualTo(1));
            Assert.That(_sentMessages[0].Message, Is.TypeOf<ElympicsGameStartMessage>());
        }

        [Test]
        public void ReadyWithoutATickFromAnOlderClientGetsTheFloor()
        {
            SetConfigField("startDelayAfterReadySeconds", 0f);
            SetHumanPlayers(0);
            RunTicks(10);
            _server.AddReadyPlayer(ElympicsPlayer.FromIndex(0), null);

            var tickOfScheduling = _server.Tick;
            _server.RunTick();

            Assert.That(_server.GameStartTick, Is.EqualTo(tickOfScheduling + _server.Config.PredictionHorizonTicks));
        }

        [Test]
        public void GameStartIsNotRescheduledOnceSet()
        {
            SetHumanPlayers(0);
            MarkPlayerReady(0);
            _server.RunTick();
            var startTick = _server.GameStartTick;

            _server.RunTick();
            _server.RunTick();

            Assert.That(_server.GameStartTick, Is.EqualTo(startTick));
        }

        // The timeouts are wall-clock based (min. 30 s), so the reference times are moved back instead of waiting.
        [Test]
        public void ReadyTimeoutFromTheFirstConnectionEndsTheMatchWithoutResult()
        {
            LogAssert.ignoreFailingMessages = true;
            SetHumanPlayers(0, 1);
            MarkPlayerReady(0);
            _server.FirstHumanConnectedUtc = DateTime.UtcNow.AddSeconds(-(_server.Config.ReadyTimeoutSeconds + 1));

            _server.RunTick();

            Assert.That(_server.GameStartTick, Is.Null);
            Assert.That(_server.Initialized, Is.False, "The match should have ended.");
            Assert.That(_server.ResolveMatchResult(new ResultMatchPlayerDatas()), Is.Null, "A match that never started has no result.");
        }

        [Test]
        public void ReadyTimeoutIsCountedFromTheFirstConnectionNotFromServerInit()
        {
            SetHumanPlayers(0, 1);
            _server.InitializedUtc = DateTime.UtcNow.AddSeconds(-(_server.Config.ReadyTimeoutSeconds + 1));
            _server.FirstHumanConnectedUtc = DateTime.UtcNow;

            _server.RunTick();

            Assert.That(_server.Initialized, Is.True);
            Assert.That(_server.GameStartTick, Is.Null);
        }

        [Test]
        public void NoPlayerTimeoutEndsTheMatchWhenNoPlayerConnects()
        {
            LogAssert.ignoreFailingMessages = true;
            SetHumanPlayers(0, 1);
            _server.InitializedUtc = DateTime.UtcNow.AddSeconds(-(_server.Config.NoPlayerTimeoutSeconds + 1));

            _server.RunTick();

            Assert.That(_server.Initialized, Is.False, "The match should have ended.");
        }

        [Test]
        public void ReadyTimeoutDoesNotApplyBeforeTheFirstConnection()
        {
            SetHumanPlayers(0, 1);
            _server.InitializedUtc = DateTime.UtcNow.AddSeconds(-(_server.Config.ReadyTimeoutSeconds + 1));
            Assume.That(_server.Config.ReadyTimeoutSeconds + 1, Is.LessThan(_server.Config.NoPlayerTimeoutSeconds));

            _server.RunTick();

            Assert.That(_server.Initialized, Is.True);
        }

        [Test]
        public void GameStartUtcIsTheStartTimeOfTheStartTick()
        {
            var startUtc = new DateTime(2026, 1, 1, 12, 0, 0, DateTimeKind.Utc);
            _server.RunTick();
            var startTick = _server.GameStartTick!.Value;
            while (_server.Tick < startTick)
            {
                Assert.That(_server.GameStartUtc, Is.Null);
                _server.RunTick();
            }

            _server.TickStartUtc = startUtc;
            _server.RunTick();

            Assert.That(_server.GameStartUtc, Is.EqualTo(startUtc));
        }

        [TestCase(TerminationOption.Any, new[] { 1 })]
        [TestCase(TerminationOption.All, new[] { 0, 1 })]
        public void LeavingPlayersEndTheMatchImmediatelyWithoutRejoinTimeout(TerminationOption option, int[] leaving)
        {
            StartGameWithConnectedPlayers(option, rejoinTimeoutSeconds: 0f);

            Disconnect(leaving);
            _server.RunTick();

            Assert.That(_server.Initialized, Is.False, "The match should have ended.");
        }

        [Test]
        public void AllOptionKeepsTheMatchWhileOnePlayerIsConnected()
        {
            StartGameWithConnectedPlayers(TerminationOption.All, rejoinTimeoutSeconds: 0f);

            Disconnect(1);
            RunTicks(5);

            Assert.That(_server.Initialized, Is.True, "One player is still connected.");
        }

        [Test]
        public void NoneOptionNeverEndsTheMatchWhenPlayersLeave()
        {
            StartGameWithConnectedPlayers(TerminationOption.None, rejoinTimeoutSeconds: 0f);

            Disconnect(0, 1);
            RunTicks(5);

            Assert.That(_server.Initialized, Is.True);
        }

        [Test]
        public void RejoinTimeoutEndsTheMatchAtItsDeadline()
        {
            LogAssert.ignoreFailingMessages = true;
            StartGameWithConnectedPlayers(TerminationOption.Any, rejoinTimeoutSeconds: 1f);
            var timeoutTicks = _server.Config.RejoinTimeoutTicks;

            Disconnect(1);
            RunTicks((int)timeoutTicks);
            Assert.That(_server.Initialized, Is.True, "The rejoin timeout hasn't passed yet.");

            _server.RunTick();
            Assert.That(_server.Initialized, Is.False, "The match should have ended.");
        }

        [Test]
        public void RejoiningBeforeTheDeadlineKeepsTheMatchAndResetsTheTimeout()
        {
            LogAssert.ignoreFailingMessages = true;
            StartGameWithConnectedPlayers(TerminationOption.Any, rejoinTimeoutSeconds: 1f);
            var timeoutTicks = (int)_server.Config.RejoinTimeoutTicks;

            Disconnect(1);
            RunTicks(timeoutTicks - 1);
            Connect(1);
            RunTicks(timeoutTicks + 5);
            Assert.That(_server.Initialized, Is.True, "The player rejoined in time.");

            Disconnect(1);
            RunTicks(timeoutTicks);
            Assert.That(_server.Initialized, Is.True, "The timeout restarts when players leave again.");
        }

        [Test]
        public void GameStartHandlerThrowingDoesNotStopOtherHandlers()
        {
            LogAssert.ignoreFailingMessages = true;
            var handlerObject = new GameObject("Handlers", typeof(ElympicsBehaviour));
            handlerObject.transform.SetParent(_serverObject.transform);
            var before = handlerObject.AddComponent<RecordingGameStartHandler>();
            _ = handlerObject.AddComponent<ThrowingGameStartHandler>();
            var after = handlerObject.AddComponent<RecordingGameStartHandler>();
            var behaviour = handlerObject.GetComponent<ElympicsBehaviour>();
            behaviour.InitializeInternal(_server);

            Assert.DoesNotThrow(() => behaviour.OnGameStarted(7));

            Assert.That(before.StartTicks, Is.EqualTo(new[] { 7L }));
            Assert.That(after.StartTicks, Is.EqualTo(new[] { 7L }));
        }

        [TestCase(0, -1, true, Description = "A player RPC sent before the start tick")]
        [TestCase(0, 0, false, Description = "A player RPC sent at the start tick")]
        [TestCase(1, 5, false, Description = "A player RPC sent after the start tick")]
        [TestCase(-2, -1, true, Description = "A local player RPC sent from outside input gathering before the start tick")]
        public void PlayerRpcIsIgnoredOnlyWhenSentBeforeTheStartTick(int sender, long ticksAfterStart, bool expectedIgnored)
        {
            _server.RunTick();
            var startTick = _server.GameStartTick!.Value;

            Assert.That(_server.ShouldIgnorePlayerRpc(CreateRpc(sender, startTick + ticksAfterStart)), Is.EqualTo(expectedIgnored));
        }

        [Test]
        public void PlayerRpcIsIgnoredWhileTheStartIsNotScheduled()
        {
            SetHumanPlayers(0);
            _server.RunTick();

            Assert.That(_server.GameStartTick, Is.Null);
            Assert.That(_server.ShouldIgnorePlayerRpc(CreateRpc(sender: 0, sentOnTick: 100)), Is.True);
        }

        [Test]
        public void PlayerRpcSentAheadOfTheServerIsHeldUntilThePredictedStartIsScheduled()
        {
            SetConfigField("startDelayAfterReadySeconds", 0f);
            SetHumanPlayers(0);
            _server.RunTick();
            var startTick = _server.Tick + 3;
            _server.RpcMessagesToInvoke.Add(CreateRpc(sender: 0, sentOnTick: startTick));

            _server.InvokeQueuedRpcMessages();
            Assert.That(_server.RpcMessagesToInvoke, Has.Count.EqualTo(1), "The ready message hasn't been processed yet.");

            MarkPlayerReady(0, startTick);
            _server.RunTick();
            _server.InvokeQueuedRpcMessages();

            Assert.That(_server.GameStartTick, Is.EqualTo(startTick));
            Assert.That(_server.RpcMessagesToInvoke, Is.Empty);
            Assert.That(_server.ShouldIgnorePlayerRpc(CreateRpc(sender: 0, sentOnTick: startTick)), Is.False);
        }

        [Test]
        public void PlayerRpcNotAheadOfTheServerIsNotHeldBeforeTheStart()
        {
            SetHumanPlayers(0);
            _server.RunTick();
            _server.RpcMessagesToInvoke.Add(CreateRpc(sender: 0, sentOnTick: _server.Tick));

            _server.InvokeQueuedRpcMessages();

            Assert.That(_server.RpcMessagesToInvoke, Is.Empty);
        }

        [Test]
        public void PlayerRpcBeyondThePredictionHorizonIsNotHeld()
        {
            SetHumanPlayers(0);
            _server.RunTick();
            var horizon = _server.Tick + _server.Config.PredictionHorizonTicks;

            Assert.That(_server.ShouldHoldPlayerRpc(CreateRpc(sender: 0, sentOnTick: horizon)), Is.True);
            Assert.That(_server.ShouldHoldPlayerRpc(CreateRpc(sender: 0, sentOnTick: horizon + 1)), Is.False);
        }

        [Test]
        public void ServerRpcIsNotHeldBeforeTheStart()
        {
            SetHumanPlayers(0);
            _server.RunTick();

            Assert.That(_server.ShouldHoldPlayerRpc(CreateRpc(sender: -1, sentOnTick: _server.Tick + 3)), Is.False);
        }

        [UnityTest]
        public IEnumerator PlayerConnectedWaitsForTheTickDispatchPointAndRunsBeforeTheGameStart()
        {
            var recorder = CreateRegisteredCallbackRecorder();
            AttachRecordingAdapter();
            UseTheDefaultUpdateLoop();
            SetHumanPlayers(0, 1);
            Connect(0);
            MarkPlayerReady(0);
            MarkPlayerReady(1);
            for (var i = 0; i < 100 && (_server.GameStartTick is not { } startTick || _server.Tick < startTick); i++)
                _server.RunTick();
            Assert.That(_server.GameStartReached, Is.False);
            Assert.That(_server.IsGameStartedAt(_server.Tick), Is.True, "The next tick reaches the start.");

            yield return ConnectThroughTheCallback(1);
            Assert.That(recorder.Calls, Is.Empty);

            _server.RunTick();

            Assert.That(recorder.Calls, Is.EqualTo(new[] { "connected 1", "started" }));
        }

        [UnityTest]
        public IEnumerator PlayerDisconnectedWaitsForTheTickDispatchPoint()
        {
            var recorder = CreateRegisteredCallbackRecorder();
            AttachRecordingAdapter();
            UseTheDefaultUpdateLoop();

            yield return DisconnectThroughTheCallback(1);
            Assert.That(recorder.Calls, Is.Empty);

            _server.RunTick();

            Assert.That(recorder.Calls, Is.EqualTo(new[] { "disconnected 1" }));
        }

        [UnityTest]
        public IEnumerator CallbackQueuedAfterTheGameEndedRunsInTheNextFrameWithoutATick()
        {
            var recorder = CreateRegisteredCallbackRecorder();
            AttachRecordingAdapter();
            UseTheDefaultUpdateLoop();
            _server.EndGame();
            _server.RunTick();

            yield return DisconnectThroughTheCallback(1);

            Assert.That(recorder.Calls, Is.EqualTo(new[] { "disconnected 1" }));
        }

        private CallbackRecorder CreateRegisteredCallbackRecorder()
        {
            var recorderObject = new GameObject("Callback Recorder", typeof(ElympicsBehaviour), typeof(CallbackRecorder));
            recorderObject.transform.SetParent(_serverObject.transform);
            recorderObject.GetComponent<ElympicsBehaviour>().NetworkId = 1;
            _serverObject.GetComponent<ElympicsBehavioursManager>().InitializeInternal(_server, MaxPlayers);
            return recorderObject.GetComponent<CallbackRecorder>();
        }

        private void UseTheDefaultUpdateLoop()
        {
            var adapter = (GameEngineAdapter)typeof(ElympicsServer).GetField("_gameEngineAdapter", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(_server);
            var defaultLoop = new DefaultServerElympicsUpdateLoop(_serverObject.GetComponent<ElympicsBehavioursManager>(), adapter, _server, _server.Config);
            typeof(ElympicsServer).GetField("_serverElympicsUpdate", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(_server, new DefaultLoopWithRecordedFinalize(defaultLoop, _updateLoop));
        }

        private static ElympicsRpcMessage CreateRpc(int sender, long sentOnTick) => new() { Sender = sender, SentOnTick = sentOnTick };

        private readonly List<(int Player, IFromServer Message)> _sentMessages = new();

        /// <summary>Gives the server a real adapter whose reliable sends are recorded instead of going to a network.</summary>
        private void AttachRecordingAdapter()
        {
            var config = ScriptableObject.CreateInstance<ElympicsGameConfig>();
            config.maxPlayers = MaxPlayers;
            var adapter = new GameEngineAdapter(config);
            var userIds = new[] { Guid.Parse("00000000-046c-0000-0000-000012345678"), Guid.Parse("00000000-046c-0000-0001-000012345678") };
            adapter.Initialize(new InitialMatchData { UserData = new[] { new InitialMatchUserData { UserId = userIds[0] }, new InitialMatchUserData { UserId = userIds[1] } } });
            adapter.InGameDataForPlayerOnReliableChannelGenerated += (data, userId) =>
                _sentMessages.Add((Array.IndexOf(userIds, Guid.Parse(userId)), MessagePackSerializer.Deserialize<IFromServer>(data)));
            typeof(ElympicsServer).GetField("_gameEngineAdapter", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(_server, adapter);
        }

        // The connection callbacks hand their work to the main thread, so it lands a frame later.
        private IEnumerator ConnectThroughTheCallback(int playerIndex)
        {
            _ = typeof(ElympicsServer).GetMethod("OnPlayerConnected", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(_server, new object[] { ElympicsPlayer.FromIndex(playerIndex) });
            yield return null;
        }

        private IEnumerator DisconnectThroughTheCallback(int playerIndex)
        {
            _ = typeof(ElympicsServer).GetMethod("OnPlayerDisconnected", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(_server, new object[] { ElympicsPlayer.FromIndex(playerIndex) });
            yield return null;
        }

        private void SetHumanPlayers(params int[] playerIndices)
        {
            foreach (var index in playerIndices)
                _ = _server.HumanPlayers.Add(ElympicsPlayer.FromIndex(index));
            _server.InitializedUtc = DateTime.UtcNow;
        }

        // The connection and ready callbacks are queued to the main thread, so their effects are applied directly.
        private void MarkPlayerReady(int playerIndex, long? tick = null) => _server.AddReadyPlayer(ElympicsPlayer.FromIndex(playerIndex), tick ?? _server.Tick);

        private void Connect(params int[] playerIndices)
        {
            foreach (var index in playerIndices)
                _ = _server.ConnectedHumans.Add(ElympicsPlayer.FromIndex(index));
            _server.FirstHumanConnectedUtc ??= DateTime.UtcNow;
        }

        private void Disconnect(params int[] playerIndices)
        {
            foreach (var index in playerIndices)
                _ = _server.ConnectedHumans.Remove(ElympicsPlayer.FromIndex(index));
        }

        private void RunTicks(int count)
        {
            for (var i = 0; i < count; i++)
                _server.RunTick();
        }

        private void StartGameWithConnectedPlayers(TerminationOption option, float rejoinTimeoutSeconds)
        {
            SetConfigField("terminateWhenPlayersLeave", option);
            SetConfigField("rejoinTimeoutSeconds", rejoinTimeoutSeconds);
            SetHumanPlayers(0, 1);
            Connect(0, 1);
            MarkPlayerReady(0);
            MarkPlayerReady(1);
            for (var i = 0; i < 100 && !_server.GameStartReached; i++)
                _server.RunTick();
            Assert.That(_server.GameStartReached, Is.True);
        }

        private void SetConfigField(string name, object value) =>
            typeof(ElympicsGameConfig).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(_server.Config, value);

        private class RecordingGameStartHandler : MonoBehaviour, IGameStartHandler
        {
            public List<long> StartTicks { get; } = new();
            public void OnGameStarted(long startTick) => StartTicks.Add(startTick);
        }

        private class ThrowingGameStartHandler : MonoBehaviour, IGameStartHandler
        {
            public void OnGameStarted(long startTick) => throw new InvalidOperationException("Handler failure expected by the test");
        }

        private class TickableElympicsServer : ElympicsServer
        {
            // Frames pass in [UnityTest]s; a frame-driven tick before the test sets the players up would schedule the start.
            protected override bool ShouldDoElympicsUpdate() => false;

            public void MarkInitialized()
            {
                CreateScore(MaxPlayers);
                SetInitialized();
            }

            public void RunTick()
            {
                ElympicsFixedUpdate();
                // Done by DefaultServerElympicsUpdateLoop in a real match.
                NotifyGameStartedIfReached();
                ElympicsLateFixedUpdate();
            }
        }

        private class RecordingServerUpdateLoop : IServerElympicsUpdateLoop
        {
            public int FinalizedTicks { get; private set; }
            public long Tick => FinalizedTicks;
            public ElympicsSnapshot GenerateSnapshot() => new(Tick, default, new FactoryState(new Dictionary<int, FactoryPartState>()), new Dictionary<int, byte[]>(), null);
            public void FinalizeTick(ElympicsSnapshot snapshot) => FinalizedTicks++;
            public void HandleRenderFrame(in RenderData renderData) { }
        }

        /// <summary>Runs the real tick body; the tick count and finalization stay with the recording loop, which needs no network.</summary>
        private class DefaultLoopWithRecordedFinalize : IServerElympicsUpdateLoop
        {
            private readonly DefaultServerElympicsUpdateLoop _defaultLoop;
            private readonly RecordingServerUpdateLoop _recordingLoop;

            public DefaultLoopWithRecordedFinalize(DefaultServerElympicsUpdateLoop defaultLoop, RecordingServerUpdateLoop recordingLoop)
            {
                _defaultLoop = defaultLoop;
                _recordingLoop = recordingLoop;
            }

            public long Tick => _recordingLoop.Tick;
            public ElympicsSnapshot GenerateSnapshot() => _defaultLoop.GenerateSnapshot();
            public void FinalizeTick(ElympicsSnapshot snapshot) => _recordingLoop.FinalizeTick(snapshot);
            public void HandleRenderFrame(in RenderData renderData) { }
        }

        private class CallbackRecorder : MonoBehaviour, IServerHandlerGuid, IGameStartHandler
        {
            public List<string> Calls { get; } = new();
            public void OnServerInit(InitialMatchPlayerDatasGuid initialMatchPlayerDatas) { }
            // Explicit, so that they aren't taken for Unity messages of the same name.
            void IServerHandlerGuid.OnPlayerConnected(ElympicsPlayer player) => Calls.Add($"connected {(int)player}");
            void IServerHandlerGuid.OnPlayerDisconnected(ElympicsPlayer player) => Calls.Add($"disconnected {(int)player}");
            public void OnGameStarted(long startTick) => Calls.Add("started");
        }
    }
}
