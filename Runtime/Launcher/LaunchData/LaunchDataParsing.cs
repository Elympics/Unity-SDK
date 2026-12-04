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

        /// <summary>Dotted-quad IPv4 only, as for ELYMPICS_HALF_REMOTE_IP: Mono's HttpListener answers 400 to requests addressed to an IPv6 literal.</summary>
        public static bool TryParseIPv4(string? value, out IPAddress? address)
        {
            address = value != null && ParameterList.IsDottedQuad(value) && IPAddress.TryParse(value, out var parsed) ? parsed : null;
            return address != null;
        }

        public static IPAddress ParseHalfRemoteIPv4(string value) =>
            TryParseIPv4(value, out var address)
                ? address!
                : throw new ElympicsException($"Half-remote server IP must be an IPv4 address, got \"{value}\".");

        public static bool IsValidPort(int port) => port is > IPEndPoint.MinPort and <= IPEndPoint.MaxPort;
    }
}
