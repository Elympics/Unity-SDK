using System;
using Elympics.Cysharp.Threading.Tasks;
using UnityEngine.Networking;

namespace Elympics
{
    internal interface IRegionPingTransport
    {
        /// <returns>True when the request completed with a success status before the timeout.</returns>
        UniTask<bool> SendGet(string url);
    }

    internal class UnityRegionPingTransport : IRegionPingTransport
    {
        private const int TimeoutSeconds = 2;

        public async UniTask<bool> SendGet(string url)
        {
            using var webRequest = UnityWebRequest.Get(url);
            webRequest.timeout = TimeoutSeconds;
            try
            {
                _ = await webRequest.SendWebRequest();
                return true;
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                return false;
            }
        }
    }
}
