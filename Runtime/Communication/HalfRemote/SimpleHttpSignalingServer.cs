using System;
using System.IO;
using System.Net;
using System.Text;
using System.Threading;
using Elympics.Communication.Models;
using Elympics.Core.Logger;
using Elympics.Cysharp.Threading.Tasks;
using UnityConnectors.HalfRemote.Server;
using UnityEngine;

namespace Plugins.Elympics.Runtime.Communication.HalfRemote
{
    internal class SimpleHttpSignalingServer : IDisposable
    {
        private readonly HttpListener _listener;
        private readonly IWebClientInitializer _webClientInitializer;
        private readonly string _uri;

        public SimpleHttpSignalingServer(IWebClientInitializer webClientInitializer, IPEndPoint endPoint)
        {
            _webClientInitializer = webClientInitializer;

            _listener = new HttpListener();
            _uri = FormatPrefix(endPoint);
            _listener.Prefixes.Add(_uri);
        }

        /// <summary>0.0.0.0 listens on every interface. Any other address accepts only requests addressed to it.</summary>
        internal static string FormatPrefix(IPEndPoint endPoint) =>
            $"http://{(endPoint.Address.Equals(IPAddress.Any) ? "*" : endPoint.Address.ToString())}:{endPoint.Port}/";

        public async UniTaskVoid RunAsync(CancellationToken ct)
        {
            try
            {
                if (_uri.Contains("*"))
                    ElympicsLogger.LogWarning("Signaling server listening on all hosts. "
                        + "If it throws \"HttpListenerException: Access Denied.\", run Unity as administrator "
                        + "before starting Half Remote server.");

                _listener.Start();
                ElympicsLogger.LogInfo($"Started listening on {_uri}");
                _ = ct.RegisterWithoutCaptureExecutionContext(() => _listener.Stop());

                while (!ct.IsCancellationRequested && _listener.IsListening)
                    await HandleRequest(ct);
            }
            catch (ObjectDisposedException)
            { }
            catch (OperationCanceledException)
            { }
            // A request in flight when the server stops fails with whatever the closed connection throws.
            catch (Exception) when (ct.IsCancellationRequested)
            { }
            catch (Exception e)
            {
                ElympicsLogger.LogException(e);
            }
            finally
            {
                ElympicsLogger.LogInfo("Signaling server stopped.");
            }
        }

        public void Dispose()
        {
            try
            {
                if (_listener.IsListening)
                    _listener.Stop();
                _listener.Close();
            }
            catch (ObjectDisposedException)
            { }
        }

        private async UniTask HandleRequest(CancellationToken ct)
        {
            HttpListenerResponse response = null;
            try
            {
                var ctx = await _listener.GetContextAsync().AsUniTask().AttachExternalCancellation(ct);

                var request = ctx.Request;
                response = ctx.Response;

                Debug.Log($"Received {request.HttpMethod} request at path {request.Url.AbsolutePath}");
                switch (request.HttpMethod)
                {
                    case "POST":
                    {
                        if (!request.Url.AbsolutePath.StartsWith("/v2/doSignaling/"))
                            response.StatusCode = (int)HttpStatusCode.NotFound;
                        else
                        {
                            response.AddHeader("Access-Control-Allow-Origin", "*");

                            string offer;
                            using (var readStream = new StreamReader(request.InputStream, Encoding.ASCII))
                                offer = await readStream.ReadToEndAsync();

                            var answer = await _webClientInitializer.InitClientAndCreateAnswer(JsonUtility.FromJson<OfferWithCandidates>(offer));
                            if (string.IsNullOrEmpty(answer))
                            {
                                response.StatusCode = (int)HttpStatusCode.InternalServerError;
                                break;
                            }
                            var responseJson = JsonUtility.ToJson(new SignalingResponse
                            {
                                answer = answer,
                                peerId = Guid.Empty.ToString(),
                            });

                            response.StatusCode = (int)HttpStatusCode.OK;
                            response.AddHeader("Content-Type", "application/json");
                            using var writeStream = new StreamWriter(response.OutputStream, Encoding.ASCII);
                            await writeStream.WriteAsync(responseJson);
                            Debug.Log($"Answered {request.HttpMethod} request at path {request.Url.AbsolutePath}:\n{WebRtcWrapper.SdpLogRedaction.Redact(responseJson)}");
                        }

                        break;
                    }
                    case "OPTIONS":
                        response.AddHeader("Access-Control-Allow-Origin", "*");
                        response.AddHeader("Access-Control-Allow-Methods", "POST, OPTIONS");
                        response.AddHeader("Access-Control-Allow-Headers", "content-type, x-requested-with");
                        response.AddHeader("Access-Control-Max-Age", "86400");
                        response.StatusCode = (int)HttpStatusCode.NoContent;
                        break;
                    default:
                        response.StatusCode = (int)HttpStatusCode.NotFound;
                        break;
                }

                response.Close();
            }
            // One bad request, such as a body that isn't an offer, mustn't stop the server.
            catch (Exception e) when ((response != null || e is IOException) && !ct.IsCancellationRequested && _listener.IsListening)
            {
                ElympicsLogger.LogException(e);
                if (response != null)
                    FailResponse(response);
            }
        }

        // Mono's Abort() sends the default 200 when no headers went out yet.
        private static void FailResponse(HttpListenerResponse response)
        {
            try
            {
                response.StatusCode = (int)HttpStatusCode.InternalServerError;
                response.Close();
            }
            catch (Exception)
            {
                response.Abort();
            }
        }
    }
}
