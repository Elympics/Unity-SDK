#nullable enable

using System;
using System.Net;
using MatchTcpClients;

namespace Elympics
{
    internal static class LaunchDataParsing
    {
        public static bool TryParseEndPoint(string? address, out IPEndPoint? endPoint)
        {
            endPoint = null;
            if (string.IsNullOrEmpty(address))
                return false;
            try
            {
                endPoint = IPEndPointExtensions.Parse(address!);
                return true;
            }
            catch (Exception e) when (e is ArgumentException or FormatException or OverflowException)
            {
                return false;
            }
        }

        public const string HalfRemoteServerAddressFormat = "ip:port, or an http:// or https:// URL with an optional port and path but no user info, query or fragment";

        /// <summary>
        /// Parses a half-remote client's <see cref="HalfRemoteClientLaunchData.ServerAddress"/> into the signaling base URL.
        /// <c>ip:port</c> becomes <c>http://ip:port/</c>, with 0.0.0.0 connecting to 127.0.0.1.
        /// </summary>
        public static bool TryParseHalfRemoteServerAddress(string? address, out Uri? url)
        {
            url = null;
            if (string.IsNullOrEmpty(address))
                return false;
            // Only these schemes make a URL: "localhost:9101" parses as an absolute URI with the scheme "localhost".
            if (Uri.TryCreate(address, UriKind.Absolute, out var parsed) && IsHttpScheme(parsed))
                return TryParseSignalingUrl(address!, out url);
            if (!TryParseEndPoint(address, out var endPoint))
                return false;
            url = ToSignalingUrl(endPoint!);
            return true;
        }

        /// <summary>An http(s) URL with a host and no user info, query or fragment. A 0.0.0.0 host, or localhost over http, connects to 127.0.0.1.</summary>
        public static bool TryParseSignalingUrl(string value, out Uri? url)
        {
            url = Uri.TryCreate(value, UriKind.Absolute, out var parsed)
                && IsHttpScheme(parsed)
                && parsed.Host.Length > 0
                && parsed.UserInfo.Length == 0
                && value.IndexOfAny(QueryOrFragmentStart) < 0
                    ? parsed
                    : null;
            if (url != null && (IsAnyAddress(url) || IsPlainHttpLocalhost(url)))
                url = new UriBuilder(url) { Host = IPAddress.Loopback.ToString() }.Uri;
            return url != null;
        }

        /// <summary>0.0.0.0 can only be a listen address: the server it names runs on this machine.</summary>
        public static Uri ToSignalingUrl(IPEndPoint endPoint)
        {
            if (endPoint.Address.Equals(IPAddress.Any))
                endPoint = new IPEndPoint(IPAddress.Loopback, endPoint.Port);
            return new Uri($"http://{endPoint}/");
        }

        private static readonly char[] QueryOrFragmentStart = { '?', '#' };

        private static bool IsAnyAddress(Uri url) => url.HostNameType == UriHostNameType.IPv4 && IPAddress.Parse(url.Host).Equals(IPAddress.Any);

        // The server's HttpListener answers 400 to a Host header other than its bound IP. https://localhost is a TLS proxy, whose certificate names localhost.
        private static bool IsPlainHttpLocalhost(Uri url) => url.Scheme == Uri.UriSchemeHttp && string.Equals(url.Host, "localhost", StringComparison.OrdinalIgnoreCase);

        private static bool IsHttpScheme(Uri uri) => uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps;

        /// <summary>Dotted-quad IPv4 only, as for ELYMPICS_HALF_REMOTE_IP: Mono's HttpListener answers 400 to requests addressed to an IPv6 literal.</summary>
        public static bool TryParseIPv4(string? value, out IPAddress? address)
        {
            address = value != null && ParameterList.IsDottedQuad(value) && IPAddress.TryParse(value, out var parsed) ? parsed : null;
            return address != null;
        }

        public static IPAddress ParseHalfRemoteIPv4(string value) =>
            TryParseIPv4(value, out var address)
                ? address!
                : throw new ElympicsException($"Half-remote server IP must be an IPv4 address, got \"{value}\". Fix: set it (in the game config, ELYMPICS_HALF_REMOTE_IP or the launch data) to a dotted IPv4 address such as 127.0.0.1 or 0.0.0.0.");

        public static bool IsValidPort(int port) => port is > IPEndPoint.MinPort and <= IPEndPoint.MaxPort;
    }
}
