#nullable enable

using System;
using System.Collections.Generic;
using MessagePack;

namespace Elympics
{
    [MessagePackObject]
    public class ElympicsSnapshot : ElympicsDataWithTick, IFromServer
    {
        internal const int DateTimeWeight = 8;

        [IgnoreMember] public sealed override long Tick { get; set; }
        [Key(1)] public DateTime TickStartUtc { get; set; }
        [Key(2)] public FactoryState Factory { get; set; }
        [Key(3)] public Dictionary<int, byte[]>? Data { get; set; }
        /// <summary>Key is PlayerId as int.</summary>
        [Key(4)] public Dictionary<int, TickToPlayerInput>? TickToPlayersInputData { get; set; }
        // Keys 5 and 6 are taken by ElympicsSnapshotWithMetadata.
        // TODO: extract a key-less superclass of both snapshot types, so that each numbers its keys contiguously ~dsygocki 2026-11-02
        /// <summary>The tick the game starts at, or null while the start isn't scheduled.</summary>
        [Key(7)] public long? GameStartTick { get; set; }
        /// <summary>
        /// The start delay in ticks, sent only to the one human player who isn't ready (<see cref="LastNotReadyPlayer"/>) and only until the start is scheduled; null otherwise.
        /// That player's client adds it to its ready tick to predict <see cref="GameStartTick"/>.
        /// </summary>
        [Key(8)] public long? LastReadyStartDelayTicks { get; set; }
        /// <summary>Server only: the player whose snapshot carries <see cref="LastReadyStartDelayTicks"/>.</summary>
        [IgnoreMember] internal ElympicsPlayer? LastNotReadyPlayer { get; set; }

        public ElympicsSnapshot(FactoryState factory, Dictionary<int, byte[]>? data) : this(-1, default, factory, data, null) { }

        protected ElympicsSnapshot(ElympicsSnapshot snapshot) : this(snapshot.Tick, snapshot.TickStartUtc, snapshot.Factory, snapshot.Data, snapshot.TickToPlayersInputData, snapshot.GameStartTick)
        {
            LastReadyStartDelayTicks = snapshot.LastReadyStartDelayTicks;
            LastNotReadyPlayer = snapshot.LastNotReadyPlayer;
        }

        // GameStartTick and LastReadyStartDelayTicks aren't parameters: MessagePack matches parameters to keys by position, and keys 5 and 6 are missing here.
        [SerializationConstructor]
        public ElympicsSnapshot(long tick, DateTime tickStartUtc, FactoryState factory, Dictionary<int, byte[]>? data, Dictionary<int, TickToPlayerInput>? tickToPlayersInputData)
            : this(tick, tickStartUtc, factory, data, tickToPlayersInputData, null) { }

        public ElympicsSnapshot(long tick, DateTime tickStartUtc, FactoryState factory, Dictionary<int, byte[]>? data, Dictionary<int, TickToPlayerInput>? tickToPlayersInputData, long? gameStartTick)
        {
            Tick = tick;
            TickStartUtc = tickStartUtc;
            Factory = factory;
            Data = data;
            TickToPlayersInputData = tickToPlayersInputData;
            GameStartTick = gameStartTick;
        }

        public static ElympicsSnapshot CreateEmpty() => new(new FactoryState(new Dictionary<int, FactoryPartState>()), new Dictionary<int, byte[]>());

        /// <summary>
        /// Resets this instance to an empty state in place.
        /// Used during reconnect to avoid reallocating the readonly <c>_serverWorldState</c> field in ElympicsClient.
        /// </summary>
        internal void ResetToEmpty()
        {
            Tick = -1;
            TickStartUtc = default;
            Factory.Parts.Clear();
            Data?.Clear();
            TickToPlayersInputData?.Clear();
            GameStartTick = null;
            LastReadyStartDelayTicks = null;
            LastNotReadyPlayer = null;
        }

        /// <summary>Turns this instance into non-recursive deep copy of <paramref name="other"/>.</summary>
        internal static ElympicsSnapshot CreateDeepCopy(ElympicsSnapshot other) =>
            new(other.Tick, other.TickStartUtc, new(new(other.Factory.Parts)), new(other.Data), new(other.TickToPlayersInputData), other.GameStartTick)
            {
                LastReadyStartDelayTicks = other.LastReadyStartDelayTicks,
                LastNotReadyPlayer = other.LastNotReadyPlayer,
            };

        /// <summary>Add data for objects not contained in this snapshot that is present in <paramref name="source"/> to this snapshot.</summary>
        /// <remarks>
        /// This operation assumes that <see cref="Data"/> is sorted by network ID in both this object and in <paramref name="source"/>.
        /// After this operation is performed <see cref="Data"/> in this object is no longer sorted.
        /// </remarks>
        internal void FillMissingFrom(ElympicsSnapshot source)
        {
            if (source.Data == null)
                return;
            if (Data == null)
            {
                Data = new(source.Data);
                return;
            }

            _ = Data.EnsureCapacity(source.Data.Count);

            foreach (var (id, state) in source.Data)
            {
                if (!Data.ContainsKey(id))
                    Data.Add(id, state);
            }
        }

        internal void MergeWithSnapshot(ElympicsSnapshot? receivedSnapshot)
        {
            if (receivedSnapshot == null)
                return;

            if (Tick >= receivedSnapshot.Tick)
                return;

            Tick = receivedSnapshot.Tick;
            TickStartUtc = receivedSnapshot.TickStartUtc;
            GameStartTick = receivedSnapshot.GameStartTick ?? GameStartTick;
            LastReadyStartDelayTicks = receivedSnapshot.LastReadyStartDelayTicks;

            if (Data != null)
            {
                foreach (var (playerId, factoryPartState) in Factory.Parts)
                {
                    if (!receivedSnapshot.Factory.Parts.TryGetValue(playerId, out var receivedFactoryPartState))
                        continue;

                    foreach (var instanceId in factoryPartState.DynamicInstancesState.Instances.Keys)
                    {
                        if (!receivedFactoryPartState.DynamicInstancesState.Instances.ContainsKey(instanceId))
                            _ = Data.Remove(instanceId);
                    }
                }
            }

            Factory = new(new(receivedSnapshot.Factory.Parts));

            if (receivedSnapshot.TickToPlayersInputData != null)
                TickToPlayersInputData = receivedSnapshot.TickToPlayersInputData;

            if (receivedSnapshot.Data != null)
            {
                if (Data == null)
                {
                    Data = receivedSnapshot.Data;
                }
                else
                {
                    foreach (var (id, state) in receivedSnapshot.Data)
                        Data[id] = state;
                }
            }
        }
    }
}
