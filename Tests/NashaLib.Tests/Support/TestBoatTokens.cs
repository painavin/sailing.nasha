/*
 * Module Name
 *
 *      TestBoatTokens.cs
 *
 * Abstract
 *
 *      Entra-shaped boat access tokens signed in memory with a throwaway key,
 *      and a validator that trusts that key instead of Entra's metadata.
 *      Nothing is written to disk or fetched.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.Security.Cryptography;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;
using NashaApi.Helpers;

namespace NashaLib.Tests;

public sealed class FixedTimeProvider(DateTimeOffset now) : TimeProvider
{
    public DateTimeOffset Now { get; set; } = now;

    public override DateTimeOffset GetUtcNow() => Now;

    // Unlike FakeTimeProvider, a negative step is allowed, so a test can jump
    // the clock back.
    public void Advance(TimeSpan step) => Now += step;
}

internal sealed record BoatTokenRequest
{
    public string? Issuer { get; init; }

    public string Audience { get; init; } = TestBoatTokens.ApiClientId;

    public string ClientId { get; init; } = TestBoatTokens.DeviceClientId;

    public string? ObjectId { get; init; } =
        "5b3a0c1e-0000-4000-8000-00000000b0a7";

    public IReadOnlyList<string>? Roles { get; init; } =
    [BoatTokenValidator.CheckInRole];

    // object, so a test can send a non-string scp (an array or a number).
    public object? Scope { get; init; }

    // Entra's idtyp optional claim: "app" for an app-only token; null leaves it
    // out.
    public string? TokenType { get; init; } = "app";

    public DateTimeOffset NotBefore { get; init; } =
        TestBoatTokens.Now.AddMinutes(-5);

    public DateTimeOffset Expires { get; init; } =
        TestBoatTokens.Now.AddMinutes(70);

    public SecurityKey? SigningKey { get; init; }
}

internal static class TestBoatTokens
{
    public const string TenantId = "11111111-2222-4333-8444-555555555555";
    public const string OtherTenantId = "99999999-8888-4777-8666-555555555555";
    public const string ApiClientId = "aaaaaaaa-0000-4000-8000-0000000000a1";
    public const string DeviceClientId = "dddddddd-0000-4000-8000-0000000000d1";
    public const string OtherDeviceClientId =
        "dddddddd-0000-4000-8000-0000000000d2";

    // Far from the real date, so a check that read the system clock instead of
    // the injected one would fail.
    public static readonly DateTimeOffset Now = new(
        2031,
        6,
        1,
        12,
        0,
        0,
        TimeSpan.Zero
    );

    public static readonly RsaSecurityKey EntraKey = NewKey("entra-test-key");

    public static string Issuer(string tenantId = TenantId) =>
        $"https://login.microsoftonline.com/{tenantId}/v2.0";

    public static RsaSecurityKey NewKey(string keyId) =>
        new(RSA.Create(2048)) { KeyId = keyId };

    public static BoatAuthOptions Options() =>
        new()
        {
            TenantId = TenantId,
            Audience = ApiClientId,
            AllowedClientIds = [DeviceClientId],
        };

    public static StaticConfigurationManager<OpenIdConnectConfiguration> Metadata()
    {
        OpenIdConnectConfiguration configuration = new() { Issuer = Issuer() };
        configuration.SigningKeys.Add(EntraKey);
        return new StaticConfigurationManager<OpenIdConnectConfiguration>(
            configuration
        );
    }

    public static BoatTokenValidator Validator(
        BoatAuthOptions? options = null,
        TimeProvider? time = null
    ) =>
        new(
            Microsoft.Extensions.Options.Options.Create(options ?? Options()),
            Metadata(),
            time ?? new FixedTimeProvider(Now)
        );

    public static string Create(BoatTokenRequest? request = null)
    {
        request ??= new BoatTokenRequest();
        Dictionary<string, object> claims = new()
        {
            ["azp"] = request.ClientId,
            ["tid"] = TenantId,
            ["ver"] = "2.0",
        };
        if (request.ObjectId is not null)
        {
            claims["oid"] = request.ObjectId;
            claims["sub"] = request.ObjectId;
        }

        if (request.Roles is not null)
        {
            claims["roles"] = request.Roles;
        }

        if (request.Scope is not null)
        {
            claims["scp"] = request.Scope;
        }

        if (request.TokenType is not null)
        {
            claims["idtyp"] = request.TokenType;
        }

        SecurityTokenDescriptor descriptor = new()
        {
            Issuer = request.Issuer ?? Issuer(),
            Audience = request.Audience,
            Claims = claims,
            NotBefore = request.NotBefore.UtcDateTime,
            IssuedAt = request.NotBefore.UtcDateTime,
            Expires = request.Expires.UtcDateTime,
            SigningCredentials = new SigningCredentials(
                request.SigningKey ?? EntraKey,
                SecurityAlgorithms.RsaSha256
            ),
        };

        return new JsonWebTokenHandler().CreateToken(descriptor);
    }

    public static string Bearer(BoatTokenRequest? request = null) =>
        "Bearer " + Create(request);
}
