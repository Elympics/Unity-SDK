using System;
using System.Collections.Generic;
using MessagePack;
using NUnit.Framework;

namespace Elympics.Tests.Runtime.Snapshots
{
    [TestFixture]
    [Category("ElympicsSnapshot")]
    public class ElympicsSnapshotGameStartTickTests
    {
        private static ElympicsSnapshot CreateSnapshot(long tick, long? startTick)
        {
            var snapshot = ElympicsSnapshot.CreateEmpty();
            snapshot.Tick = tick;
            snapshot.TickToPlayersInputData = new Dictionary<int, TickToPlayerInput>();
            snapshot.GameStartTick = startTick;
            return snapshot;
        }

        [TestCase(null)]
        [TestCase(123L)]
        public void GameStartTickSurvivesSerialization(long? startTick)
        {
            var bytes = MessagePackSerializer.Serialize<IFromServer>(CreateSnapshot(5, startTick));

            var deserialized = (ElympicsSnapshot)MessagePackSerializer.Deserialize<IFromServer>(bytes);

            Assert.That(deserialized.GameStartTick, Is.EqualTo(startTick));
        }

        [TestCase(null)]
        [TestCase(123L)]
        public void GameStartTickSurvivesSerializationWithMetadata(long? startTick)
        {
            var snapshot = new ElympicsSnapshotWithMetadata(CreateSnapshot(5, startTick), DateTime.UtcNow);

            var bytes = MessagePackSerializer.Serialize(snapshot);
            var deserialized = MessagePackSerializer.Deserialize<ElympicsSnapshotWithMetadata>(bytes);

            Assert.That(deserialized.GameStartTick, Is.EqualTo(startTick));
            Assert.That(deserialized.Tick, Is.EqualTo(5));
        }

        [Test]
        public void LegacyFiveElementSnapshotDeserializesWithoutStartTick()
        {
            var bytes = MessagePackSerializer.Serialize(CreateSnapshot(5, 123));
            var reader = new MessagePackReader(bytes);
            _ = reader.ReadArrayHeader();
            var start = reader.Position;
            for (var i = 0; i < 5; i++)
                reader.Skip();
            var firstFive = reader.Sequence.Slice(start, reader.Position);
            var legacyBytes = new byte[1 + firstFive.Length];
            legacyBytes[0] = 0x95; // fixarray of 5 elements, as written before GameStartTick existed
            var offset = 1;
            foreach (var segment in firstFive)
            {
                segment.Span.CopyTo(legacyBytes.AsSpan(offset));
                offset += segment.Length;
            }

            var deserialized = MessagePackSerializer.Deserialize<ElympicsSnapshot>(legacyBytes);

            Assert.That(deserialized.Tick, Is.EqualTo(5));
            Assert.That(deserialized.GameStartTick, Is.Null);
        }

        [Test]
        public void DeepCopyAndCopyConstructorKeepStartTick()
        {
            var snapshot = CreateSnapshot(5, 40);

            Assert.That(ElympicsSnapshot.CreateDeepCopy(snapshot).GameStartTick, Is.EqualTo(40));
            Assert.That(new ElympicsSnapshotWithMetadata(snapshot, DateTime.UtcNow).GameStartTick, Is.EqualTo(40));
        }

        [Test]
        public void ResetToEmptyClearsStartTick()
        {
            var snapshot = CreateSnapshot(5, 40);

            snapshot.ResetToEmpty();

            Assert.That(snapshot.GameStartTick, Is.Null);
        }

        [Test]
        public void MergeTakesReceivedStartTickAndKeepsKnownOneOtherwise()
        {
            var state = CreateSnapshot(1, null);

            state.MergeWithSnapshot(CreateSnapshot(2, 40));
            Assert.That(state.GameStartTick, Is.EqualTo(40));

            state.MergeWithSnapshot(CreateSnapshot(3, null));
            Assert.That(state.GameStartTick, Is.EqualTo(40));
        }

        [TestCase(null)]
        [TestCase(7L)]
        public void LastReadyStartDelaySurvivesSerialization(long? delay)
        {
            var snapshot = CreateSnapshot(5, null);
            snapshot.LastReadyStartDelayTicks = delay;

            var bytes = MessagePackSerializer.Serialize<IFromServer>(snapshot);
            var deserialized = (ElympicsSnapshot)MessagePackSerializer.Deserialize<IFromServer>(bytes);

            Assert.That(deserialized.LastReadyStartDelayTicks, Is.EqualTo(delay));
        }

        [Test]
        public void CopiesKeepAndResetClearsLastReadyStartDelay()
        {
            var player = ElympicsPlayer.FromIndex(1);
            var snapshot = CreateSnapshot(5, null);
            snapshot.LastReadyStartDelayTicks = 7;
            snapshot.LastNotReadyPlayer = player;

            var deepCopy = ElympicsSnapshot.CreateDeepCopy(snapshot);
            Assert.That(deepCopy.LastReadyStartDelayTicks, Is.EqualTo(7));
            Assert.That(deepCopy.LastNotReadyPlayer, Is.EqualTo(player));
            var withMetadata = new ElympicsSnapshotWithMetadata(snapshot, DateTime.UtcNow);
            Assert.That(withMetadata.LastReadyStartDelayTicks, Is.EqualTo(7));
            Assert.That(withMetadata.LastNotReadyPlayer, Is.EqualTo(player));

            snapshot.ResetToEmpty();
            Assert.That(snapshot.LastReadyStartDelayTicks, Is.Null);
            Assert.That(snapshot.LastNotReadyPlayer, Is.Null);
        }

        [Test]
        public void MergeTakesTheReceivedLastReadyStartDelayEvenWhenNull()
        {
            var state = CreateSnapshot(1, null);
            var withDelay = CreateSnapshot(2, null);
            withDelay.LastReadyStartDelayTicks = 7;

            state.MergeWithSnapshot(withDelay);
            Assert.That(state.LastReadyStartDelayTicks, Is.EqualTo(7));

            state.MergeWithSnapshot(CreateSnapshot(3, null));
            Assert.That(state.LastReadyStartDelayTicks, Is.Null);
        }
    }
}
