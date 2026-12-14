#nullable enable

using System.IO;
using System.Threading.Tasks;

namespace Elympics.SnapshotAnalysis.Serialization
{
    /// <summary>Writes a package followed by the CRC32 of its compressed bytes, as a MessagePack uint.</summary>
    internal static class ReplayPackageChecksum
    {
        private static readonly uint[] Table = CreateTable();

        public static async Task WritePackageAsync(SnapshotSerializer serializer, Stream target, SnapshotSerializationPackage package)
        {
            using var packageBytes = new MemoryStream();
            await serializer.SerializeToStream(packageBytes, package).ConfigureAwait(false);
            var buffer = packageBytes.GetBuffer();
            var length = (int)packageBytes.Length;
            var crc = ComputeCrc32(buffer, 0, length);
            await target.WriteAsync(buffer, 0, length).ConfigureAwait(false);
            await serializer.SerializeToStream(target, crc).ConfigureAwait(false);
        }

        public static uint ComputeCrc32(byte[] data, int offset, int count)
        {
            var crc = 0xFFFFFFFFu;
            for (var i = offset; i < offset + count; i++)
                crc = Table[(crc ^ data[i]) & 0xFF] ^ (crc >> 8);
            return ~crc;
        }

        private static uint[] CreateTable()
        {
            var table = new uint[256];
            for (uint i = 0; i < table.Length; i++)
            {
                var value = i;
                for (var bit = 0; bit < 8; bit++)
                    value = (value & 1) != 0 ? 0xEDB88320u ^ (value >> 1) : value >> 1;
                table[i] = value;
            }
            return table;
        }
    }
}
