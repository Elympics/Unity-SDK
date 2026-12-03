#nullable enable

using System;
using System.Threading;
using Elympics.Core.Logger;
using Elympics.Cysharp.Threading.Tasks;
using UnityEngine.Networking;

namespace Elympics.Editor.Communication
{
    internal sealed class EditorApiRequest
    {
        public string Url = null!;
        public int TimeoutSeconds = ElympicsEditorApi.JsonTimeoutSeconds;
    }

    internal readonly struct EditorApiResponse
    {
        public readonly long StatusCode;
        public readonly string? Text;
        public readonly string? Error;
        public readonly UnityWebRequest.Result Result;

        public EditorApiResponse(long statusCode, string? text, string? error, UnityWebRequest.Result result)
        {
            StatusCode = statusCode;
            Text = text;
            Error = error;
            Result = result;
        }

        public bool Succeeded => Result == UnityWebRequest.Result.Success;
    }

    internal interface IEditorApiTransport
    {
        UniTask<EditorApiResponse> SendAsync(EditorApiRequest request, CancellationToken ct);
    }

    internal sealed class UnityWebRequestEditorApiTransport : IEditorApiTransport
    {
        public async UniTask<EditorApiResponse> SendAsync(EditorApiRequest request, CancellationToken ct)
        {
            using var webRequest = Create(request);
            var operation = webRequest.SendWebRequest();
            if (!operation.isDone)
            {
                var completion = new UniTaskCompletionSource();
                operation.completed += _ => completion.TrySetResult();
                using (ct.Register(webRequest.Abort, useSynchronizationContext: true))
                    await completion.Task;
            }
            ct.ThrowIfCancellationRequested();

            return new EditorApiResponse(webRequest.responseCode, webRequest.downloadHandler?.text, webRequest.error, webRequest.result);
        }

        private static UnityWebRequest Create(EditorApiRequest request)
        {
            var webRequest = new UnityWebRequest(new Uri(request.Url), UnityWebRequest.kHttpVerbGET) { downloadHandler = new DownloadHandlerBuffer() };
            try
            {
                if (request.TimeoutSeconds > 0)
                    webRequest.timeout = request.TimeoutSeconds;
                webRequest.SetRequestHeader("Accept", "application/json");
                webRequest.SetSdkVersionHeader();
                webRequest.SetTestCertificateHandlerIfNeeded();
                ElympicsLogger.LogDebug($"Sending Web request: GET {request.Url}");
            }
            catch
            {
                webRequest.Dispose();
                throw;
            }
            return webRequest;
        }
    }
}
