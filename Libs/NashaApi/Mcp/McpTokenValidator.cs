/*
 * Module Name
 *
 *      McpTokenValidator.cs
 *
 * Reference
 *
 *      docs/architecture/common/mcp-connector.md section 4
 *
 * Abstract
 *
 *      Checks a connector's Entra access token with Microsoft.IdentityModel:
 *      signature, issuer, audience and lifetime, then a user token that
 *      carries a scope, from an allowed client. No site role is the Public
 *      caller. Returns the caller as a ClaimsPrincipal.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Claims;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using NashaLib.Common;

namespace NashaApi.Mcp;

// Entra's signing keys for the connector's tenant, kept apart from the
// boats' so each follows its own options.
public sealed record McpMetadata(BaseConfigurationManager Manager);

public sealed class McpTokenValidator
{
    private const int MaxHeaderLength = 16 * 1024;
    private const string BearerPrefix = "Bearer ";

    // Entra and Azure keep good time, so the skew allowance stays small.
    private static readonly TimeSpan _clockSkew = TimeSpan.FromMinutes(1);

    private readonly McpOptions _options;
    private readonly McpMetadata _metadata;
    private readonly TimeProvider _timeProvider;
    private readonly JsonWebTokenHandler _handler = new()
    {
        MapInboundClaims = false,
    };

    public McpTokenValidator(
        IOptions<McpOptions> options,
        McpMetadata metadata,
        TimeProvider timeProvider
    )
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(metadata);
        ArgumentNullException.ThrowIfNull(timeProvider);

        _options = options.Value;
        _metadata = metadata;
        _timeProvider = timeProvider;
    }

    public bool IsConfigured => _options.IsConfigured;

    // Takes the whole header value ("Bearer <token>"). Token faults are
    // refusals; metadata outages throw.
    public async Task<Result<ClaimsPrincipal>> ValidateAsync(
        string? headerValue,
        CancellationToken cancellationToken
    )
    {
        if (!_options.IsConfigured)
        {
            return Error.Forbidden("The connector has no Entra tenant.");
        }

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

        string token = headerValue[BearerPrefix.Length..].Trim();
        if (!_handler.CanReadToken(token))
        {
            return Error.Forbidden("The bearer token is not a JWT.");
        }

        // Fetched here so an Entra outage surfaces as an exception, not as a
        // refused caller.
        await _metadata
            .Manager.GetBaseConfigurationAsync(cancellationToken)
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

        // A person signs in through the connector: a delegated token always
        // has a scope, an app-only one never does.
        if (
            !jwt.TryGetPayloadValue<string>("scp", out string? scope)
            || string.IsNullOrWhiteSpace(scope)
        )
        {
            return Error.Forbidden("The token carries no scope.");
        }

        IReadOnlyList<string> allowed = _options.AllowedClientIds;
        if (
            allowed.Count > 0
            && (
                !jwt.TryGetPayloadValue<string>("azp", out string? client)
                || !allowed.Contains(client, StringComparer.OrdinalIgnoreCase)
            )
        )
        {
            return Error.Forbidden("The token's client is not allowed.");
        }

        // No `roles` is the Public caller; values that are not site roles
        // are dropped here, so nothing downstream can mistake them for one.
        ClaimsIdentity identity = new(
            jwt.Claims.Where(claim =>
                claim.Type != "roles"
                || RoleRules.TryParseSiteRoleName(claim.Value, out _)
            ),
            "Entra",
            nameType: "preferred_username",
            roleType: "roles"
        );
        return new ClaimsPrincipal(identity);
    }

    private TokenValidationParameters Parameters() =>
        new()
        {
            ValidIssuer = _options.Issuer,
            ValidAudience = _options.Audience,
            ConfigurationManager = _metadata.Manager,
            ValidAlgorithms = [SecurityAlgorithms.RsaSha256],
            RequireSignedTokens = true,
            RequireExpirationTime = true,
            ValidateIssuer = true,
            ValidateAudience = true,
            ValidateLifetime = true,
            ClockSkew = _clockSkew,
            LifetimeValidator = IsWithinLifetime,
        };

    // The injected clock, so tests can sit on the thresholds.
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
            || now >= expires.Value.ToUniversalTime() + _clockSkew
        )
        {
            return false;
        }

        return notBefore is null
            || now >= notBefore.Value.ToUniversalTime() - _clockSkew;
    }
}
