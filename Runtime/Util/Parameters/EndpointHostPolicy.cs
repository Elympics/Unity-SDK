using System;
using System.Linq;

namespace Elympics
{
    /// <summary>Decides which hosts a page URL may point the endpoint parameters at: a crafted link must not redirect the lobby connection and the player's JWT.</summary>
    internal static class EndpointHostPolicy
    {
        private static readonly string[] TrustedDomains = { "elympics.ai" };

        public static bool IsTrusted(Uri uri)
        {
            if (uri.Scheme != Uri.UriSchemeHttps)
                return false;
            // Subdomains only: the game-server host gets a "<region>-" prefix, which would turn a bare domain into a foreign one.
            foreach (var domain in TrustedDomains)
                if (uri.Host.EndsWith("." + domain, StringComparison.OrdinalIgnoreCase))
                    return true;
            return false;
        }

        /// <returns>An error message, or null when <paramref name="uri"/> from <paramref name="source"/> is acceptable.</returns>
        public static string CheckEndpoint(Uri uri, ValueSource source, string queryKey)
        {
            if (source != ValueSource.UrlQuery || IsTrusted(uri))
                return null;
            return $"{uri.Scheme}://{uri.Host} given in the URL query as {queryKey} isn't an https Elympics host ({string.Join(", ", TrustedDomains.Select(domain => "*." + domain))}), so a URL query can't set it. "
                + "Fix: use an https Elympics host, or set it with an environment variable or command-line argument.";
        }
    }
}
