using MessagePack;

namespace Elympics.SnapshotAnalysis.Serialization
{
    [MessagePackObject]
    public class SnapshotSerializationPackage
    {
        [Key(0)] public ElympicsSnapshotWithMetadata[] Snapshots;
        /// <summary>The tick the game starts at, once it is scheduled.</summary>
        [Key(1)] public long? GameStartTick;
    }
}
