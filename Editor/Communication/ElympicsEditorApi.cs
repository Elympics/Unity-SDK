#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading;
using Elympics.Cysharp.Threading.Tasks;
using Newtonsoft.Json;
using UnityEngine.Networking;
using RegionsRoutes = ElympicsApiModels.ApiModels.Regions.Routes;

namespace Elympics.Editor.Communication
{
    internal enum EditorApiErrorKind
    {
        NotFound,
        Network,
        Timeout,
        RequestFailed,
        InvalidResponse,
    }

    internal sealed class ElympicsEditorApiException : ElympicsException
    {
        public EditorApiErrorKind Kind { get; }
        public long StatusCode { get; }
        public string Problem { get; }
        public string? Fix { get; }

        public ElympicsEditorApiException(EditorApiErrorKind kind, string message, long statusCode = 0, string? fix = null)
            : base(fix == null ? message : $"{message} Fix: {fix}")
        {
            Kind = kind;
            StatusCode = statusCode;
            Problem = message;
            Fix = fix;
        }
    }

    /// <summary>Anonymous requests to the Elympics API. Throws <see cref="ElympicsEditorApiException"/>.</summary>
    internal static class ElympicsEditorApi
    {
        internal const int JsonTimeoutSeconds = 30;

        internal static IEditorApiTransport Transport = new UnityWebRequestEditorApiTransport();
        internal static Func<string?>? GetApiEndpointOverride;

        private static string ApiEndpoint =>
            GetApiEndpointOverride?.Invoke()
            ?? ElympicsConfig.Load()?.ElympicsApiEndpoint
            ?? throw new ElympicsException($"No ElympicsConfig found in Resources/{ElympicsConfig.PathInResources}.");

        private static string BuildUrl(params string[] segments)
        {
            foreach (var segment in segments)
                if (segment is "." or "..")
                    throw new ArgumentException($"'{segment}' is not a valid URL path segment.", nameof(segments));
            return string.Join("/", new[] { ApiEndpoint.TrimEnd('/') }.Concat(segments.Select(Uri.EscapeDataString)));
        }

        /// <param name="gameId">Empty for every region of the Elympics cloud.</param>
        public static async UniTask<List<RegionResponseModel>> GetRegionsAsync(string? gameId, int? timeoutSeconds = null, CancellationToken ct = default)
        {
            const string action = "Get regions";
            var route = string.IsNullOrEmpty(gameId) ? RegionsRoutes.AllRegionsRouteUnityFormat : RegionsRoutes.RegionForGameIdRoute;
            var segments = route.Split('/').Select(segment => segment == "{0}" ? gameId! : segment).ToArray();
            var request = new EditorApiRequest { Url = BuildUrl(segments) };
            if (timeoutSeconds.HasValue)
                request.TimeoutSeconds = timeoutSeconds.Value;
            var response = await Transport.SendAsync(request, ct);
            if (!response.Succeeded)
                throw ToException(action, response);
            return Deserialize<AvailableRegionsResponseModel>(action, response).Regions?.ToList() ?? new List<RegionResponseModel>();
        }

        internal static T Deserialize<T>(string action, EditorApiResponse response)
        {
            try
            {
                return JsonConvert.DeserializeObject<T>(response.Text ?? string.Empty)
                    ?? throw new ElympicsEditorApiException(EditorApiErrorKind.InvalidResponse, $"{action} failed: the response was empty.", response.StatusCode);
            }
            catch (JsonException e)
            {
                throw new ElympicsEditorApiException(EditorApiErrorKind.InvalidResponse, $"{action} failed: invalid response ({e.Message}).", response.StatusCode);
            }
        }

        internal static ElympicsEditorApiException ToException(string action, EditorApiResponse response)
        {
            if (response.Result is UnityWebRequest.Result.ConnectionError or UnityWebRequest.Result.DataProcessingError)
            {
                var kind = response.Error?.IndexOf("timeout", StringComparison.OrdinalIgnoreCase) >= 0 ? EditorApiErrorKind.Timeout : EditorApiErrorKind.Network;
                return new ElympicsEditorApiException(kind, $"{action} failed: {response.Error}", response.StatusCode);
            }

            var errorKind = response.StatusCode == 404 ? EditorApiErrorKind.NotFound : EditorApiErrorKind.RequestFailed;
            return new ElympicsEditorApiException(errorKind, $"{action} failed: received error response code {response.StatusCode}: {Sanitize(response.Text)}", response.StatusCode);
        }

        private const int MaxBackendTextLength = 500;

        /// <summary>Strips control characters (e.g. terminal escapes) and bounds the length.</summary>
        internal static string? Sanitize(string? text)
        {
            if (string.IsNullOrEmpty(text))
                return text;
            var builder = new StringBuilder(Math.Min(text!.Length, MaxBackendTextLength));
            foreach (var c in text)
            {
                if (builder.Length == MaxBackendTextLength)
                    return builder.Append("… (truncated)").ToString();
                _ = builder.Append(char.IsControl(c) ? ' ' : c);
            }
            return builder.ToString();
        }
    }
}
