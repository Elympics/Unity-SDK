#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using Elympics.Core.Logger;
using MessagePack;

namespace Elympics.SnapshotAnalysis.Serialization
{
    internal static partial class SnapshotDeserializer
    {
        /// <summary>Reads every version in <see cref="SerializationUtil.ReadableVersions"/>. Before 0.3.0 there are no logs and no checksums.</summary>
        private class LatestMessagePackDeserializer : Deserializer
        {
            private static readonly Version LogsAndChecksumsVersion = new(0, 3, 0);
            private readonly bool _hasLogsAndChecksums;
            private MessagePackSerializerOptions? _options;
            private readonly Dictionary<int, byte[]> _unpackSourceData = new();
            private List<ElympicsBehaviourMetadata>? _lastMetadata;
            private byte[]? _packageBytes;
            private long _packageBytesStart;
            private int _packageBytesEnd;

            public LatestMessagePackDeserializer(Version version) => _hasLogsAndChecksums = version >= LogsAndChecksumsVersion;

            public override SnapshotReplayData DeserializeSnapshots(Stream stream)
            {
                _options ??= MessagePackSerializer.DefaultOptions.WithCompression(MessagePackCompression.Lz4BlockArray);
                var initData = MessagePackSerializer.Deserialize<SnapshotSaverInitData>(stream, _options);
                RestorePlayerIndexes(initData);
                var snapshots = new Dictionary<long, ElympicsSnapshotWithMetadata>();
                var appliedInputs = new List<AppliedInputRecord>();
                var receivedInputPackets = new List<ReceivedInputPacketRecord>();
                var receivedRpcPackets = new List<ReceivedRpcPacketRecord>();
                var invokedRpcs = new List<RpcInvokeRecord>();
                var sentRpcs = new List<SentRpcRecord>();
                var callbacks = new List<DispatchedCallbackRecord>();
                var sentSnapshots = new List<SentSnapshotRecord>();

                long? gameStartTick = null;
                ReplayEndRecord? end = null;
                var packageCount = 0;
                var unchangedIds = new List<int>();
                while (stream.Position < stream.Length)
                {
                    var package = ReadPackage(stream, packageCount + 1);
                    packageCount++;
                    gameStartTick = package.GameStartTick ?? gameStartTick;
                    foreach (var deserialized in package.Snapshots)
                    {
                        RestoreStates(deserialized, unchangedIds);
                        RestoreMetadata(deserialized);
                        snapshots.Add(deserialized.Tick, deserialized);
                    }
                    // Chunks and their logs are in tick order, so appending keeps tick order.
                    AddAll(appliedInputs, package.AppliedInputs);
                    RestoreReceivedInputs(package.ReceivedInputPackets);
                    AddAll(receivedInputPackets, package.ReceivedInputPackets);
                    AddAll(receivedRpcPackets, package.ReceivedRpcPackets);
                    AddAll(invokedRpcs, package.InvokedRpcs);
                    AddAll(sentRpcs, package.SentRpcs);
                    AddAll(callbacks, package.DispatchedCallbacks);
                    AddAll(sentSnapshots, package.SentSnapshots);
                    end = package.End ?? end;
                }
                ElympicsLogger.LogDebug($"Read {snapshots.Count} snapshots in {packageCount} packages.");

                var isTruncated = false;
                if (_hasLogsAndChecksums)
                {
                    if (end is null)
                    {
                        isTruncated = true;
                        ElympicsLogger.LogWarning("The replay has no end record, so it is truncated: the match may have lasted longer than this file shows.");
                    }
                    else if (end.PackageCount != packageCount)
                        throw new InvalidDataException($"The replay has {packageCount} packages, but its end record counts {end.PackageCount}: packages are missing.");
                }

                return new SnapshotReplayData
                {
                    InitData = initData,
                    Snapshots = snapshots,
                    GameStartTick = gameStartTick,
                    AppliedInputs = appliedInputs,
                    ReceivedInputPackets = receivedInputPackets,
                    ReceivedRpcPackets = receivedRpcPackets,
                    InvokedRpcs = invokedRpcs,
                    SentRpcs = sentRpcs,
                    DispatchedCallbacks = callbacks,
                    SentSnapshots = sentSnapshots,
                    End = end,
                    IsTruncated = isTruncated,
                    AppliedInputsByTick = _hasLogsAndChecksums ? ResolveRepeatedInputs(appliedInputs) : null,
                };
            }

            private SnapshotSerializationPackage ReadPackage(Stream stream, int number)
            {
                var start = stream.Position;
                try
                {
                    if (!_hasLogsAndChecksums)
                        return MessagePackSerializer.Deserialize<SnapshotSerializationPackage>(stream, _options);

                    if (_packageBytes == null)
                    {
                        if (stream is MemoryStream memory && memory.TryGetBuffer(out var buffer) && buffer.Array != null)
                        {
                            _packageBytes = buffer.Array;
                            _packageBytesStart = -buffer.Offset;
                            _packageBytesEnd = buffer.Offset + buffer.Count;
                        }
                        else
                        {
                            _packageBytesStart = start;
                            _packageBytes = ReadToEnd(stream);
                            _packageBytesEnd = _packageBytes.Length;
                        }
                    }
                    var offset = (int)(start - _packageBytesStart);
                    var reader = new MessagePackReader(new ReadOnlyMemory<byte>(_packageBytes, offset, _packageBytesEnd - offset));
                    reader.Skip();
                    var packageLength = (int)reader.Consumed;
                    var expected = ReplayPackageChecksum.ReadChecksum(ref reader);
                    var actual = ReplayPackageChecksum.ComputeChecksum(_packageBytes, offset, packageLength);
                    if (expected != actual)
                        throw new InvalidDataException($"The replay is corrupted: package {number} has checksum {actual:X16}, but {expected:X16} was written.");
                    stream.Position = start + reader.Consumed;
                    return MessagePackSerializer.Deserialize<SnapshotSerializationPackage>(new ReadOnlyMemory<byte>(_packageBytes, offset, packageLength), _options);
                }
                catch (InvalidDataException)
                {
                    throw;
                }
                catch (Exception e)
                {
                    throw new InvalidDataException($"The replay is corrupted or ends inside package {number}.", e);
                }
            }

            private static byte[] ReadToEnd(Stream stream)
            {
                var bytes = new byte[stream.Length - stream.Position];
                var read = 0;
                while (read < bytes.Length)
                {
                    var count = stream.Read(bytes, read, bytes.Length - read);
                    if (count == 0)
                        throw new EndOfStreamException();
                    read += count;
                }
                return bytes;
            }

            private void RestoreStates(ElympicsSnapshotWithMetadata snapshot, List<int> unchangedIds)
            {
                // A null state is unchanged since the last snapshot that had one. Filled in after enumerating,
                // as writing to a dictionary while enumerating it throws on Mono.
                var data = snapshot.Data!;
                unchangedIds.Clear();
                foreach (var (id, state) in data)
                {
                    if (state != null)
                        _unpackSourceData[id] = state;
                    else
                        unchangedIds.Add(id);
                }
                foreach (var id in unchangedIds)
                    data[id] = _unpackSourceData[id];
            }

            private void RestoreMetadata(ElympicsSnapshotWithMetadata snapshot)
            {
                // A null list is unchanged since the last snapshot that had one.
                if (snapshot.Metadata is null)
                {
                    snapshot.Metadata = _lastMetadata!;
                    return;
                }
                if (!_hasLogsAndChecksums)
                    for (var i = 0; i < snapshot.Metadata.Count; i++)
                    {
                        var metadata = snapshot.Metadata[i];
                        metadata.VisibleFor = ElympicsPlayer.All;
                        metadata.NetUpdateInterval = 1;
                        snapshot.Metadata[i] = metadata;
                    }
                _lastMetadata = snapshot.Metadata;
            }

            // ElympicsPlayer serializes as an empty array, so every player reads back as player 0. The recorder writes the players in index order.
            private static void RestorePlayerIndexes(SnapshotSaverInitData initData)
            {
                if (initData.PlayerData == null)
                    return;
                for (var i = 0; i < initData.PlayerData.Count; i++)
                    initData.PlayerData[i].Player = ElympicsPlayer.FromIndex(i);
            }

            private static void RestoreReceivedInputs(ReceivedInputPacketRecord[]? packets)
            {
                if (packets == null)
                    return;
                foreach (var packet in packets)
                    foreach (var record in packet.Inputs)
                    {
                        if (record.Input == null)
                            continue;
                        record.Input.Tick = record.Tick;
                        record.Input.Player = ElympicsPlayer.FromIndex(packet.Player);
                    }
            }

            private static void AddAll<T>(List<T> target, T[]? source)
            {
                if (source != null)
                    target.AddRange(source);
            }

            private static Dictionary<(long Tick, int Player), AppliedInput> ResolveRepeatedInputs(List<AppliedInputRecord> records)
            {
                var result = new Dictionary<(long, int), AppliedInput>(records.Count);
                var lastInputs = new Dictionary<int, ElympicsInput>();
                foreach (var record in records)
                {
                    ElympicsInput input;
                    if (record.Repeated)
                        input = lastInputs.TryGetValue(record.Player, out var last)
                            ? new ElympicsInput { Tick = record.Tick, Player = ElympicsPlayer.FromIndex(record.Player), Data = last.Data }
                            : new ElympicsInput { Tick = record.Tick, Player = ElympicsPlayer.FromIndex(record.Player) };
                    else
                    {
                        input = record.Input ?? new ElympicsInput();
                        input.Tick = record.Tick;
                        input.Player = ElympicsPlayer.FromIndex(record.Player);
                        lastInputs[record.Player] = input;
                    }
                    result[(record.Tick, record.Player)] = new AppliedInput { Input = input, IsRepeated = record.Repeated };
                }
                return result;
            }
        }
    }
}
