/*
 * Module Name
 *
 *      BoatTokenValidator.cs
 *
 * Reference
 *
 *      docs/architecture/boat/boat-checkin.md section 2
 *
 * Abstract
 *
 *      Checks a boat's Entra access token with Microsoft.IdentityModel:
 *      signature, issuer, audience and lifetime, then an app-only token
 *      carrying the Boat.CheckIn role from an allowed device client ID.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using NashaLib.Boat;
using NashaLib.Common;
using NashaLib.Settings;

namespace NashaApi.Helpers;

public sealed class BoatTokenValidator
{
    public const string CheckInRole = "Boat.CheckIn";

    // Entra access tokens are 1-3 KB; anything this large is not one.
    [FixedLimit(
        FixedLimitArea.Requests,
        "Longest authorization header a boat request may send",
        "characters"
    )]
    public const int MaxHeaderLength = 16 * 1024;

    // Entra and Azure keep good time, so the skew allowance stays small.
    [FixedLimit(
        FixedLimitArea.Time,
        "Clock difference allowed when checking a boat token"
    )]
    public static readonly TimeSpan ClockSkew = TimeSpan.FromMinutes(1);

    private const string BearerPrefix = "Bearer ";

    private readonly BoatAuthOptions _options;
    private readonly BaseConfigurationManager _metadata;
    private readonly TimeProvider _timeProvider;
    private readonly HashSet<string> _allowedClientIds;
    private readonly JsonWebTokenHandler _handler = new()
    {
        MapInboundClaims = false,
    };

    public BoatTokenValidator(
        IOptions<BoatAuthOptions> options,
        BaseConfigurationManager metadata,
        TimeProvider timeProvider
    )
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(metadata);
        ArgumentNullException.ThrowIfNull(timeProvider);

        _options = options.Value;
        _metadata = metadata;
        _timeProvider = timeProvider;
        _allowedClientIds = _options.AllowedClientIds.ToHashSet(
            StringComparer.OrdinalIgnoreCase
        );
    }

    public bool IsConfigured => _options.IsConfigured;

    // Takes the whole header value ("Bearer <token>"). Token faults are
    // refusals; metadata outages throw.
    public async Task<Result<DeviceIdentity>> ValidateAsync(
        string? headerValue,
        CancellationToken cancellationToken
    )
    {
        if (string.IsNullOrWhiteSpace(headerValue))
        {
            return Error.Forbidden("No bearer token was presented.");
        }

        if (headerValue.Length > MaxHeaderLength)
        {
            return Error.Forbidden("The bearer token is too large.");
        }

        if (
            !headerValue.StartsWith(
                BearerPrefix,
                StringComparison.OrdinalIgnoreCase
            )
        )
        {
            return Error.Forbidden("The credential is not a bearer token.");
        }

        if (!_options.IsConfigured)
        {
            return Error.Forbidden("No Entra tenant is configured for boats.");
        }

        string token = headerValue[BearerPrefix.Length..].Trim();
        if (!_handler.CanReadToken(token))
        {
            return Error.Forbidden("The bearer token is not a JWT.");
        }

        // Fetched here so an Entra metadata outage surfaces as an exception,
        // not as a refused boat.
        await _metadata
            .GetBaseConfigurationAsync(cancellationToken)
            .ConfigureAwait(false);

        TokenValidationResult result = await _handler
            .ValidateTokenAsync(token, Parameters())
            .ConfigureAwait(false);
        if (!result.IsValid)
        {
            return Error.Forbidden(
                $"The bearer token was refused: {result.Exception?.GetType().Name ?? "invalid"}."
            );
        }

        JsonWebToken jwt = (JsonWebToken)result.SecurityToken;

        // A boat signs in as itself: any scp (of any type) means a user token,
        // and idtyp must say app (an optional claim svnasha-api requests,
        // Infra/entra/boatIdentity.bicep).
        if (jwt.TryGetClaim("scp", out _))
        {
            return Error.Forbidden(
                "The token was issued to a user, not to a device."
            );
        }

        if (
            !jwt.TryGetPayloadValue<string>("idtyp", out string? tokenType)
            || !string.Equals(tokenType, "app", StringComparison.Ordinal)
        )
        {
            return Error.Forbidden(
                "The token is not an app-only token (idtyp is not 'app')."
            );
        }

        if (!RolesOf(jwt).Contains(CheckInRole, StringComparer.Ordinal))
        {
            return Error.Forbidden(
                $"The token does not carry the {CheckInRole} role."
            );
        }

        if (
            !jwt.TryGetPayloadValue<string>("azp", out string? clientId)
            || !_allowedClientIds.Contains(clientId)
        )
        {
            return Error.Forbidden(
                $"The client '{UntrustedText.ForLog(clientId)}' is not a registered device."
            );
        }

        if (
            !jwt.TryGetPayloadValue<string>("oid", out string? objectId)
            || string.IsNullOrEmpty(objectId)
        )
        {
            return Error.Forbidden(
                "The token has no service principal object ID."
            );
        }

        return new DeviceIdentity(
            clientId,
            objectId,
            new DateTimeOffset(jwt.ValidTo, TimeSpan.Zero)
        );
    }

    private TokenValidationParameters Parameters() =>
        new()
        {
            ValidIssuer = _options.Issuer,
            ValidAudience = _options.Audience,
            ConfigurationManager = _metadata,
            ValidAlgorithms = [SecurityAlgorithms.RsaSha256],
            RequireSignedTokens = true,
            RequireExpirationTime = true,
            ValidateIssuer = true,
            ValidateAudience = true,
            ValidateLifetime = true,
            ClockSkew = ClockSkew,
            LifetimeValidator = IsWithinLifetime,
        };

    // The injected clock, so tests can sit on the thresholds and jump;
    // IdentityModel's own check reads the system clock.
    private bool IsWithinLifetime(
        DateTime? notBefore,
        DateTime? expires,
        SecurityToken token,
        TokenValidationParameters parameters
    )
    {
        DateTime now = _timeProvider.GetUtcNow().UtcDateTime;
        if (
            expires is null
            || now >= expires.Value.ToUniversalTime() + ClockSkew
        )
        {
            return false;
        }

        return notBefore is null
            || now >= notBefore.Value.ToUniversalTime() - ClockSkew;
    }

    private static string[] RolesOf(JsonWebToken jwt) =>
        jwt.TryGetPayloadValue<string[]>("roles", out string[]? roles)
            ? roles
            : [];
}
