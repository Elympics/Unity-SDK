using System;
using System.Collections.Generic;
using System.Linq;
using Elympics.Cysharp.Threading.Tasks;

namespace Elympics
{
    public static class ElympicsCloudPing
    {
        private const int WarmRequestCount = 3;

        internal static IRegionPingTransport Transport = new UnityRegionPingTransport();
        internal static IRegionPingClock Clock = new StopwatchRegionPingClock();

        public static async UniTask<(string Region, float LatencyMs)> ChooseClosestRegion(IList<string> regions) =>
            await ChooseClosestRegion(await GetRegionModels(regions));

        public static async UniTask<Dictionary<string, TimeSpan>> GetLatencyDataForRegions(IList<string> regions) =>
            await GetLatencyDataForRegions(await GetRegionModels(regions));

        internal static async UniTask<(string Region, float LatencyMs)> ChooseClosestRegion(IList<RegionResponseModel> regions)
        {
            var closestRegion = string.Empty;
            var minLatencyMs = double.MaxValue;
            foreach (var (region, latency) in await GetLatencyDataForRegions(regions))
                if (latency.TotalMilliseconds < minLatencyMs)
                {
                    minLatencyMs = latency.TotalMilliseconds;
                    closestRegion = region;
                }

            return (Region: closestRegion, LatencyMs: (float)minLatencyMs);
        }

        /// <summary>Regions without a ping URL are skipped. Regions that fail to answer are left out of the result.</summary>
        internal static async UniTask<Dictionary<string, TimeSpan>> GetLatencyDataForRegions(IList<RegionResponseModel> regions)
        {
            if (regions == null)
                throw new ArgumentNullException(nameof(regions));
            if (regions.Count == 0)
                throw new ArgumentException("Regions list cannot be empty.", nameof(regions));

            var latencies = new Dictionary<string, TimeSpan>();
            var pinged = new HashSet<string>();
            foreach (var region in regions)
            {
                if (region == null || string.IsNullOrEmpty(region.Name) || string.IsNullOrEmpty(region.UrlPing) || !pinged.Add(region.Name))
                    continue;
                var latencyMs = await MeasureLatencyMs(region.UrlPing);
                if (latencyMs.HasValue)
                    latencies.Add(region.Name, TimeSpan.FromMilliseconds(latencyMs.Value));
            }

            if (pinged.Count == 0)
                throw new ElympicsException("None of the regions has a ping URL.");
            if (latencies.Count == 0)
                throw new ElympicsException("No valid results received. Possible network error.");
            return latencies;
        }

        private static async UniTask<IList<RegionResponseModel>> GetRegionModels(IList<string> regionNames)
        {
            if (regionNames == null)
                throw new ArgumentNullException(nameof(regionNames));
            if (regionNames.Count == 0)
                throw new ArgumentException("Regions list cannot be empty.", nameof(regionNames));

            var available = await ElympicsRegions.GetAvailableRegionModels() ?? throw new ElympicsException("Could not retrieve the available regions.");
            var matching = available.Where(x => x != null && regionNames.Contains(x.Name)).ToList();
            if (matching.Count == 0)
                throw new ElympicsException($"None of the requested regions is available for this game. Fix: pass names from {nameof(ElympicsRegions)}.{nameof(ElympicsRegions.GetAvailableRegions)}().");
            return matching;
        }

        // The first request pays for DNS and the TLS handshake, so it is discarded. It is retried once, because the
        // cold request fails more often than a warm one. A region that fails both is dropped without spending the
        // timeout on the warm requests.
        private static async UniTask<double?> MeasureLatencyMs(string pingUrl)
        {
            if (!await Transport.SendGet(BuildRequestUrl(pingUrl)) && !await Transport.SendGet(BuildRequestUrl(pingUrl)))
                return null;

            double? minLatencyMs = null;
            for (var i = 0; i < WarmRequestCount; i++)
            {
                var start = Clock.GetTimestampMs();
                var succeeded = await Transport.SendGet(BuildRequestUrl(pingUrl));
                var elapsedMs = Clock.GetTimestampMs() - start;
                if (succeeded && (!minLatencyMs.HasValue || elapsedMs < minLatencyMs.Value))
                    minLatencyMs = elapsedMs;
            }
            return minLatencyMs;
        }

        private static string BuildRequestUrl(string pingUrl) => $"{pingUrl}{(pingUrl.Contains('?') ? '&' : '?')}t={DateTime.UtcNow.Ticks}";
    }
}
