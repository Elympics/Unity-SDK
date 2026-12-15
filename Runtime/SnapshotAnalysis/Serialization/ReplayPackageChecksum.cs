#nullable enable

using System;
using System.Buffers.Binary;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using MessagePack;
using UnityEngine;

namespace Elympics.SnapshotAnalysis.Serialization
{
    /// <summary>Writes a package followed by 64 bits of the <see cref="Hash128"/> of its compressed bytes, as a MessagePack uint64.</summary>
    internal static class ReplayPackageChecksum
    {
        private const byte Uint64Header = 0xCF;

        public static async Task WritePackageAsync(SnapshotSerializer serializer, Stream target, SnapshotSerializationPackage package)
        {
            using var packageBytes = new MemoryStream();
            await serializer.SerializeToStream(packageBytes, package).ConfigureAwait(false);
            var buffer = packageBytes.GetBuffer();
            var length = (int)packageBytes.Length;
            await target.WriteAsync(buffer, 0, length).ConfigureAwait(false);
            WriteChecksum(target, ComputeChecksum(buffer, 0, length));
        }

        /// <summary>Appends the package to <paramref name="target"/>, which must be positioned at its end.</summary>
        public static void WritePackage(SnapshotSerializer serializer, MemoryStream target, SnapshotSerializationPackage package)
        {
            var start = (int)target.Length;
            serializer.Serialize(target, package);
            WriteChecksum(target, ComputeChecksum(target.GetBuffer(), start, (int)target.Length - start));
        }

        /// <remarks>Keeps the hash's first 64 bits.</remarks>
        public static ulong ComputeChecksum(byte[] data, int offset, int count)
        {
            var hash = Hash128.Compute(data, offset, count);
            return MemoryMarshal.Read<ulong>(MemoryMarshal.AsBytes(MemoryMarshal.CreateReadOnlySpan(ref hash, 1)));
        }

        public static ulong ReadChecksum(ref MessagePackReader reader) => reader.ReadUInt64();

        private static void WriteChecksum(Stream target, ulong checksum)
        {
            Span<byte> bytes = stackalloc byte[9];
            bytes[0] = Uint64Header;
            BinaryPrimitives.WriteUInt64BigEndian(bytes[1..], checksum);
            target.Write(bytes);
        }
    }
}
