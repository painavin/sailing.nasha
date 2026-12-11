/*
 * Module Name
 *
 *      ClientAddress.cs
 *
 * Abstract
 *
 *      The caller's address for best-effort rate limiting: the first X-Forwarded-For entry (Static Web Apps and Functions
 *      sit behind a proxy), else the socket address. Never logged or stored.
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

    public static string? From(HttpRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        var first = request.Headers[ForwardedFor].ToString().Split(',', 2)[0].Trim();
        return Normalise(first) ?? request.HttpContext.Connection.RemoteIpAddress?.ToString();
    }

    // The address the platform's proxy appended: the LAST X-Forwarded-For entry, which a caller cannot choose (what the caller
    // sends comes first). Assumes one trusted proxy in front (Static Web Apps); to be checked after the first deploy. Without
    // the header, the connection's address.
    public static string? FromProxy(HttpRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        var last = request.Headers[ForwardedFor].ToString().Split(',')[^1].Trim();
        return Normalise(last) ?? request.HttpContext.Connection.RemoteIpAddress?.ToString();
    }

    // Accepts "addr" or "addr:port" (IPv6 as "[addr]:port"); anything that isn't an address is ignored, not trusted as a key.
    public static string? Normalise(string value)
    {
        if (IPAddress.TryParse(value, out var address))
        {
            return address.ToString();
        }

        return IPEndPoint.TryParse(value, out var endpoint) ? endpoint.Address.ToString() : null;
    }
}
