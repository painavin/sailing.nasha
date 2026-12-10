/*
 * Module Name
 *
 *      BoatTrialApiFacts.cs
 *
 * Abstract
 *
 *      Trial 1's echo endpoint: takes the boat token from Authorization or, where the proxy
 *      replaces that, from X-Boat-Authorization; both are checked in full.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging.Abstractions;
using NashaApi.Apis;
using NashaLib.Common;
using Xunit;

namespace NashaLib.Tests;

public class BoatTrialApiFacts
{
    private static BoatTrialApi CreateApi() => new(TestBoatTokens.Validator(), NullLogger<BoatTrialApi>.Instance);

    private static HttpRequest Request(string? authorization = null, string? boatAuthorization = null)
    {
        var context = new DefaultHttpContext();
        context.Request.Method = HttpMethods.Post;
        if (authorization is not null)
        {
            context.Request.Headers.Authorization = authorization;
        }

        if (boatAuthorization is not null)
        {
            context.Request.Headers[BoatTrialApi.BoatAuthorizationHeader] = boatAuthorization;
        }

        return context.Request;
    }

    [Fact]
    public async Task EchoesTheDeviceFromTheAuthorizationHeader()
    {
        var result = await CreateApi().EchoAsync(Request(authorization: TestBoatTokens.Bearer()), CancellationToken.None);

        Assert.True(result.IsSuccess, result.ToString());
        Assert.Equal(TestBoatTokens.DeviceClientId, result.Value.ClientId);
        Assert.Equal("Authorization", result.Value.TokenHeader);
    }

    [Fact]
    public async Task FallsBackToTheBoatHeaderWhenTheProxyReplacedAuthorization()
    {
        // Stands in for the token Static Web Apps may put in Authorization for its linked backend.
        var proxyToken = TestBoatTokens.Bearer(new BoatTokenRequest
        {
            Issuer = "https://swa.example/",
            SigningKey = TestBoatTokens.NewKey("swa-key"),
        });

        var result = await CreateApi().EchoAsync(
            Request(authorization: proxyToken, boatAuthorization: TestBoatTokens.Bearer()), CancellationToken.None);

        Assert.True(result.IsSuccess, result.ToString());
        Assert.Equal(BoatTrialApi.BoatAuthorizationHeader, result.Value.TokenHeader);
    }

    [Fact]
    public async Task RefusesWhenNeitherHeaderHoldsADeviceToken()
    {
        var expired = TestBoatTokens.Bearer(new BoatTokenRequest
        {
            NotBefore = TestBoatTokens.Now.AddHours(-3),
            Expires = TestBoatTokens.Now.AddHours(-2),
        });

        var result = await CreateApi().EchoAsync(Request(authorization: "Basic eA==", boatAuthorization: expired), CancellationToken.None);

        Assert.True(result.IsFailure);
        Assert.Equal(ErrorKind.Forbidden, result.Error.Kind);
    }

    [Fact]
    public async Task RefusesARequestWithNoToken()
    {
        var result = await CreateApi().EchoAsync(Request(), CancellationToken.None);

        Assert.True(result.IsFailure);
        Assert.Equal(ErrorKind.Forbidden, result.Error.Kind);
        Assert.Contains("No bearer token", result.Error.Message, StringComparison.Ordinal);
    }
}
