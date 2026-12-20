/*
 * Module Name
 *
 *      ClientAddress.cs
 *
 * Abstract
 *
 *      The caller's address, used only as the rate limiter's key (a visit
 *      event never carries it): the last public X-Forwarded-For entry (the
 *      one Static Web Apps appended; the hops after it are internal
 *      addresses the Functions host adds), else the last valid entry; a
 *      non-address entry or no header gives the socket address.
 *      Never logged or stored.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Net;
using Microsoft.AspNetCore.Http;

namespace NashaApi.Helpers;

public static class ClientAddress
{
    public const string ForwardedFor = "X-Forwarded-For";

    // The address the platform's proxy appended: the LAST PUBLIC
    // X-Forwarded-For entry, which a caller cannot choose (what the caller
    // sends comes first). Internal hops after it (the Functions host's own
    // proxy adds a loopback or private one) are skipped. With no public
    // entry (Local, tests), the last valid entry; a non-address entry stops
    // the scan, and the connection's address is the answer when nothing is
    // usable.
    public static string? From(HttpRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        string[] entries = request.Headers[ForwardedFor].ToString().Split(',');
        string? lastValid = null;
        for (int entryIdx = entries.Length - 1; entryIdx >= 0; entryIdx--)
        {
            string? entry = Normalise(entries[entryIdx].Trim());
            if (entry is null)
            {
                // Not an address: what comes before it is not the proxy's.
                break;
            }

            lastValid ??= entry;
            if (!IsInternal(IPAddress.Parse(entry)))
            {
                return entry;
            }
        }

        return lastValid
            ?? request.HttpContext.Connection.RemoteIpAddress?.ToString();
    }

    // Loopback, private, link-local, shared (100.64/10) and unique-local
    // addresses: a hop inside the platform, never a visitor.
    public static bool IsInternal(IPAddress address)
    {
        ArgumentNullException.ThrowIfNull(address);

        if (address.IsIPv4MappedToIPv6)
        {
            address = address.MapToIPv4();
        }

        if (
            IPAddress.IsLoopback(address)
            || address.IsIPv6LinkLocal
            || address.IsIPv6SiteLocal
            || address.IsIPv6UniqueLocal
            || address.Equals(IPAddress.Any)
            || address.Equals(IPAddress.IPv6Any)
        )
        {
            return true;
        }

        if (
            address.AddressFamily
            != System.Net.Sockets.AddressFamily.InterNetwork
        )
        {
            return false;
        }

        byte[] octets = address.GetAddressBytes();
        return octets[0] == 10
            || (octets[0] == 172 && octets[1] is >= 16 and <= 31)
            || (octets[0] == 192 && octets[1] == 168)
            || (octets[0] == 169 && octets[1] == 254)
            || (octets[0] == 100 && octets[1] is >= 64 and <= 127);
    }

    // Accepts "addr" or "addr:port" (IPv6 as "[addr]:port"); anything that
    // isn't an address is ignored, not trusted as a key.
    public static string? Normalise(string value)
    {
        if (IPAddress.TryParse(value, out IPAddress? address))
        {
            return address.ToString();
        }

        return IPEndPoint.TryParse(value, out IPEndPoint? endpoint)
            ? endpoint.Address.ToString()
            : null;
    }
}
