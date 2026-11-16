#nullable enable

using System;
using System.Text;

namespace WebRtcWrapper
{
    /// <summary>Masks the ICE password in SDP text, raw or JSON-escaped, before it is logged. The ufrag isn't masked: it isn't secret.</summary>
    internal static class SdpLogRedaction
    {
        private const string PasswordAttribute = "a=ice-pwd:";
        private const string Mask = "***";

        public static string Redact(string? sdp)
        {
            if (string.IsNullOrEmpty(sdp))
                return sdp ?? string.Empty;

            StringBuilder? sb = null;
            var copiedUpTo = 0;
            int attributeIndex;
            while ((attributeIndex = sdp.IndexOf(PasswordAttribute, copiedUpTo, StringComparison.Ordinal)) >= 0)
            {
                var valueStart = attributeIndex + PasswordAttribute.Length;
                sb ??= new StringBuilder(sdp.Length);
                _ = sb.Append(sdp, copiedUpTo, valueStart - copiedUpTo).Append(Mask);
                copiedUpTo = FindValueEnd(sdp, valueStart);
            }

            if (sb == null)
                return sdp;
            _ = sb.Append(sdp, copiedUpTo, sdp.Length - copiedUpTo);
            return sb.ToString();
        }

        // Stops at a line break, or at the backslash or quote that ends the value inside JSON.
        private static int FindValueEnd(string sdp, int valueStart)
        {
            var index = valueStart;
            while (index < sdp.Length && sdp[index] is not ('\r' or '\n' or '\\' or '"'))
                index++;
            return index;
        }
    }
}
