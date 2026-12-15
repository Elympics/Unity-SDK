namespace Elympics.SnapshotAnalysis.Serialization
{
    public static class SerializationUtil
    {
        public const string LatestVersion = "0.3.0";
        /// <summary>Every format version a replay can be read in. 0.2.0 has no logs and its packages have no checksum.</summary>
        internal static readonly string[] ReadableVersions = { "0.2.0", LatestVersion };
    }
}
