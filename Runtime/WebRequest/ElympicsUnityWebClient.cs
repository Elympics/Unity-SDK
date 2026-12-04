using System;
using System.Linq;
using System.Text;
using System.Threading;
using Elympics.Core.Logger;
using UnityEngine;
using UnityEngine.Networking;

namespace Elympics
{
    internal class ElympicsUnityWebClient : ElympicsWebClient
    {
        protected override void SendRequest<T>(
            string method,
            string url,
            object jsonBody = null,
            string authorization = null,
            Action<Result<T, Exception>> callback = null,
            CancellationToken ct = default)
        {
            var uri = new Uri(url);
            var request = new UnityWebRequest(uri, method)
            {
                downloadHandler = new DownloadHandlerBuffer(),
            };

            string bodyString = null;
            if (jsonBody != null)
            {
                bodyString = SerializeJson(jsonBody);
                var bodyRaw = Encoding.ASCII.GetBytes(bodyString);
                request.uploadHandler = new UploadHandlerRaw(bodyRaw);
                request.SetRequestHeader("Content-Type", "application/json");
            }

            if (authorization != null)
                request.SetRequestHeader("Authorization", authorization);
            request.SetRequestHeader("Accept", "application/json");
            request.SetSdkVersionHeader();
            request.SetTestCertificateHandlerIfNeeded();

            // Request and response bodies stay out of the debug logs: they may carry credentials (e.g. a guest refresh token, a JWT).
            ElympicsLogger.LogDebug($"Sending Web request: {method} {url} ({(string.IsNullOrEmpty(bodyString) ? "no request body" : $"request body: {bodyString.Length} chars")})");
            var asyncOperation = request.SendWebRequest();
            CallCallbackOnCompleted(asyncOperation, callback, ct);
        }

        private static T DeserializeJson<T>(string json)
        {
            return JsonUtility.FromJson<T>(json);
        }

        private static string SerializeJson<T>(T obj)
        {
            return JsonUtility.ToJson(obj);
        }

        private static void CallCallbackOnCompleted<T>(UnityWebRequestAsyncOperation requestOp, Action<Result<T, Exception>> callback, CancellationToken ct)
            where T : class
        {
            void RunCallback(Result<T, Exception> result)
            {
                callback?.Invoke(result);
                requestOp.webRequest.Dispose();
            }

            var canceled = false;
            var ctRegistration = ct.Register(() =>
            {
                requestOp.webRequest.Abort();
                canceled = true;
            });
            requestOp.completed += _ =>
            {
                ctRegistration.Dispose();
                if (canceled)
                {
                    RunCallback(Result<T, Exception>.Failure(new OperationCanceledException()));
                    return;
                }
                ElympicsLogger.LogDebug($"Received response {requestOp.webRequest.responseCode} "
                    + $"from {requestOp.webRequest.url} (response body: {requestOp.webRequest.downloadedBytes} bytes)");
                if (requestOp.webRequest.responseCode != 200)
                {
                    RunCallback(Result<T, Exception>.Failure(
                        new ElympicsException($"{requestOp.webRequest.responseCode} - {requestOp.webRequest.error}\n{requestOp.webRequest.downloadHandler.text}")));
                    return;
                }

                // HACK: handling two cases, i.e. JSON-encoded string and plain text
                if (typeof(T) == typeof(string))
                {
                    var text = requestOp.webRequest.downloadHandler.text;
                    if (text is { Length: >= 2 } && text[0] == '"' && text[^1] == '"' && text.Count(x => x == '"') == 2)
                        text = text[1..^1];
                    RunCallback(Result<T, Exception>.Success((T)(object)text));
                    return;
                }

                T response;
                try
                {
                    response = DeserializeJson<T>(requestOp.webRequest.downloadHandler.text);
                }
                catch (Exception e)
                {
                    RunCallback(Result<T, Exception>.Failure(new ElympicsException($"{requestOp.webRequest.responseCode} - could not deserialize the response body into {typeof(T).Name}: {e.Message}\n{e}")));
                    return;
                }
                RunCallback(Result<T, Exception>.Success(response));
            };
        }
    }
}
