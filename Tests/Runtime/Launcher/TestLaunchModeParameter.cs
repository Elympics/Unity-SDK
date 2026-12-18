#nullable enable

using System;
using System.Collections;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using System.Threading;
using Elympics.Cysharp.Threading.Tasks;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace Elympics.Tests
{
    [Category("Launcher")]
    public class TestLaunchModeParameter
    {
        private ElympicsGameConfig _config = null!;

        [SetUp]
        public void SetUp()
        {
            _config = ScriptableObject.CreateInstance<ElympicsGameConfig>();
            typeof(ElympicsGameConfig).GetField("snapshotFilePath", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
                .SetValue(_config, "Replays/config");
        }

        [TearDown]
        public void TearDown()
        {
            LogAssert.ignoreFailingMessages = false;
            Object.DestroyImmediate(_config);
        }

        #region LaunchDataFromParameters

        [TestCase("halfRemoteClient", typeof(HalfRemoteClientLaunchData))]
        [TestCase("HALFREMOTESERVER", typeof(HalfRemoteServerLaunchData))]
        [TestCase("singleplayer", typeof(SinglePlayerLaunchData))]
        [TestCase("snapshotReplay", typeof(SnapshotReplayLaunchData))]
        public void EachModeGivesItsLaunchData(string mode, Type expected)
        {
            Assert.That(LaunchDataFromParameters.TryCreate(mode, null, _config, out var data, out var error), Is.True, error);
            Assert.That(data, Is.InstanceOf(expected));
        }

        [TestCase("")]
        [TestCase(null)]
        [TestCase("online")]
        [TestCase("local")]
        public void UnknownModeFails(string? mode)
        {
            Assert.That(LaunchDataFromParameters.TryCreate(mode, null, _config, out var data, out var error), Is.False);
            Assert.That(data, Is.Null);
            Assert.That(error, Does.Contain(LaunchDataFromParameters.HalfRemoteClient));
        }

        [Test]
        public void ReplayPathParameterBeatsConfig()
        {
            _ = LaunchDataFromParameters.TryCreate("snapshotReplay", "https://replays.example/r", _config, out var fromParameter, out _);
            _ = LaunchDataFromParameters.TryCreate("snapshotReplay", null, _config, out var fromConfig, out _);

            Assert.That(((SnapshotReplayLaunchData)fromParameter!).Path, Is.EqualTo("https://replays.example/r"));
            Assert.That(((SnapshotReplayLaunchData)fromConfig!).Path, Is.EqualTo("Replays/config"));
        }

        [Test]
        public void ReplayUserAndPlayerParametersReachTheLaunchData()
        {
            var userId = Guid.NewGuid();

            Assert.That(LaunchDataFromParameters.TryCreate("snapshotReplay", null, _config, out var data, out var error, userId, 1), Is.True, error);

            var replay = (SnapshotReplayLaunchData)data!;
            Assert.That(replay.UserId, Is.EqualTo(userId));
            Assert.That(replay.Player, Is.EqualTo(1));
        }

        [Test]
        public void NegativeReplayPlayerParameterMeansNoPlayer()
        {
            Assert.That(LaunchDataFromParameters.TryCreate("snapshotReplay", null, _config, out var data, out var error, null, -1), Is.True, error);

            Assert.That(((SnapshotReplayLaunchData)data!).Player, Is.Null);
        }

        [Test]
        public void ReplayLaunchDataDtoPassesValidValuesThrough()
        {
            var userId = Guid.NewGuid();
            var dto = new SnapshotReplayLaunchDataDto { path = "Replays/x", userId = userId.ToString(), player = 2 };

            Assert.That(dto.TryToLaunchData(out var data, out var failure), Is.True);

            Assert.That(failure, Is.Null);
            var replay = (SnapshotReplayLaunchData)data!;
            Assert.That(replay.Path, Is.EqualTo("Replays/x"));
            Assert.That(replay.UserId, Is.EqualTo(userId));
            Assert.That(replay.Player, Is.EqualTo(2));
        }

        [Test]
        public void ReplayLaunchDataDtoDefaultsToNoUserAndNoPlayer()
        {
            var dto = new SnapshotReplayLaunchDataDto { path = "Replays/x", player = -1 };

            Assert.That(dto.TryToLaunchData(out var data, out _), Is.True);

            var replay = (SnapshotReplayLaunchData)data!;
            Assert.That(replay.UserId, Is.Null);
            Assert.That(replay.Player, Is.Null);
        }

        [TestCase("abc")]
        [TestCase("0")]
        [TestCase("1")]
        public void ReplayLaunchDataDtoIgnoresANonGuidUserIdWithAWarning(string userId)
        {
            var dto = new SnapshotReplayLaunchDataDto { path = "Replays/x", userId = userId };
            LogAssert.Expect(LogType.Warning, new Regex($"replay user ID \"{userId}\" is not a user ID"));

            Assert.That(dto.TryToLaunchData(out var data, out var failure), Is.True);

            Assert.That(failure, Is.Null);
            Assert.That(((SnapshotReplayLaunchData)data!).UserId, Is.Null);
        }

        [TestCase(null)]
        [TestCase("")]
        [TestCase("  ")]
        public void MissingOrBlankReplayUserIdIsNoUserIdWithoutWarning(string? raw)
        {
            var warnings = CaptureWarnings(() => Assert.That(LaunchDataFromParameters.ParseReplayUserId(raw), Is.Null));

            Assert.That(warnings, Is.Empty);
        }

        [TestCase(null)]
        [TestCase("")]
        [TestCase("  ")]
        [TestCase("-1")]
        [TestCase("-2")]
        public void MissingBlankOrNegativeReplayPlayerIsNoPlayerWithoutWarning(string? raw)
        {
            var warnings = CaptureWarnings(() => Assert.That(LaunchDataFromParameters.ParseReplayPlayer(raw), Is.Null));

            Assert.That(warnings, Is.Empty);
        }

        [TestCase("0", 0)]
        [TestCase("1", 1)]
        [TestCase(" 2 ", 2)]
        public void ReplayPlayerIndexIsPassedOn(string raw, int expected)
        {
            var warnings = CaptureWarnings(() => Assert.That(LaunchDataFromParameters.ParseReplayPlayer(raw), Is.EqualTo(expected)));

            Assert.That(warnings, Is.Empty);
        }

        [TestCase("x")]
        [TestCase("1.5")]
        public void InvalidReplayPlayerWarnsAndIsNoPlayer(string raw)
        {
            LogAssert.Expect(LogType.Warning, new Regex($"replay player \"{raw}\" is not a player index"));

            Assert.That(LaunchDataFromParameters.ParseReplayPlayer(raw), Is.Null);
        }

        [Test]
        public void BlankReplayParametersParseSuccessfully()
        {
            var parameters = new ParameterList();
            parameters.ReplayUserId.SetRawValue("0");
            parameters.ReplayPlayer.SetRawValue("");
            var replayParameters = new Parameter[] { parameters.ReplayUserId, parameters.ReplayPlayer };
            var names = new Dictionary<Parameter, string> { [parameters.ReplayUserId] = "userId", [parameters.ReplayPlayer] = "player" };

            Assert.That(ParameterList.TryParseAllParameters(replayParameters, names), Is.True);
        }

        private static List<string> CaptureWarnings(Action action)
        {
            var warnings = new List<string>();
            void Record(string message, string _, LogType type)
            {
                if (type == LogType.Warning)
                    warnings.Add(message);
            }
            Application.logMessageReceived += Record;
            try
            {
                action();
            }
            finally
            {
                Application.logMessageReceived -= Record;
            }
            return warnings;
        }

        [Test]
        public void GuidReplayUserIdIsPassedOn()
        {
            var userId = Guid.NewGuid();

            Assert.That(LaunchDataFromParameters.ParseReplayUserId(userId.ToString()), Is.EqualTo(userId));
            Assert.That(LaunchDataFromParameters.ParseReplayUserId($" {userId} "), Is.EqualTo(userId));
        }

        [TestCase("abc")]
        [TestCase("0")]
        [TestCase("1")]
        public void NonGuidReplayUserIdWarnsAndIsNoUserId(string raw)
        {
            LogAssert.Expect(LogType.Warning, new Regex($"replay user ID \"{raw}\" is not a user ID"));

            Assert.That(LaunchDataFromParameters.ParseReplayUserId(raw), Is.Null);
        }

        [TestCase("abc")]
        [TestCase("0")]
        [TestCase("")]
        public void ReplayUserIdParameterAcceptsAnyValueWhenParsed(string raw)
        {
            var parameter = new ParameterList().ReplayUserId;
            parameter.SetRawValue(raw);

            Assert.DoesNotThrow(parameter.ValidateAndParseRawValue);
            Assert.That(parameter.GetValue(), Is.EqualTo(raw));
        }

        [Test]
        public void HalfRemoteDataFromParametersResolvesToConfig()
        {
            _ = LaunchDataFromParameters.TryCreate("halfRemoteClient", null, _config, out var data, out _);
            var settings = HalfRemoteClientSettings.Resolve((HalfRemoteClientLaunchData)data!, _config);

            Assert.That(settings.ServerUrl.Host, Is.EqualTo(_config.IpForHalfRemoteMode));
            Assert.That(settings.PlayerIndex, Is.EqualTo(_config.PlayerIndexForHalfRemoteMode));
        }

        #endregion

        #region ExitAfterMatchSink

        [TestCase("MatchEnded")]
        [TestCase("Disconnected")]
        [TestCase("JoinFailed")]
        [TestCase("SceneInitializationFailed")]
        public void SinkExitsExactlyOnce(string report)
        {
            Action<IElympicsMatchLifecycleSink> end = report switch
            {
                "MatchEnded" => sink => sink.MatchEnded(Guid.Empty),
                "Disconnected" => sink => sink.Disconnected(true),
                "JoinFailed" => sink => sink.JoinFailed("x"),
                _ => sink => sink.SceneInitializationFailed(ElympicsLaunchErrorCode.InternalError, "x"),
            };
            LogAssert.ignoreFailingMessages = true;
            var exits = new List<string>();
            IElympicsMatchLifecycleSink sink = new ExitAfterMatchSink((reason, _) => exits.Add(reason));

            sink.MatchJoined();
            Assert.That(exits, Is.Empty);
            end(sink);
            end(sink);
            sink.MatchEnded(Guid.Empty);

            Assert.That(exits, Has.Count.EqualTo(1));
        }

        [TestCase("MatchEnded", false)]
        [TestCase("Disconnected", true)]
        [TestCase("JoinFailed", true)]
        [TestCase("SceneInitializationFailed", true)]
        public void SinkPassesWhetherTheExitIsAnError(string report, bool expectedIsError)
        {
            Action<IElympicsMatchLifecycleSink> end = report switch
            {
                "MatchEnded" => sink => sink.MatchEnded(Guid.Empty),
                "Disconnected" => sink => sink.Disconnected(true),
                "JoinFailed" => sink => sink.JoinFailed("x"),
                _ => sink => sink.SceneInitializationFailed(ElympicsLaunchErrorCode.InternalError, "x"),
            };
            LogAssert.ignoreFailingMessages = true;
            var errors = new List<bool>();
            IElympicsMatchLifecycleSink sink = new ExitAfterMatchSink((_, isError) => errors.Add(isError));

            end(sink);

            Assert.That(errors, Is.EqualTo(new[] { expectedIsError }));
        }

        [Test]
        public void SinkExitsWithAnErrorWhenTheMatchFailedBeforeItEnded()
        {
            LogAssert.ignoreFailingMessages = true;
            var errors = new List<bool>();
            IElympicsMatchLifecycleSink sink = new ExitAfterMatchSink((_, isError) => errors.Add(isError));

            sink.MatchFailed("x");
            Assert.That(errors, Is.Empty);

            sink.MatchEnded(Guid.Empty);
            Assert.That(errors, Is.EqualTo(new[] { true }));
        }

        [Test]
        public void SinkWithoutExitOnMatchEndKeepsRunningButStillExitsOnFailure()
        {
            LogAssert.ignoreFailingMessages = true;
            var exits = new List<string>();
            IElympicsMatchLifecycleSink sink = new ExitAfterMatchSink((reason, _) => exits.Add(reason), null, false);

            sink.MatchEnded(Guid.Empty);
            Assert.That(exits, Is.Empty);

            sink.SceneInitializationFailed(ElympicsLaunchErrorCode.InternalError, "x");
            Assert.That(exits, Has.Count.EqualTo(1));
        }

        #endregion

        #region Launcher and scene driver

        [Test]
        public void LauncherLimitedToParameterMatchRejectsLaunchesAsBusy()
        {
            var events = new List<(string Type, string Payload)>();
            var launcher = CreateParameterLauncher();
            launcher.HostEventEmitted += (type, _, payload) => events.Add((type, payload));

            var result = launcher.LaunchSinglePlayerAsync("a1b2c3d4-0000-0000-0000-000000000001").GetAwaiter().GetResult();

            Assert.That(result.Code, Is.EqualTo(ElympicsLaunchErrorCode.Busy));
            Assert.That(result.Message, Is.EqualTo(DefaultElympicsMatchLauncher.LimitedToParameterMatchMessage));
            Assert.That(launcher.State, Is.EqualTo(MatchLauncherState.Idle));
            Assert.That(events, Has.Count.EqualTo(1));
            Assert.That(events[0].Type, Is.EqualTo("launchFailed"));
        }

        [TestCase("MatchEnded")]
        [TestCase("Disconnected")]
        public void ParameterMatchMovesTheLauncherThroughItsStates(string end)
        {
            LogAssert.ignoreFailingMessages = true;
            var launcher = CreateParameterLauncher();
            var endEvents = 0;
            launcher.MatchEnded += _ => endEvents++;
            launcher.Disconnected += _ => endEvents++;
            var exits = new List<string>();
            IElympicsMatchLifecycleSink sink = new ExitAfterMatchSink((reason, _) => exits.Add(reason), launcher.TrackParameterMatch());

            Assert.That(launcher.State, Is.EqualTo(MatchLauncherState.Loading));
            sink.MatchJoined();
            Assert.That(launcher.State, Is.EqualTo(MatchLauncherState.Running));
            Assert.That(launcher.IsCurrentlyInMatch, Is.True);
            if (end == "MatchEnded")
                sink.MatchEnded(Guid.Empty);
            else
                sink.Disconnected(true);

            Assert.That(launcher.State, Is.EqualTo(MatchLauncherState.Ended));
            Assert.That(endEvents, Is.EqualTo(1));
            Assert.That(exits, Has.Count.EqualTo(1));
        }

        [Test]
        public void ParameterMatchThatFailsToStartLeavesTheLauncherIdle()
        {
            LogAssert.ignoreFailingMessages = true;
            var launcher = CreateParameterLauncher();
            IElympicsMatchLifecycleSink sink = new ExitAfterMatchSink((_, _) => { }, launcher.TrackParameterMatch());

            sink.JoinFailed("x");

            Assert.That(launcher.State, Is.EqualTo(MatchLauncherState.Idle));
        }

        [Test]
        public void ParameterMatchReportsItsLaunchDataUntilItIsIdleAgain()
        {
            LogAssert.ignoreFailingMessages = true;
            var launcher = CreateParameterLauncher();
            var data = new SnapshotReplayLaunchData("replay.snapshots");
            IElympicsMatchLifecycleSink sink = new ExitAfterMatchSink((_, _) => { }, launcher.TrackParameterMatch());

            launcher.SetParameterMatchData(data);
            Assert.That(launcher.ActiveLaunchData, Is.SameAs(data));
            sink.JoinFailed("x");

            Assert.That(launcher.ActiveLaunchData, Is.Null);
            launcher.SetParameterMatchData(data);
            Assert.That(launcher.ActiveLaunchData, Is.Null);
        }

        [UnityTest]
        public IEnumerator ParameterMatchForgetsItsLaunchDataOnceItReturnedToBoot() => UniTask.ToCoroutine(async () =>
        {
            LogAssert.ignoreFailingMessages = true;
            var launcher = CreateParameterLauncher();
            var data = new SnapshotReplayLaunchData("replay.snapshots");
            IElympicsMatchLifecycleSink sink = new ExitAfterMatchSink((_, _) => { }, launcher.TrackParameterMatch());
            launcher.SetParameterMatchData(data);
            sink.MatchJoined();
            sink.MatchEnded(Guid.NewGuid());
            Assert.That(launcher.State, Is.EqualTo(MatchLauncherState.Ended));
            Assert.That(launcher.ActiveLaunchData, Is.SameAs(data));

            var result = await launcher.ReturnToBootAsync("return", CancellationToken.None);

            Assert.That(result.Success, Is.True);
            Assert.That(launcher.State, Is.EqualTo(MatchLauncherState.Idle));
            Assert.That(launcher.ActiveLaunchData, Is.Null);
        });

        [Test]
        public void OnlyALauncherLimitedToTheParameterMatchTracksIt()
        {
            var launcher = new DefaultElympicsMatchLauncher(new NullSceneLoader(), () => null, ElympicsLaunchPlatform.Unrestricted, _ => { });

            Assert.That(launcher.TrackParameterMatch(), Is.Null);
            Assert.That(launcher.State, Is.EqualTo(MatchLauncherState.Idle));
        }

        private static DefaultElympicsMatchLauncher CreateParameterLauncher() =>
            new(new NullSceneLoader(), () => null, ElympicsLaunchPlatform.Unrestricted, _ => { }, limitedToParameterMatch: true);

        private sealed class NullSceneLoader : IElympicsSceneLoader
        {
            public UniTask<bool> LoadSingleAsync(string scenePath) => UniTask.FromResult(false);
            public bool IsInBuild(string scenePath) => false;
            public string ActiveScenePath => "";
            public UniTask ReturnToEmptySceneAsync() => UniTask.CompletedTask;
            public UniTask ReleaseMemoryAsync(bool forceCollect) => UniTask.CompletedTask;
        }

        // Enums by name: the test method is public, the enums internal.
        [TestCase(true, true, "Attached", "OnlineServer")]
        [TestCase(false, true, "Attached", "LaunchModeParameter")]
        [TestCase(false, false, "Attached", "Session")]
        [TestCase(false, false, "Suppressed", "Suppressed")]
        [TestCase(false, false, "NotLauncherDriven", "None")]
        public void DriverFollowsPriority(bool onlineServer, bool launchMode, string attachmentName, string expectedName)
        {
            var attachment = (ElympicsMatchLauncher.SceneAttachment)Enum.Parse(typeof(ElympicsMatchLauncher.SceneAttachment), attachmentName);
            var expected = (GameSceneManager.Driver)Enum.Parse(typeof(GameSceneManager.Driver), expectedName);
            var attached = false;
            var driver = GameSceneManager.ChooseDriver(onlineServer, launchMode, () =>
            {
                attached = true;
                return attachment;
            });

            Assert.That(driver, Is.EqualTo(expected));
            // A scene driven by a parameter never picks up a launcher session.
            Assert.That(attached, Is.EqualTo(!onlineServer && !launchMode));
        }

        [Test]
        public void ManagerIsNotWantedAfterDestroyOrDisable()
        {
            var gameObject = new GameObject(nameof(ManagerIsNotWantedAfterDestroyOrDisable));
            try
            {
                var manager = gameObject.AddComponent<GameSceneManager>();
                Assert.That(manager.IsStillWanted(CancellationToken.None), Is.True);
                Assert.That(manager.IsStillWanted(new CancellationToken(true)), Is.False);

                manager.enabled = false;
                Assert.That(manager.IsStillWanted(CancellationToken.None), Is.False);
            }
            finally
            {
                Object.DestroyImmediate(gameObject);
            }
        }

        #endregion
    }
}
