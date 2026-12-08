/*
 * Module Name
 *
 *      RolesApi.cs
 *
 * Abstract
 *
 *      POST /api/GetRoles: Static Web Apps' roles function (auth.rolesSource), called once at each sign-in
 *      with the identity provider's claims. It passes on the Entra app roles in the roles claim (decision #35),
 *      keeping only the four known names. Touches no store; Static Web Apps blocks external calls to it.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using NashaApi.Helpers;

using NashaLib;
using NashaLib.Domain;

namespace NashaApi.Apis;

// Serialised as {"roles":[...]}, the shape Static Web Apps requires.
public sealed record GetRolesResponse(IReadOnlyList<string> Roles);

public sealed partial class RolesApi(IOptions<NashaOptions> options, ILogger<RolesApi> logger)
{
    public const string Route = "GetRoles";

    // The request carries the provider's access token too, so allow a few tokens' worth and no more.
    public const int MaxRequestBytes = 64 * 1024;

    // App Service authentication, which Static Web Apps' sign-in follows, may name the claim either way.
    private static readonly string[] _roleClaimTypes = ["roles", "http://schemas.microsoft.com/ws/2008/06/identity/claims/role"];

    private static readonly string[] _objectIdClaimTypes = ["oid", "http://schemas.microsoft.com/identity/claims/objectidentifier"];

    private static readonly GetRolesResponse _noRoles = new([]);

    // A body we can't read gets no roles rather than an error, so the person is still signed in, just without access.
    public async Task<GetRolesResponse> GetRolesAsync(Stream body, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(body);

        var roles = await ReadRequestAsync(body, cancellationToken);
        if (roles is null)
        {
            LogUnreadable(logger);
            return _noRoles;
        }

        return new GetRolesResponse(roles.Order().Select(RoleRules.ToSiteRoleName).ToList());
    }

    private async Task<IReadOnlySet<Role>?> ReadRequestAsync(Stream body, CancellationToken cancellationToken)
    {
        using var buffer = new MemoryStream();
        var chunk = new byte[8 * 1024];
        int read;
        while ((read = await body.ReadAsync(chunk, cancellationToken)) > 0)
        {
            if (buffer.Length + read > MaxRequestBytes)
            {
                return null;
            }

            buffer.Write(chunk, 0, read);
        }

        try
        {
            using var document = JsonDocument.Parse(
                buffer.ToArray(), new JsonDocumentOptions { AllowDuplicateProperties = false });
            return ParseRequest(document.RootElement);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private IReadOnlySet<Role>? ParseRequest(JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Object
            || !root.TryGetProperty("identityProvider", out var providerElement)
            || providerElement.ValueKind != JsonValueKind.String
            || !SignInProviders.IsAccepted(providerElement.GetString(), options.Value.Environment))
        {
            return null;
        }

        var claims = ReadClaims(root);
        if (claims is null)
        {
            return null;
        }

        // Trial 2: the claim names Static Web Apps sends aren't documented for custom OIDC, so record them (names only).
        var hasUserDetails = root.TryGetProperty("userDetails", out var detailsElement)
            && detailsElement.ValueKind == JsonValueKind.String && !string.IsNullOrEmpty(detailsElement.GetString());
        var claimTypes = string.Join(",", claims.Select(claim => UntrustedText.ForLog(claim.Type)).Distinct().Order());
        if (!HasConsistentIdentity(root, claims))
        {
            LogSignInShape(logger, claimTypes, hasUserDetails, identityConsistent: false, roleClaims: 0);
            return null;
        }

        // Unknown role names are dropped, so only the four app roles can reach the site's route rules.
        var roles = new HashSet<Role>();
        foreach (var claim in claims.Where(claim => _roleClaimTypes.Contains(claim.Type)))
        {
            if (RoleRules.TryParseSiteRoleName(claim.Value, out var role))
            {
                roles.Add(role);
            }
        }

        LogSignInShape(logger, claimTypes, hasUserDetails, identityConsistent: true, roleClaims: roles.Count);
        return roles;
    }

    // Roles only for a sign-in that names exactly one account: by object id in the claims, userDetails, or both agreeing.
    private static bool HasConsistentIdentity(JsonElement root, List<(string Type, string Value)> claims)
    {
        // Two different object ids in one sign-in is not something Entra sends.
        var objectIds = claims.Where(claim => _objectIdClaimTypes.Contains(claim.Type)).Select(claim => claim.Value).Distinct().ToList();
        if (objectIds.Count > 1)
        {
            return false;
        }

        // IdentityKey takes object ids only, so an email-shaped userDetails names no account.
        IdentityKey? fromDetails = null;
        if (root.TryGetProperty("userDetails", out var details)
            && (details.ValueKind != JsonValueKind.String || !IdentityKey.TryParse(details.GetString(), out fromDetails)))
        {
            fromDetails = null;
        }

        IdentityKey? fromClaims = null;
        if (objectIds.Count == 1 && !IdentityKey.TryParse(objectIds[0], out fromClaims))
        {
            return false;
        }

        // With nameClaimType set to the object id claim, both name the same account; if they disagree, trust neither.
        if (fromClaims is not null && fromDetails is not null && fromClaims != fromDetails)
        {
            return false;
        }

        return (fromClaims ?? fromDetails) is not null;
    }

    // Missing claims is fine (no roles); claims of the wrong shape means the request isn't from Static Web Apps.
    private static List<(string Type, string Value)>? ReadClaims(JsonElement root)
    {
        var claims = new List<(string Type, string Value)>();
        if (!root.TryGetProperty("claims", out var claimsElement))
        {
            return claims;
        }

        if (claimsElement.ValueKind != JsonValueKind.Array)
        {
            return null;
        }

        foreach (var claim in claimsElement.EnumerateArray())
        {
            if (claim.ValueKind != JsonValueKind.Object
                || !claim.TryGetProperty("typ", out var type) || type.ValueKind != JsonValueKind.String
                || !claim.TryGetProperty("val", out var value) || value.ValueKind != JsonValueKind.String)
            {
                return null;
            }

            claims.Add((type.GetString()!, value.GetString()!));
        }

        return claims;
    }

    // Never log the object id or the roles: only what happened.
    [LoggerMessage(Level = LogLevel.Warning, Message = "GetRoles: unreadable or unaccepted sign-in request; no roles returned")]
    private static partial void LogUnreadable(ILogger logger);

    // Claim names, never claim values: they are fixed protocol names, not personal data.
    [LoggerMessage(Level = LogLevel.Information, Message = "GetRoles: claim types [{ClaimTypes}], userDetails present {HasUserDetails}, identity consistent {IdentityConsistent}, roles {RoleClaims}")]
    private static partial void LogSignInShape(ILogger logger, string claimTypes, bool hasUserDetails, bool identityConsistent, int roleClaims);
}
