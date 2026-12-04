#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Elympics.Cysharp.Threading.Tasks;
using Elympics.Editor.Communication;
using UnityEngine;
using UnityEngine.Networking;
using RegionsRoutes = ElympicsApiModels.ApiModels.Regions.Routes;

namespace Elympics.Editor.Config
{
    /// <summary>Checks whether the endpoints chosen in Preferences > Elympics answer.</summary>
    internal static class EndpointHealthCheck
    {
        internal const int TimeoutSeconds = 5;
        private const string HealthPath = "health";

        internal readonly struct Status
        {
            public readonly bool? IsUp;
            public readonly string Text;

            public Status(bool? isUp, string text)
            {
                IsUp = isUp;
                Text = text;
            }
        }

        internal static readonly Status Checking = new(null, "Checking...");
        internal static readonly Status Connected = new(true, "Connected");
        internal static readonly Status WrongUrl = new(false, "Wrong URL");

        public static async UniTask<Status> CheckApiAsync(string apiUrl, CancellationToken ct) =>
            TryParse(apiUrl, out var api)
                ? Describe(await GetAsync(api.AppendPathSegments(RegionsRoutes.AllRegionsRouteUnityFormat), ct))
                : WrongUrl;

        /// <summary>The lobby serves only its WebSocket route, so any HTTP answer below 500 means it is up.</summary>
        public static async UniTask<Status> CheckLobbyAsync(string lobbyUrl, CancellationToken ct)
        {
            if (!TryParse(lobbyUrl, out var lobby))
                return WrongUrl;
            var response = await GetAsync(lobby, ct);
            return response.Result != UnityWebRequest.Result.ConnectionError && response.StatusCode is > 0 and < 500 ? Connected : Describe(response);
        }

        public static async UniTask<Status> CheckPlatformAsync(string platformUrl, CancellationToken ct) =>
            TryParse(platformUrl, out var platform)
                ? Describe(await GetAsync(platform.AppendPathSegments(HealthPath), ct))
                : WrongUrl;

        /// <summary>Clients reach game servers at <c>&lt;region&gt;-&lt;host&gt;</c>, so every region the API lists is checked there.</summary>
        public static async UniTask<Status> CheckGameServersAsync(string gameServersUrl, string apiUrl, CancellationToken ct)
        {
            if (!TryParse(gameServersUrl, out var gameServers))
                return WrongUrl;
            if (!TryParse(apiUrl, out var api))
                return new Status(false, "No regions: wrong API URL");

            var regionsResponse = await GetAsync(api.AppendPathSegments(RegionsRoutes.AllRegionsRouteUnityFormat), ct);
            var regions = regionsResponse.Succeeded ? ParseRegionNames(regionsResponse.Text) : null;
            if (regions == null)
                return new Status(false, "No regions: the API didn't answer");
            if (regions.Count == 0)
                return new Status(false, "The API lists no regions");

            var results = await UniTask.WhenAll(regions.Select(async region =>
            {
                var regionHost = CreateRegionUri(gameServers, region);
                return (Region: region, IsUp: regionHost != null && (await GetAsync(regionHost.AppendPathSegments(HealthPath), ct)).Succeeded);
            }));
            return new Status(results.All(result => result.IsUp),
                string.Join(", ", results.Select(result => $"{result.Region} {(result.IsUp ? "up" : "down")}")));
        }

        internal static List<string>? ParseRegionNames(string? json)
        {
            if (string.IsNullOrEmpty(json))
                return null;
            try
            {
                return JsonUtility.FromJson<AvailableRegionsResponseModel>(json)?.Regions?
                    .Where(region => region != null && !string.IsNullOrEmpty(region.Name))
                    .Select(region => region.Name)
                    .ToList();
            }
            catch (ArgumentException)
            {
                return null;
            }
        }

        private static Status Describe(EditorApiResponse response) => response.Result switch
        {
            UnityWebRequest.Result.Success => Connected,
            UnityWebRequest.Result.ProtocolError => new Status(false, $"HTTP {response.StatusCode}"),
            _ => new Status(false, "Didn't connect"),
        };

        private static Uri? CreateRegionUri(Uri gameServers, string region)
        {
            try
            {
                return new UriBuilder(gameServers) { Host = $"{region}-{gameServers.Host}" }.Uri;
            }
            catch (UriFormatException)
            {
                return null;
            }
        }

        private static UniTask<EditorApiResponse> GetAsync(Uri uri, CancellationToken ct) =>
            ElympicsEditorApi.Transport.SendAsync(new EditorApiRequest { Url = uri.ToString(), TimeoutSeconds = TimeoutSeconds }, ct);

        private static bool TryParse(string url, out Uri uri) =>
            Uri.TryCreate(url.Trim(), UriKind.Absolute, out uri!) && (uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp);
    }
}
