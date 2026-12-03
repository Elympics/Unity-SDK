#nullable enable

using System;
using System.Collections.Generic;
using System.Threading;
using Elympics.Cysharp.Threading.Tasks;
using Elympics.Editor.Communication;
using UnityEngine.Networking;

namespace Elympics.Editor.Tests
{
    internal sealed class FakeTransport : IEditorApiTransport
    {
        public readonly List<EditorApiRequest> Requests = new();
        public Func<EditorApiRequest, EditorApiResponse> Respond = _ => Ok("{}");

        public static EditorApiResponse Ok(string text) => new(200, text, null, UnityWebRequest.Result.Success);
        public static EditorApiResponse Status(long code, string text) => new(code, text, $"HTTP/1.1 {code}", UnityWebRequest.Result.ProtocolError);
        public static EditorApiResponse ConnectionError(string error) => new(0, null, error, UnityWebRequest.Result.ConnectionError);

        public UniTask<EditorApiResponse> SendAsync(EditorApiRequest request, CancellationToken ct)
        {
            Requests.Add(request);
            return UniTask.FromResult(Respond(request));
        }
    }

    /// <summary>Replaces the Editor API's transport and API endpoint, so that tests never reach the backend.</summary>
    internal sealed class EditorApiScope : IDisposable
    {
        private readonly IEditorApiTransport _transport = ElympicsEditorApi.Transport;
        private readonly Func<string?>? _endpoint = ElympicsEditorApi.GetApiEndpointOverride;

        public EditorApiScope(FakeTransport transport, string apiEndpoint = "https://api.test/v2/api")
        {
            ElympicsEditorApi.Transport = transport;
            ElympicsEditorApi.GetApiEndpointOverride = () => apiEndpoint;
        }

        public void Dispose()
        {
            ElympicsEditorApi.Transport = _transport;
            ElympicsEditorApi.GetApiEndpointOverride = _endpoint;
        }
    }
}
