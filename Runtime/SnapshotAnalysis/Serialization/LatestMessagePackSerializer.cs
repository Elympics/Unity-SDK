#nullable enable
using System.IO;
using System.Threading.Tasks;
using MessagePack;

namespace Elympics.SnapshotAnalysis.Serialization
{
    public class LatestMessagePackSerializer : SnapshotSerializer
    {
        private MessagePackSerializerOptions? _options;
        private MessagePackSerializerOptions Options => _options ??= MessagePackSerializer.DefaultOptions.WithCompression(MessagePackCompression.Lz4BlockArray);
        public override Task SerializeVersionToStream(Stream stream, string version) => MessagePackSerializer.SerializeAsync(stream, version);
        public override Task SerializeToStream<T>(Stream stream, T data) => MessagePackSerializer.SerializeAsync(stream, data, Options);
        public override void SerializeVersion(Stream stream, string version) => MessagePackSerializer.Serialize(stream, version);
        public override void Serialize<T>(Stream stream, T data) => MessagePackSerializer.Serialize(stream, data, Options);
    }
}
