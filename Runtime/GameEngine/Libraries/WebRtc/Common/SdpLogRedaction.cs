#nullable enable

using System;
using System.Text;

namespace WebRtcWrapper
{
    /// <summary>Masks the ICE credentials (ufrag and pwd) in SDP text, raw or JSON-escaped, before it is logged.</summary>
    internal static class SdpLogRedaction
    {
        private const string Mask = "***";
        private static readonly string[] SensitiveAttributes = { "a=ice-ufrag:", "a=ice-pwd:" };

        public static string Redact(string? sdp)
        {
            if (string.IsNullOrEmpty(sdp))
                return sdp ?? string.Empty;

            StringBuilder? sb = null;
            var copiedUpTo = 0;
            var position = 0;
            while (TryFindNextAttribute(sdp, position, out var valueStart))
            {
                var valueEnd = FindValueEnd(sdp, valueStart);
                sb ??= new StringBuilder(sdp.Length);
                _ = sb.Append(sdp, copiedUpTo, valueStart - copiedUpTo).Append(Mask);
                copiedUpTo = valueEnd;
                position = valueEnd;
            }

            if (sb == null)
                return sdp;
            _ = sb.Append(sdp, copiedUpTo, sdp.Length - copiedUpTo);
            return sb.ToString();
        }

        private static bool TryFindNextAttribute(string sdp, int startIndex, out int valueStart)
        {
            valueStart = -1;
            foreach (var attribute in SensitiveAttributes)
            {
                var index = sdp.IndexOf(attribute, startIndex, StringComparison.Ordinal);
                if (index >= 0 && (valueStart < 0 || index + attribute.Length < valueStart))
                    valueStart = index + attribute.Length;
            }
            return valueStart >= 0;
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
