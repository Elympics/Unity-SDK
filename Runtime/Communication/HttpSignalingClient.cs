#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading;
using Elympics.Communication.Models;
using Elympics.Core.Logger;
using Elympics.Cysharp.Threading.Tasks;
using MatchTcpClients;
using MatchTcpLibrary;
using UnityEngine;
using UnityEngine.Networking;

namespace Elympics
{
    internal class HttpSignalingClient : IGameServerWebSignalingClient
    {
        private const string SignalingRoute = "doSignaling";
        private const string IceServersRoute = "iceServers";

        private readonly Uri _signalingUri;
        private readonly Uri _iceServersUri;
        private readonly LoggerConfig _logger;
        private readonly GameServerClientConfig _config;
        private readonly IceServer[] _providedIceServers;

        /// <param name="providedIceServers">Per-match ICE servers from the join data. When non-empty, they are used and the game server is not asked.</param>
        public HttpSignalingClient(Uri baseUri, Guid matchId, GameServerClientConfig config, IReadOnlyList<IceServer>? providedIceServers = null)
        {
            _providedIceServers = RemoveBrowserBlockedUrls(providedIceServers);
            _signalingUri = baseUri.AppendPathSegments(SignalingRoute, matchId.ToString());
            _iceServersUri = baseUri.AppendPathSegments(IceServersRoute, matchId.ToString());
            _logger = ElympicsLogger.WithClass(typeof(HttpSignalingClient));
            _config = config;
        }

        public async UniTask<IceServer[]> FetchIceServersAsync(TimeSpan timeout, CancellationToken ct = default)
        {
            if (_providedIceServers.Length > 0)
                return _providedIceServers;

            using var request = UnityWebRequest.Get(_iceServersUri);
            request.SetTestCertificateHandlerIfNeeded();

            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            _ = request.SendWebRequest();
            await UniTask.WaitUntil(() => request.isDone, cancellationToken: cts.Token).WithTimeout(timeout, cts.Token);
            cts.Cancel();
            if (!request.isDone)
                request.Abort();
            var response = HandleCompleted(request);
            if (response.IsError || string.IsNullOrEmpty(response.Text))
            {
                Debug.LogWarning($"[Elympics] Failed to fetch ICE servers from {_iceServersUri}: {response.Code} {response.Text ?? "cancelled"}. Proceeding without TURN.");
                return Array.Empty<IceServer>();
            }
            return RemoveBrowserBlockedUrls(JsonUtility.FromJson<IceServersResponse>(response.Text).iceServers);
        }

        /// <summary>
        /// Cloudflare Realtime TURN also lists port 53, which browsers block. The offer is not trickled, so a blocked URL
        /// would stall gathering until it times out. Servers left without any URL are dropped.
        /// </summary>
        internal static IceServer[] RemoveBrowserBlockedUrls(IReadOnlyList<IceServer>? servers)
        {
            var result = new List<IceServer>();
            foreach (var server in servers ?? Array.Empty<IceServer>())
            {
                var urls = (server.urls ?? Array.Empty<string>()).Where(url => !UsesBlockedPort(url)).ToArray();
                if (urls.Length == 0)
                    continue;
                result.Add(new IceServer { urls = urls, username = server.username, credential = server.credential });
            }
            return result.ToArray();
        }

        private static bool UsesBlockedPort(string url)
        {
            var hostAndPort = url.Split('?')[0];
            var portStart = hostAndPort.LastIndexOf(':');
            return portStart > hostAndPort.IndexOf(':') && hostAndPort[(portStart + 1)..] == "53";
        }

        public async UniTask<SignalingResponse> PostOfferAsync(OfferWithCandidates offer, TimeSpan timeout, CancellationToken ct = default)
        {
            var logger = _logger.WithMethodName();
            var rawOffer = Encoding.UTF8.GetBytes(JsonUtility.ToJson(offer));
            using var request = new UnityWebRequest(_signalingUri, UnityWebRequest.kHttpVerbPOST);
            request.uploadHandler = new UploadHandlerRaw(rawOffer) { contentType = "application/json" };
            request.downloadHandler = new DownloadHandlerBuffer();
            request.SetTestCertificateHandlerIfNeeded();

            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            try
            {
                _ = request.SendWebRequest();
            }
            catch (InvalidOperationException e) when (_signalingUri.Scheme == Uri.UriSchemeHttp)
            {
                throw logger.LogExceptionAndReturn(new InsecureHttpNotAllowedException(_signalingUri, e));
            }
            await UniTask.WaitUntil(() => request.isDone, cancellationToken: cts.Token).WithTimeout(timeout, cts.Token);
            cts.Cancel();
            if (!request.isDone)
                request.Abort();
            var response = HandleCompleted(request);
            if (response.Code == 502)
                throw new GameServerClosedException();
            if (response.IsError || string.IsNullOrEmpty(response.Text))
                throw logger.LogExceptionAndReturn(new ElympicsException($"No valid WebRTC answer has been received. Error: {response.Text} ({response.Code})"));

            return JsonUtility.FromJson<SignalingResponse>(response.Text);
        }

        private static WebSignalingClientResponse HandleCompleted(UnityWebRequest webRequest)
        {
            var isError = webRequest.IsConnectionError() || webRequest.IsProtocolError();
            var code = webRequest.responseCode;
            var text = webRequest.IsConnectionError()
                ? webRequest.error
                : webRequest.downloadHandler.text;
            return new WebSignalingClientResponse
            {
                IsError = isError,
                Text = text,
                Code = code
            };
        }

        private struct WebSignalingClientResponse
        {
            public bool IsError;
            public string? Text;
            public long Code;
        }
    }

    /// <summary>Unity refused a plain HTTP request because of the "Allow downloads over HTTP" Player Setting. Retrying can't help.</summary>
    internal sealed class InsecureHttpNotAllowedException : ElympicsException
    {
        public InsecureHttpNotAllowedException(Uri uri, Exception innerException)
            : base($"Unity blocked the HTTP request to {uri.Host}:{uri.Port}: Player Settings > Other Settings > \"Allow downloads over HTTP\" "
                + "allows plain HTTP only to localhost in this Editor or build, and this signaling server is reached over HTTP. "
                + "Fix: set \"Allow downloads over HTTP\" to \"Always allowed\" (or \"Allowed in development builds\" for development builds), "
                + "give the server an https:// address, or run it on this machine and connect to 127.0.0.1.", innerException)
        { }
    }
}
