using System;

namespace Elympics.Editor.Weaving.BuildOnly
{
    [Flags]
    internal enum BuildOnlySides
    {
        None = 0,
        Server = 1,
        Client = 2,
        Both = Server | Client,
    }

    internal static class BuildOnlySidesExtensions
    {
        public static bool Has(this BuildOnlySides sides, BuildOnlySides side) => (sides & side) != 0;

        public static string GetAttributeName(this BuildOnlySides side) =>
            side == BuildOnlySides.Server ? "[ElympicsServerBuildOnly]" : "[ElympicsClientBuildOnly]";

        /// <summary>The kind of player build that strips the code of <paramref name="side"/>.</summary>
        public static string GetStrippingBuildName(this BuildOnlySides side) => side == BuildOnlySides.Server ? "client" : "server";
    }
}
