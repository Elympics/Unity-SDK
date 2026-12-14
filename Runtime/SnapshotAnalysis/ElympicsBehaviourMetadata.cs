using System.Collections.Generic;
using MessagePack;

namespace Elympics
{
    [MessagePackObject]
    public struct ElympicsBehaviourMetadata
    {
        [Key(0)] public string Name;
        [Key(1)] public int NetworkId;
        // Key 2 held PredictableFor in 0.2.0 files, but ElympicsPlayer is serialized without its index, so it's never read.
        [Key(3)] public string PrefabName;
        [Key(4)] public int PredictableForIndex;
        [Key(5)] public int VisibleForIndex;
        [Key(6)] public int NetUpdateInterval;
        [IgnoreMember] public List<(string, List<(string, string)>)> StateMetadata;

        [IgnoreMember]
        public ElympicsPlayer PredictableFor
        {
            readonly get => ElympicsPlayer.FromIndexExtended(PredictableForIndex);
            set => PredictableForIndex = (int)value;
        }

        [IgnoreMember]
        public ElympicsPlayer VisibleFor
        {
            readonly get => ElympicsPlayer.FromIndexExtended(VisibleForIndex);
            set => VisibleForIndex = (int)value;
        }

        public ElympicsBehaviourMetadata WithStateMetadata(List<(string, List<(string, string)>)> stateMetadata)
        {
            return new ElympicsBehaviourMetadata
            {
                Name = Name,
                NetworkId = NetworkId,
                PredictableForIndex = PredictableForIndex,
                VisibleForIndex = VisibleForIndex,
                NetUpdateInterval = NetUpdateInterval,
                PrefabName = PrefabName,
                StateMetadata = stateMetadata
            };
        }
    }
}
