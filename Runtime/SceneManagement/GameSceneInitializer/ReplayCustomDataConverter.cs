#nullable enable

using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using Elympics.SnapshotAnalysis;

namespace Elympics
{
    internal static class ReplayCustomDataConverter
    {
        internal static Dictionary<Guid, IReadOnlyDictionary<string, string>> CreateRoomData(CollectorMatchData match) =>
            match.CustomRoomData == null
                ? new Dictionary<Guid, IReadOnlyDictionary<string, string>>()
                : match.CustomRoomData.ToDictionary(x => x.Key, x => (IReadOnlyDictionary<string, string>)new ReadOnlyDictionary<string, string>(x.Value));

        internal static Dictionary<string, string> CreateMatchmakingData(CollectorMatchData match) =>
            match.CustomMatchmakingData == null
                ? new Dictionary<string, string>()
                : match.CustomMatchmakingData.ToDictionary(x => x.Key, x => x.Value);
    }
}
