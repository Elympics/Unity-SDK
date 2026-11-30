using System;
using System.Collections.Generic;
using System.Net;
using UnityEngine;
#if UNITY_EDITOR
using UnityEditor;
#endif

#nullable enable

namespace Elympics
{
    [CreateAssetMenu(fileName = "ElympicsGameConfig", menuName = "Elympics/GameConfig")]
    public class ElympicsGameConfig : ScriptableObject, ISerializationCallbackReceiver
    {
        private const int InputsToSendBufferSizeDefault = 3;

        [SerializeField] internal string gameName = "Game";
        [SerializeField] internal string gameId = "fe9b83a9-7d50-4299-859a-93fd313f420b";
        [SerializeField] internal string gameVersion = "1";
        [SerializeField] internal int maxPlayers = 2;
        [SerializeField] internal string gameplayScene = "";
#if UNITY_EDITOR
        [SerializeField] internal SceneAsset? gameplaySceneAsset;
#endif

        [SerializeField] private bool useWeb;
        [SerializeField] private bool enableReconnect;
        [SerializeField] private ClientConnectionSettings connectionConfig = new();

        [SerializeField] private int ticksPerSecond = 30;

        [SerializeField] private float minClientTickRateFactor = 0.8f;

        [SerializeField] private float maxClientTickRateFactor = 1.25f;

        [SerializeField] private int snapshotSendingPeriodInTicks = 1;
        [SerializeField] private int inputLagTicks = 2;
        [SerializeField] private int inputToSendBufferSize = InputsToSendBufferSizeDefault;
        [SerializeField] private int maxAllowedLagInTicks = 15;
        [SerializeField] private int forceJumpThresholdInTicks = 6;
        [SerializeField] private int predictionLimitInTicks = 25;

        [Tooltip("The server ends the match with no result if not all players call IElympics.MarkReady() within this time from the first player connection.")]
        [Min(30)]
        [SerializeField] private float readyTimeoutSeconds = 60;
        [Tooltip("The server ends the match with no result if no player connects within this time from the server init.")]
        [Min(30)]
        [SerializeField] private float noPlayerTimeoutSeconds = 180;
        [Tooltip("How long after the tick of the last IElympics.MarkReady() call the game starts. "
            + "With more than one human player or without reconciliation, it's at least the total prediction limit plus 2 ticks (not in local modes).")]
        [Min(0)]
        [SerializeField] private float startDelayAfterReadySeconds;
        /// <summary>Replaced by <see cref="startDelayAfterReadySeconds"/>. A value other than its old default is migrated on load.</summary>
        [SerializeField, HideInInspector] private float gameStartDelaySeconds = NoLegacyStartDelay;
        private const float NoLegacyStartDelay = -1;
        private const float LegacyDefaultStartDelaySeconds = 1;
        [Tooltip("After the game start, the server ends the match if any or all (human) players leave.")]
        [SerializeField] private TerminationOption terminateWhenPlayersLeave = TerminationOption.All;
        [Tooltip("How long the server waits for players to rejoin before ending the match because they left. 0 ends it at once.")]
        [Min(0)]
        [SerializeField] private float rejoinTimeoutSeconds;

        [SerializeField] private bool detailedNetworkLog;

        // Launch defaults: used by the Match Launcher window, ELYMPICS_LAUNCH_MODE and launch data that leaves them unset.
        [SerializeField] private string ipForHalfRemoteMode = "127.0.0.1";
        [SerializeField] private ushort tcpPortForHalfRemoteMode = 9101;
        [SerializeField] private ushort webPortForHalfRemoteMode = 9102;
        [SerializeField] private bool recordSnapshots;
        [SerializeField] private string snapshotFilePath = "";
        [SerializeField] private int playerIndexForHalfRemoteMode = 1;
        [SerializeField] private InitialMatchData testMatchData = new();
        [SerializeField] private List<InitialUserData> testPlayers = new();

        internal event Action? DataChanged;

        public string GameName => gameName;
        public string GameId => gameId;

        public string GameVersion
        {
            get => gameVersion;
            set => gameVersion = value;
        }

        public const int MinPlayersAllowed = 1;
        public const int MaxPlayersAllowed = 32;

        public int MaxPlayers => Math.Clamp(maxPlayers, MinPlayersAllowed, MaxPlayersAllowed);
        public string GameplayScene => gameplayScene;

        public bool UseWeb =>
#if UNITY_WEBGL
            true;
#else
            ApplicationParameters.Parameters.ShouldUseWebRtc.Priority >= ApplicationParameters.Parameters.ShouldUseTcpUdp.Priority
                ? ApplicationParameters.Parameters.ShouldUseWebRtc.GetValue(useWeb)
                : !ApplicationParameters.Parameters.ShouldUseTcpUdp.GetValue(!useWeb);
#endif
        public bool ReconnectEnabled => enableReconnect;
        public ClientConnectionSettings ConnectionConfig => connectionConfig;

        public int TicksPerSecond => ticksPerSecond;
        public int SnapshotSendingPeriodInTicks => snapshotSendingPeriodInTicks;
        public float TickDuration => 1.0f / ticksPerSecond;
        public float MinTickRate => ticksPerSecond * minClientTickRateFactor;
        public float MaxTickRate => ticksPerSecond * maxClientTickRateFactor;
        public int InputLagTicks => inputLagTicks;

        public bool DetailedNetworkLog => detailedNetworkLog;
        public string IpForHalfRemoteMode => ApplicationParameters.Parameters.HalfRemoteIp.GetValue(IPAddress.Parse(ipForHalfRemoteMode)).ToString();
        public ushort PortForHalfRemoteMode => GetPortForHalfRemoteMode(UseWeb);
        internal ushort GetPortForHalfRemoteMode(bool useWeb) => ApplicationParameters.Parameters.HalfRemotePort.GetValue(useWeb ? WebPortForHalfRemoteMode : TcpPortForHalfRemoteMode);
        public ushort TcpPortForHalfRemoteMode => tcpPortForHalfRemoteMode;
        public ushort WebPortForHalfRemoteMode => webPortForHalfRemoteMode;
        public bool RecordSnapshots => recordSnapshots;
        public string SnapshotFilePath => snapshotFilePath;
        public int InputsToSendBufferSize => inputToSendBufferSize;
        public int ForceJumpThresholdInTicks => forceJumpThresholdInTicks;
        public int PredictionBufferSize => inputLagTicks + snapshotSendingPeriodInTicks + maxAllowedLagInTicks;
        public int TotalPredictionLimitInTicks => inputLagTicks + snapshotSendingPeriodInTicks + predictionLimitInTicks;
        public float ReadyTimeoutSeconds => readyTimeoutSeconds;
        public float NoPlayerTimeoutSeconds => noPlayerTimeoutSeconds;
        private const int PredictionHorizonMarginTicks = 2;
        /// <summary>How far past the server's tick a client may have predicted: the total prediction limit plus a margin.</summary>
        internal long PredictionHorizonTicks => TotalPredictionLimitInTicks + PredictionHorizonMarginTicks;
        /// <summary>The configured start delay, without the minimum of <see cref="GetStartDelayTicks"/>.</summary>
        internal long GameStartDelayTicks => (long)Math.Ceiling(startDelayAfterReadySeconds * ticksPerSecond);
        /// <summary>A mispredicted start is corrected only by reconciliation, so without it no client predicts the start.</summary>
        internal bool IsGameStartPredictable => ReconciliationFrequency != ReconciliationFrequencyEnum.Never;
        /// <summary>
        /// Unless the only human player predicts the start from its ready tick, the delay is at least <see cref="PredictionHorizonTicks"/>,
        /// so that every client learns about the start before predicting it.
        /// </summary>
        internal long GetStartDelayTicks(int humanCount, bool isReadyTickKnown) =>
            humanCount == 1 && isReadyTickKnown && IsGameStartPredictable ? GameStartDelayTicks : Math.Max(GameStartDelayTicks, PredictionHorizonTicks);
        public TerminationOption TerminateWhenPlayersLeave => terminateWhenPlayersLeave;
        public float RejoinTimeoutSeconds => rejoinTimeoutSeconds;
        internal long RejoinTimeoutTicks => (long)Math.Ceiling(rejoinTimeoutSeconds * ticksPerSecond);
        public int PlayerIndexForHalfRemoteMode
        {
            get => ApplicationParameters.Parameters.HalfRemotePlayerIndex.GetValue(playerIndexForHalfRemoteMode);
            internal set => playerIndexForHalfRemoteMode = value;
        }
        public InitialMatchData TestMatchData => testMatchData;
        public List<InitialUserData> TestPlayers => testPlayers;

        [SerializeField] private HalfRemoteLagConfig halfRemoteLagConfig = new();
        [SerializeField] private ReconciliationFrequencyEnum reconciliationFrequency = ReconciliationFrequencyEnum.OnlyIfNeeded;
        public HalfRemoteLagConfig HalfRemoteLagConfig
        {
            get => halfRemoteLagConfig;
#if UNITY_EDITOR
            set => halfRemoteLagConfig = value;
#endif
        }

        public ReconciliationFrequencyEnum ReconciliationFrequency
        {
            get => reconciliationFrequency;
#if UNITY_EDITOR
            set => reconciliationFrequency = value;
#endif
        }


        internal void ProcessElympicsConfigDataChanged() => DataChanged?.Invoke();

        public static bool GetUseWeb(bool defaultUseWeb)
        {
#if UNITY_WEBGL
            return true;
#else
            return defaultUseWeb;
#endif
        }

        public static bool IsOverridenByWebGL()
        {
#if UNITY_WEBGL
            return true;
#else
            return false;
#endif
        }

        void ISerializationCallbackReceiver.OnBeforeSerialize() { }

        void ISerializationCallbackReceiver.OnAfterDeserialize() => MigrateLegacyStartDelay();

        private void MigrateLegacyStartDelay()
        {
            if (gameStartDelaySeconds is >= 0 and not LegacyDefaultStartDelaySeconds)
                startDelayAfterReadySeconds = gameStartDelaySeconds;
            gameStartDelaySeconds = NoLegacyStartDelay;
        }

#if UNITY_EDITOR
        private void OnValidate()
        {
            maxPlayers = Math.Clamp(maxPlayers, MinPlayersAllowed, MaxPlayersAllowed);
        }

        /// <summary>Re-derives <see cref="GameplayScene"/> from the scene asset, whose path goes stale after a move or rename.</summary>
        internal void RefreshGameplayScene()
        {
            if (gameplaySceneAsset == null)
                return;
            var path = AssetDatabase.GetAssetOrScenePath(gameplaySceneAsset);
            if (path == gameplayScene)
                return;
            gameplayScene = path;
            EditorUtility.SetDirty(this);
        }

        internal void UpdateGameVersion(string newGameVersion)
        {
            gameVersion = newGameVersion;
            EditorUtility.SetDirty(this);
        }
#endif
        public enum ReconciliationFrequencyEnum
        {
            OnlyIfNeeded = 0,
            Never,
            OnEverySnapshot,
        }

        [Serializable]
        public class InitialUserData
        {
            public bool isBot;
            public double botDifficulty;
            public byte[] gameEngineData = Array.Empty<byte>();
            public float[] matchmakerData = Array.Empty<float>();
            public List<CustomData> customDatas = new();
        }

        [Serializable]
        public class InitialMatchData
        {
            public string queueName = "";
            public string regionName = "";
            public List<TestRoomCustomData> roomCustomData = new();
            public List<CustomData> customMatchmakingData = new();
        }

        [Serializable]
        public class TestRoomCustomData
        {
            public List<CustomData> roomCustomData = new();
        }

        [Serializable]
        public struct CustomData
        {
            public string key;
            public string value;
        }
    }
}
