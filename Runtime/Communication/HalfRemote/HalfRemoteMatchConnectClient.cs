using System;
using System.Collections.Generic;
using System.Threading;
using Elympics.Communication.Models;
using Elympics.Communication.Models.Public;
using Elympics.Core.Logger;
using Elympics.Cysharp.Threading.Tasks;
using Elympics.GameEngine.Libraries.WebRtc;
using MatchTcpClients.Synchronizer;
using MatchTcpLibrary;
using MatchTcpLibrary.TransportLayer.Interfaces;
using UnityConnectors.HalfRemote;
using UnityConnectors.HalfRemote.Ntp;
using UnityEngine;
using WebRtcWrapper;

namespace Elympics
{
    internal class HalfRemoteMatchConnectClient : IMatchConnectClient
    {
        private const int ConnectMaxRetries = 50;
        private const int WaitTimeToRetryConnectInSeconds = 1;
        private static readonly TimeSpan ChannelsOpeningTimeout = TimeSpan.FromSeconds(10);
        private static readonly TimeSpan ServerAnswerRetryInterval = TimeSpan.FromMilliseconds(100);

        public event Action<TimeSynchronizationData> ConnectedWithSynchronizationData;
        public event Action ConnectingFailed;
        public event Action<Guid> AuthenticatedUserMatchWithUserId;
        public event Action<string> AuthenticatedUserMatchFailedWithError;
        public event Action AuthenticatedAsSpectator;
        public event Action<string> AuthenticatedAsSpectatorWithError;
        public event Action<string> MatchJoinedWithError;
        public event Action<MatchInitialData> MatchJoinedWithMatchInitData;
        public event Action<Guid> MatchEndedWithMatchId;
        public event Action DisconnectedByServer;
        public event Action DisconnectedByClient;

        private readonly HalfRemoteMatchClientAdapter _halfRemoteMatchClientAdapter;
        private readonly Guid _userId;
        private readonly MatchInitialData _halfRemoteMatchInitialData;
        private readonly List<PlayerInitialData> _players;
        private readonly ClientConnectionSettings _connectionConfig;
        private readonly HttpSignalingClient _signalingClient;

        private IWebRtcClient _webRtcClient;
        private bool _connecting;
        private bool _connected;
        private int _attempt;

        /// <param name="serverUrl">The server's signaling base URL, see <see cref="HalfRemoteClientSettings.ServerUrl"/>.</param>
        public HalfRemoteMatchConnectClient(HalfRemoteMatchClientAdapter halfRemoteMatchClientAdapter, ElympicsGameConfig gameConfig, Uri serverUrl,
            Guid userId, MatchInitialData halfRemoteMatchInitialData)
        {
            _halfRemoteMatchClientAdapter = halfRemoteMatchClientAdapter;
            _userId = userId;
            _halfRemoteMatchInitialData = halfRemoteMatchInitialData;
            _connectionConfig = gameConfig.ConnectionConfig;
            _signalingClient = new HttpSignalingClient(serverUrl.AppendPathSegments("v2"), Guid.Empty, _connectionConfig.GameServerClientConfig);

            halfRemoteMatchClientAdapter.MatchEnded += OnMatchEnded;
            halfRemoteMatchClientAdapter.Disconnected += OnDisconnected;
        }

        private void OnMatchEnded(Guid matchId)
        {
            ElympicsLogger.LogInfo($"Match {matchId} has ended!");
            MatchEndedWithMatchId?.Invoke(matchId);
        }

        private void OnDisconnected()
        {
            ElympicsLogger.LogInfo("Disconnected by server!");
            _connected = false;
            DisconnectedByServer?.Invoke();
        }

        public async UniTask ConnectAndJoinAsPlayerAsync(CancellationToken ct)
        {
            if (_connecting || _connected)
                throw new InvalidOperationException($"Already {(_connecting ? "connecting" : "connected")} to the half-remote server. {ElympicsClient.ConnectOnStartFix}");
            _connecting = true;
            var attempt = ++_attempt;
            HalfRemoteMatchClient client;
            try
            {
                client = await ConnectWebAsync(ct);
            }
            finally
            {
                if (attempt == _attempt)
                    _connecting = false;
            }
            if (attempt != _attempt)
            {
                if (!_connecting && !_connected)
                {
                    _webRtcClient?.Dispose();
                    _webRtcClient = null;
                }
                throw new OperationCanceledException("The connection attempt was abandoned by Disconnect().");
            }
            _connected = true;

            _halfRemoteMatchClientAdapter.SetupClientCallbacks(_userId.ToString(), client);

            _halfRemoteMatchClientAdapter.PlayerConnected();
            ConnectedWithSynchronizationData?.Invoke(TimeSynchronizationData.Localhost);
            AuthenticatedUserMatchWithUserId?.Invoke(_userId);
            MatchJoinedWithMatchInitData?.Invoke(_halfRemoteMatchInitialData);

            _halfRemoteMatchClientAdapter.StartSynchronization(ct).Forget();
        }

        private async UniTask<HalfRemoteMatchClient> ConnectWebAsync(CancellationToken ct)
        {
            var webRtcConfig = WebRtcConfig.Default;
            webRtcConfig.OfferAnnounceDelay = TimeSpan.FromSeconds(_connectionConfig.webRtcOfferAnnounceDelay);
            var offerTimeout = TimeSpan.FromSeconds(_connectionConfig.webRtcOfferTimeout);
            var offerAttempts = Math.Max(1, _connectionConfig.sessionConnectRetries);

            IDataChannel reliableChannel;
            IDataChannel unreliableChannel;
            string offer;
            for (var attempt = 1; ; attempt++)
            {
                _webRtcClient?.Dispose();
                _webRtcClient = WebRtcFactory.CreateClient(webRtcConfig);
                reliableChannel = _webRtcClient.CreateDataChannel(INetworkClient.ReliableLabel, true);
                unreliableChannel = _webRtcClient.CreateDataChannel(INetworkClient.UnreliableLabel, false);

                // The timeout runs on wall-clock time, so a busy Editor (an asset refresh in an MPPM clone) can use it all up.
                try
                {
                    offer = await _webRtcClient.CreateOffer(false).WithTimeout(offerTimeout, ct);
                    break;
                }
                catch (TimeoutException) when (attempt < offerAttempts)
                {
                    ElympicsLogger.LogWarning($"Creating the WebRTC offer timed out on attempt {attempt}/{offerAttempts}. Retrying...");
                }
            }

            if (string.IsNullOrEmpty(offer))
                throw new ElympicsException("Offer not received from WebRTC client.");

            Exception lastError = null;
            string answer = null;
            for (var i = 0; i < ConnectMaxRetries; i++)
            {
                if (!Application.isPlaying || ct.IsCancellationRequested)
                    throw new OperationCanceledException(ct);

                if (i > 0)
                {
                    await UniTask.Delay(TimeSpan.FromSeconds(WaitTimeToRetryConnectInSeconds), DelayType.Realtime, cancellationToken: ct);
                    ElympicsLogger.LogInfo("Retrying...\nSending the offer to the signaling server...");
                }

                try
                {
                    var signalingResponse = await _signalingClient.PostOfferAsync(new OfferWithCandidates { offer = offer }, offerTimeout, ct);
                    answer = signalingResponse.answer;
                    break;
                }
                catch (OperationCanceledException) { throw; }
                catch (InsecureHttpNotAllowedException) { throw; }
                catch (Exception e)
                {
                    lastError = e;
                    ElympicsLogger.LogWarning($"Signaling server attempt {i + 1}/{ConnectMaxRetries} failed: {e.GetType().Name}: {e.Message}");
                }
            }

            if (string.IsNullOrEmpty(answer))
                throw new ElympicsException("WebRTC answer is empty because of a connection error or an issue with signaling server.", lastError);

            var client = new HalfRemoteMatchClient(_userId.ToString(), reliableChannel, unreliableChannel);
            await _webRtcClient.OnAnswer(answer);
            ElympicsLogger.LogInfo("WebRTC answer applied.");

            // Data channels drop sends until they open, and joining starts sending right away.
            using var openingCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            try
            {
                await UniTask.WaitUntil(() => reliableChannel.IsConnected && unreliableChannel.IsConnected, cancellationToken: openingCts.Token)
                    .Timeout(ChannelsOpeningTimeout, DelayType.Realtime, taskCancellationTokenSource: openingCts);
            }
            catch (TimeoutException e)
            {
                _webRtcClient.Dispose();
                _webRtcClient = null;
                throw new ElympicsException($"WebRTC data channels didn't open within {ChannelsOpeningTimeout.TotalSeconds} s.", e);
            }

            ElympicsLogger.LogInfo("WebRTC data channels opened.");

            // The server drops what arrives before it binds its handlers, which can happen after the channels open here.
            if (!await WaitUntilServerAnswersAsync(client, ct))
            {
                _webRtcClient.Dispose();
                _webRtcClient = null;
                throw new ElympicsException($"The half-remote server didn't answer within {ChannelsOpeningTimeout.TotalSeconds} s of the WebRTC data channels opening.");
            }
            return client;
        }

        private static async UniTask<bool> WaitUntilServerAnswersAsync(HalfRemoteMatchClient client, CancellationToken ct)
        {
            var answered = false;
            void OnNtpReceived(NtpData _) => answered = true;
            client.NtpReceived += OnNtpReceived;
            try
            {
                var deadline = DateTime.UtcNow + ChannelsOpeningTimeout;
                while (!answered && DateTime.UtcNow < deadline)
                {
                    client.SendNtp();
                    await UniTask.Delay(ServerAnswerRetryInterval, DelayType.Realtime, cancellationToken: ct);
                }
                return answered;
            }
            finally
            {
                client.NtpReceived -= OnNtpReceived;
            }
        }

        public UniTask ConnectAndJoinAsSpectatorAsync(CancellationToken ct) =>
            UniTask.FromException(new ElympicsException("HalfRemote mode does not support spectator connections."));

        public void Disconnect()
        {
            _attempt++;
            _connecting = false;
            _connected = false;
            _halfRemoteMatchClientAdapter.PlayerDisconnected();
            _webRtcClient?.Dispose();
            _webRtcClient = null;
            ElympicsLogger.LogInfo("Disconnected by client!");
            DisconnectedByClient?.Invoke();
        }

        public void Dispose() => Disconnect();
    }
}
