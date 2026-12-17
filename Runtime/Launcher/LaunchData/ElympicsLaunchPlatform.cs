#nullable enable

namespace Elympics
{
    /// <summary>Passed into validation, so tests can check every platform's outcome on any build target.</summary>
    internal readonly struct ElympicsLaunchPlatform
    {
        public bool CanListen { get; }
        public bool HasLocalFiles { get; }
        /// <summary>False in WebGL players without <c>ELYMPICS_WEBGL_HALF_REMOTE</c>, which leave out the half-remote client and its protobuf stack.</summary>
        public bool HasHalfRemoteClient { get; }

        public ElympicsLaunchPlatform(bool canListen, bool hasLocalFiles, bool hasHalfRemoteClient = true)
        {
            CanListen = canListen;
            HasLocalFiles = hasLocalFiles;
            HasHalfRemoteClient = hasHalfRemoteClient;
        }

        public static ElympicsLaunchPlatform Current => new(
#if (UNITY_WEBGL || UNITY_IOS) && !UNITY_EDITOR
            canListen: false,
#else
            canListen: true,
#endif
#if UNITY_WEBGL && !UNITY_EDITOR
            hasLocalFiles: false,
#else
            hasLocalFiles: true,
#endif
#if UNITY_WEBGL && !UNITY_EDITOR && !ELYMPICS_WEBGL_HALF_REMOTE
            hasHalfRemoteClient: false);
#else
            hasHalfRemoteClient: true);
#endif

        public static ElympicsLaunchPlatform Unrestricted => new(true, true);

        public const string CannotListenMessage = "platform cannot open a listening socket";
        public const string NoHalfRemoteClientMessage = "WebGL players leave out the half-remote client. Define ELYMPICS_WEBGL_HALF_REMOTE to include it";
        public const string NoLocalFilesMessage = "must be an http(s) or blob: URL on WebGL, which has no local file system";
    }
}
