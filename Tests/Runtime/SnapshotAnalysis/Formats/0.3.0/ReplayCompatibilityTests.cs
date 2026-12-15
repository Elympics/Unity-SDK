#if UNITY_EDITOR
using System.IO;
using System.Linq;
using Elympics.SnapshotAnalysis;
using Elympics.SnapshotAnalysis.Serialization;
using NUnit.Framework;

namespace Elympics.Tests.SnapshotAnalysis.Formats
{
    public class ReplayCompatibilityTests_0_3_0
    {
        private SnapshotReplayData _replay;

        [SetUp]
        public void SetUp()
        {
            using var stream = new MemoryStream(File.ReadAllBytes(GetFixturePath()));
            _replay = SnapshotDeserializer.DeserializeSnapshots(stream);
        }

        private static string GetFixturePath()
        {
            var package = UnityEditor.PackageManager.PackageInfo.FindForAssembly(typeof(SnapshotDeserializer).Assembly);
            return Path.Combine(package.resolvedPath, "Tests", "Runtime", "SnapshotAnalysis", "Formats", "0.3.0", ReplayFixture_0_3_0.ResourceName);
        }

        [Test]
        public void ReplayIsReadFromAFileStream()
        {
            using var file = File.OpenRead(GetFixturePath());
            var replay = SnapshotDeserializer.DeserializeSnapshots(file);
            Assert.IsFalse(replay.IsTruncated);
            Assert.AreEqual(_replay.Snapshots.Count, replay.Snapshots.Count);
            Assert.AreEqual(_replay.End.EndTick, replay.End.EndTick);
        }

        [Test]
        public void InitDataIsLoaded()
        {
            Assert.AreEqual(ReplayFixture_0_3_0.Version, _replay.InitData.SnapshotSaverVersion);
            Assert.AreEqual(2, _replay.InitData.PlayerData.Count);
            Assert.AreEqual(ReplayFixture_0_3_0.FirstUserId, _replay.InitData.PlayerData[0].UserId);
            Assert.AreEqual(ReplayFixture_0_3_0.SecondUserId, _replay.InitData.PlayerData[1].UserId);
            Assert.IsFalse(_replay.InitData.PlayerData[0].IsBot);
            Assert.IsTrue(_replay.InitData.PlayerData[1].IsBot);
            Assert.AreEqual(ElympicsPlayer.FromIndex(0), _replay.InitData.PlayerData[0].Player);
            Assert.AreEqual(ElympicsPlayer.FromIndex(1), _replay.InitData.PlayerData[1].Player);
            Assert.AreEqual(ReplayFixture_0_3_0.Seed, _replay.InitData.CollectorMatchData.CustomMatchmakingData["seed"]);
            Assert.AreEqual(ReplayFixture_0_3_0.GameStartTick, _replay.GameStartTick);
        }

        [Test]
        public void ReplayIsCompleteAndEndsWithItsEndRecord()
        {
            Assert.IsFalse(_replay.IsTruncated);
            Assert.IsNotNull(_replay.End);
            Assert.AreEqual(ReplayFixture_0_3_0.LastTick, _replay.End.EndTick);
            Assert.AreEqual(ReplayFixture_0_3_0.EndReason, _replay.End.Reason);
            Assert.AreEqual(2, _replay.End.PackageCount);
        }

        [Test]
        public void AllSnapshotsAreLoadedWithRestoredStatesAndMetadata()
        {
            Assert.AreEqual(ReplayFixture_0_3_0.SnapshotCount, _replay.Snapshots.Count);
            for (var tick = 0L; tick <= ReplayFixture_0_3_0.LastTick; tick++)
            {
                var snapshot = _replay.Snapshots[tick];
                Assert.AreEqual(tick, snapshot.Tick);
                foreach (var id in new[] { 1, 2, 3 })
                    CollectionAssert.AreEqual(ReplayFixture_0_3_0.CreateState(id, tick), snapshot.Data[id], $"state {id} at tick {tick}");
                Assert.AreEqual(100, snapshot.Factory.Parts[0].CurrentNetworkId);

                var expected = ReplayFixture_0_3_0.CreateMetadata(tick);
                Assert.AreEqual(expected.Count, snapshot.Metadata.Count, $"metadata at tick {tick}");
                for (var i = 0; i < expected.Count; i++)
                {
                    Assert.AreEqual(expected[i].NetworkId, snapshot.Metadata[i].NetworkId, $"tick {tick}");
                    Assert.AreEqual(expected[i].Name, snapshot.Metadata[i].Name, $"tick {tick}");
                    Assert.AreEqual(expected[i].PrefabName, snapshot.Metadata[i].PrefabName, $"tick {tick}");
                    Assert.AreEqual(expected[i].PredictableFor, snapshot.Metadata[i].PredictableFor, $"tick {tick}");
                    Assert.AreEqual(expected[i].VisibleFor, snapshot.Metadata[i].VisibleFor, $"tick {tick}");
                    Assert.AreEqual(expected[i].NetUpdateInterval, snapshot.Metadata[i].NetUpdateInterval, $"tick {tick}");
                }
            }
        }

        [Test]
        public void MetadataKeepsNonDefaultVisibilityAndUpdateInterval()
        {
            var metadata = _replay.Snapshots[ReplayFixture_0_3_0.MetadataChangeTick - 1].Metadata;
            Assert.AreEqual(ElympicsPlayer.FromIndex(0), metadata[1].VisibleFor);
            Assert.AreEqual(5, metadata[1].NetUpdateInterval);
            Assert.AreEqual(4, _replay.Snapshots[ReplayFixture_0_3_0.MetadataChangeTick].Metadata[1].NetUpdateInterval);
            Assert.AreEqual(ElympicsPlayer.World, metadata[2].VisibleFor);
            Assert.AreEqual(2, metadata[2].NetUpdateInterval);
        }

        [Test]
        public void SnapshotsCarryNoInputWindows()
        {
            Assert.That(_replay.Snapshots.Values, Has.All.Matches<ElympicsSnapshotWithMetadata>(x => x.TickToPlayersInputData == null || x.TickToPlayersInputData.Count == 0));
        }

        [Test]
        public void AppliedInputsAreTakenFromTheLog()
        {
            for (var tick = 0L; tick <= ReplayFixture_0_3_0.LastTick; tick++)
                for (var player = 0; player < 2; player++)
                {
                    var found = _replay.TryGetAppliedInput(tick, player, out var applied);
                    Assert.AreEqual(ReplayFixture_0_3_0.HasInput(tick), found, $"tick {tick} player {player}");
                    if (!found)
                        continue;
                    var repeated = ReplayFixture_0_3_0.IsRepeatedInput(tick, player);
                    Assert.AreEqual(repeated, applied.IsRepeated, $"tick {tick} player {player}");
                    var expected = ReplayFixture_0_3_0.CreateInput(repeated ? tick - 1 : tick, player);
                    Assert.AreEqual(expected.Tick, applied.Input.Tick, $"tick {tick} player {player}");
                    CollectionAssert.AreEqual(expected.Data.Single().Value, applied.Input.Data.Single().Value, $"tick {tick} player {player}");
                }
        }

        [Test]
        public void RepeatedInputAcrossThePackageBoundaryResolvesToThePreviousPackage()
        {
            Assert.AreEqual(0, ReplayFixture_0_3_0.ChunkSize % ReplayFixture_0_3_0.RepeatPeriod);
            Assert.IsTrue(_replay.TryGetAppliedInput(ReplayFixture_0_3_0.ChunkSize, 1, out var applied));
            Assert.IsTrue(applied.IsRepeated);
            Assert.AreEqual(ReplayFixture_0_3_0.ChunkSize - 1, applied.Input.Tick);
            Assert.AreEqual(ElympicsPlayer.FromIndex(1), applied.Input.Player);
        }

        [Test]
        public void AppliedInputLogHasOneRecordPerTickAndPlayer()
        {
            var expected = (ReplayFixture_0_3_0.SnapshotCount - (int)ReplayFixture_0_3_0.GameStartTick) * 2;
            Assert.AreEqual(expected, _replay.AppliedInputs.Count);
            CollectionAssert.AreEqual(new[] { 250L, 500L, 750L, 1000L }, _replay.AppliedInputs.Where(x => x.Repeated).Select(x => x.Tick));
        }

        [Test]
        public void ReceivedInputPacketsKeepOutcomesAndTheBytesOfInputsNeverApplied()
        {
            Assert.AreEqual(4, _replay.ReceivedInputPackets.Count);

            var unreliable = _replay.ReceivedInputPackets[0];
            Assert.AreEqual(0, unreliable.Player);
            Assert.AreEqual(0, unreliable.Connection);
            Assert.AreEqual(ReplayChannel.Unreliable, unreliable.Channel);
            Assert.AreEqual(0, unreliable.Ordinal);
            Assert.AreEqual(ReplayFixture_0_3_0.InputPacketTick, unreliable.ArrivalTick);
            Assert.AreEqual(18, unreliable.LastReceivedSnapshot);
            CollectionAssert.AreEqual(new[] { 21L, 15L, 22L, 3L }, unreliable.Inputs.Select(x => x.Tick));
            CollectionAssert.AreEqual(
                new[] { ReceivedInputOutcome.Buffered, ReceivedInputOutcome.Buffered, ReceivedInputOutcome.Duplicate, ReceivedInputOutcome.OutsideBuffer },
                unreliable.Inputs.Select(x => x.Outcome));
            Assert.IsNull(unreliable.Inputs[0].Input, "an on-time input is in the applied log");
            Assert.IsNull(unreliable.Inputs[2].Input, "a redundant copy keeps no bytes");
            AssertInputKept(unreliable.Inputs[1].Input, 15, 0);
            AssertInputKept(unreliable.Inputs[3].Input, 3, 0);

            var reliable = _replay.ReceivedInputPackets[1];
            Assert.AreEqual(1, reliable.Player);
            Assert.AreEqual(ReplayChannel.Reliable, reliable.Channel);
            Assert.AreEqual(0, reliable.Ordinal);
            Assert.AreEqual(ReplayFixture_0_3_0.ReliableInputPacketTick, reliable.ArrivalTick);
            Assert.AreEqual(590, reliable.LastReceivedSnapshot);
            Assert.IsNull(reliable.Inputs.Single().Input);

            var reconnected = _replay.ReceivedInputPackets[2];
            Assert.AreEqual(1, reconnected.Player);
            Assert.AreEqual(1, reconnected.Connection);
            Assert.AreEqual(ReplayChannel.Reliable, reconnected.Channel);
            Assert.AreEqual(0, reconnected.Ordinal, "ordinals restart with the connection");
            Assert.AreEqual(ReplayFixture_0_3_0.ReconnectPacketTick, reconnected.ArrivalTick);
            Assert.AreEqual(1035, reconnected.LastReceivedSnapshot);
            Assert.IsNull(reconnected.Inputs.Single().Input);

            var trailing = _replay.ReceivedInputPackets[3];
            Assert.AreEqual(ReplayFixture_0_3_0.SnapshotCount, trailing.ArrivalTick);
            Assert.AreEqual(1, trailing.Ordinal);
            AssertInputKept(trailing.Inputs.Single().Input, ReplayFixture_0_3_0.TrailingInputTick, 0);
        }

        [Test]
        public void ReceivedRpcPacketsAndTheirInvocationsAreLoaded()
        {
            Assert.AreEqual(3, _replay.ReceivedRpcPackets.Count);
            var packet = _replay.ReceivedRpcPackets[0];
            Assert.AreEqual(0, packet.Player);
            Assert.AreEqual(0, packet.Connection);
            Assert.AreEqual(ReplayChannel.Reliable, packet.Channel);
            Assert.AreEqual(0, packet.Ordinal);
            Assert.AreEqual(ReplayFixture_0_3_0.RpcPacketTick, packet.ArrivalTick);
            CollectionAssert.AreEqual(ReplayFixture_0_3_0.CreateReceivedRpcOutcomes(), packet.Outcomes);
            var expected = ReplayFixture_0_3_0.CreateReceivedRpcs();
            Assert.AreEqual(expected.Length, packet.Messages.Length);
            for (var i = 0; i < expected.Length; i++)
                AssertRpcRestored(expected[i], packet.Messages[i]);

            Assert.AreEqual(5, _replay.InvokedRpcs.Count);
            var invoked = _replay.InvokedRpcs[0];
            Assert.AreEqual(ReplayFixture_0_3_0.RpcInvokeTick, invoked.Tick);
            Assert.AreEqual(RpcInvokeOutcome.Invoked, invoked.Outcome);
            Assert.AreEqual(0, invoked.IndexInPacket);
            var ignored = _replay.InvokedRpcs[1];
            Assert.AreEqual(RpcInvokeOutcome.Ignored, ignored.Outcome);
            Assert.AreEqual(1, ignored.IndexInPacket);
            foreach (var record in _replay.InvokedRpcs.Take(2))
            {
                Assert.AreEqual(ReplayFixture_0_3_0.RpcInvokeTick, record.Tick);
                Assert.AreEqual(packet.Player, record.Player);
                Assert.AreEqual(packet.Connection, record.Connection);
                Assert.AreEqual(packet.Channel, record.Channel);
                Assert.AreEqual(packet.Ordinal, record.Ordinal);
            }
        }

        [Test]
        public void ReceivedRpcArgumentsOfEverySupportedTypeAndMissingBehaviourAreLoaded()
        {
            var packet = _replay.ReceivedRpcPackets[1];
            Assert.AreEqual(0, packet.Player);
            Assert.AreEqual(0, packet.Connection);
            Assert.AreEqual(1, packet.Ordinal);
            Assert.AreEqual(ReplayFixture_0_3_0.ArgumentPacketTick, packet.ArrivalTick);
            CollectionAssert.AreEqual(ReplayFixture_0_3_0.CreateQueuedOutcomes(2), packet.Outcomes);
            var expected = ReplayFixture_0_3_0.CreateArgumentRpcs();
            for (var i = 0; i < expected.Length; i++)
                AssertRpcRestored(expected[i], packet.Messages[i]);

            var invoked = _replay.InvokedRpcs[2];
            var missing = _replay.InvokedRpcs[3];
            Assert.AreEqual(ReplayFixture_0_3_0.ArgumentInvokeTick, invoked.Tick);
            Assert.AreEqual(RpcInvokeOutcome.Invoked, invoked.Outcome);
            Assert.AreEqual(0, invoked.IndexInPacket);
            Assert.AreEqual(ReplayFixture_0_3_0.ArgumentInvokeTick, missing.Tick);
            Assert.AreEqual(RpcInvokeOutcome.BehaviourMissing, missing.Outcome);
            Assert.AreEqual(1, missing.IndexInPacket);
            Assert.AreEqual(1, missing.Ordinal);
            Assert.AreEqual(99, packet.Messages[missing.IndexInPacket].NetworkId);
        }

        [Test]
        public void SecondConnectionRestartsOrdinalsAndKeepsItsRpcs()
        {
            var packet = _replay.ReceivedRpcPackets[2];
            Assert.AreEqual(1, packet.Player);
            Assert.AreEqual(1, packet.Connection);
            Assert.AreEqual(ReplayChannel.Reliable, packet.Channel);
            Assert.AreEqual(1, packet.Ordinal, "it follows the input packet of the same connection");
            Assert.AreEqual(ReplayFixture_0_3_0.ReconnectPacketTick, packet.ArrivalTick);
            AssertRpcRestored(ReplayFixture_0_3_0.CreateReconnectRpcs().Single(), packet.Messages.Single());

            var invoked = _replay.InvokedRpcs[4];
            Assert.AreEqual(ReplayFixture_0_3_0.ReconnectInvokeTick, invoked.Tick);
            Assert.AreEqual(1, invoked.Player);
            Assert.AreEqual(1, invoked.Connection);
            Assert.AreEqual(1, invoked.Ordinal);
            Assert.AreEqual(RpcInvokeOutcome.Invoked, invoked.Outcome);
        }

        [Test]
        public void SentRpcsKeepTheirChannelAndMessages()
        {
            Assert.AreEqual(2, _replay.SentRpcs.Count);

            var reliable = _replay.SentRpcs[0];
            Assert.AreEqual(ReplayFixture_0_3_0.ReliableSentRpcTick, reliable.Tick);
            Assert.AreEqual(ReplayChannel.Reliable, reliable.Channel);
            Assert.AreEqual(2, reliable.Messages.Length);
            AssertRpcRestored(ReplayFixture_0_3_0.CreateRpc(2, 5, 1, 1, reliable.Tick), reliable.Messages[0]);
            AssertRpcRestored(ReplayFixture_0_3_0.CreateAllArgumentsRpc(2, 1, reliable.Tick), reliable.Messages[1]);

            var unreliable = _replay.SentRpcs[1];
            Assert.AreEqual(ReplayFixture_0_3_0.UnreliableSentRpcTick, unreliable.Tick);
            Assert.AreEqual(ReplayChannel.Unreliable, unreliable.Channel);
            Assert.AreEqual(3, unreliable.Messages.Length);
            AssertRpcRestored(ReplayFixture_0_3_0.CreateRpc(1, 4, 2, 0, unreliable.Tick), unreliable.Messages[0]);
            AssertRpcRestored(ReplayFixture_0_3_0.CreateRpc(3, 6, 3, 0, unreliable.Tick), unreliable.Messages[1]);
            AssertRpcRestored(ReplayFixture_0_3_0.CreateAllArgumentsRpc(3, 0, unreliable.Tick), unreliable.Messages[2]);
        }

        [Test]
        public void DispatchedCallbacksAreLoadedInOrder()
        {
            CollectionAssert.AreEqual(
                new[] { ReplayFixture_0_3_0.FirstConnectTick, ReplayFixture_0_3_0.SecondConnectTick, ReplayFixture_0_3_0.DisconnectTick, ReplayFixture_0_3_0.ReconnectTick },
                _replay.DispatchedCallbacks.Select(x => x.Tick));
            CollectionAssert.AreEqual(
                new[] { ReplayCallbackKind.PlayerConnected, ReplayCallbackKind.PlayerConnected, ReplayCallbackKind.PlayerDisconnected, ReplayCallbackKind.PlayerConnected },
                _replay.DispatchedCallbacks.Select(x => x.Kind));
            CollectionAssert.AreEqual(new[] { 0, 1, 1, 1 }, _replay.DispatchedCallbacks.Select(x => x.Player));
        }

        [Test]
        public void SentSnapshotsListTheObjectsSentToEachPlayer()
        {
            var ticks = Enumerable.Range(0, ReplayFixture_0_3_0.SnapshotCount).Where(x => ReplayFixture_0_3_0.HasSentSnapshot(x)).ToArray();
            Assert.AreEqual(ticks.Length * 2, _replay.SentSnapshots.Count);
            foreach (var tick in ticks)
                for (var player = 0; player < 2; player++)
                {
                    var record = _replay.SentSnapshots[tick / 50 * 2 + player];
                    Assert.AreEqual(tick, record.Tick);
                    Assert.AreEqual(player, record.Player);
                    CollectionAssert.AreEqual(ReplayFixture_0_3_0.CreateSentSnapshotIds(player), record.GetNetworkIds(), $"tick {tick} player {player}");
                }
        }

        private static void AssertInputKept(ElympicsInput input, long tick, int player)
        {
            Assert.IsNotNull(input);
            var expected = ReplayFixture_0_3_0.CreateInput(tick, player);
            Assert.AreEqual(tick, input.Tick);
            Assert.AreEqual(ElympicsPlayer.FromIndex(player), input.Player);
            CollectionAssert.AreEqual(expected.Data.Single().Value, input.Data.Single().Value);
        }

        private static void AssertRpcRestored(ElympicsRpcMessage expected, ElympicsRpcMessage actual)
        {
            Assert.AreEqual(expected.NetworkId, actual.NetworkId);
            Assert.AreEqual(expected.MethodId, actual.MethodId);
            Assert.AreEqual(expected.Sender, actual.Sender);
            Assert.AreEqual(expected.SentOnTick, actual.SentOnTick);
            Assert.AreEqual(expected.ExecuteNotBeforeTick, actual.ExecuteNotBeforeTick);
            Assert.AreEqual(expected.Arguments.Length, actual.Arguments.Length);
            for (var i = 0; i < expected.Arguments.Length; i++)
            {
                if (expected.Arguments[i] == null)
                {
                    Assert.IsNull(actual.Arguments[i], $"argument {i}");
                    continue;
                }
                var restored = System.Convert.ChangeType(actual.Arguments[i], expected.Arguments[i].GetType(), System.Globalization.CultureInfo.InvariantCulture);
                Assert.AreEqual(expected.Arguments[i], restored, $"argument {i} ({expected.Arguments[i].GetType().Name})");
            }
        }
    }
}
#endif
