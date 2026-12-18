/*
 * Module Name
 *
 *      ClientAddressFacts.cs
 *
 * Reference
 *
 *      docs/architecture/common/rate-limiting.md
 *      docs/architecture/common/visit-telemetry.md section 3
 *
 * Abstract
 *
 *      The caller's address: the last public X-Forwarded-For entry, with the
 *      internal hops the Functions host adds skipped.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System.Net;
using Microsoft.AspNetCore.Http;
using NashaApi.Helpers;
using Xunit;

namespace NashaLib.Tests;

public sealed class ClientAddressFacts
{
    private static string? From(string? forwardedFor, string? remote = null)
    {
        DefaultHttpContext context = new();
        if (forwardedFor is not null)
        {
            context.Request.Headers[ClientAddress.ForwardedFor] = forwardedFor;
        }

        if (remote is not null)
        {
            context.Connection.RemoteIpAddress = IPAddress.Parse(remote);
        }

        return ClientAddress.From(context.Request);
    }

    [Theory]
    [InlineData("203.0.113.7", "203.0.113.7")]
    [InlineData("203.0.113.7:51234", "203.0.113.7")]
    [InlineData("198.51.100.1, 203.0.113.7", "203.0.113.7")]
    [InlineData("203.0.113.7, 127.0.0.1", "203.0.113.7")]
    [InlineData("203.0.113.7, 10.1.2.3, 127.0.0.1", "203.0.113.7")]
    [InlineData("203.0.113.7, 169.254.129.1", "203.0.113.7")]
    [InlineData("203.0.113.7, 100.64.0.9", "203.0.113.7")]
    [InlineData("[2001:db8::7]:443, ::1", "2001:db8::7")]
    public void TheLastPublicEntryIsTheCaller(string header, string expected)
    {
        Assert.Equal(expected, From(header));
    }

    [Theory]
    [InlineData("10.0.0.5", "10.0.0.5")]
    [InlineData("10.0.0.5, 127.0.0.1", "127.0.0.1")]
    public void WithNoPublicEntryTheLastValidOneIsUsed(
        string header,
        string expected
    )
    {
        Assert.Equal(expected, From(header));
    }

    [Fact]
    public void AnEntryThatIsNotAnAddressStopsTheScan()
    {
        Assert.Equal(
            "192.0.2.44",
            From("203.0.113.7, not-an-address", "192.0.2.44")
        );
        Assert.Equal(
            "203.0.113.7",
            From("not-an-address, 203.0.113.7, 127.0.0.1")
        );
    }

    [Fact]
    public void WithNoHeaderTheSocketAddressIsUsed()
    {
        Assert.Equal("192.0.2.44", From(null, "192.0.2.44"));
    }
}
