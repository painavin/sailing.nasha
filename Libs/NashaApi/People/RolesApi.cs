/*
 * Module Name
 *
 *      RolesApi.cs
 *
 * Reference
 *
 *      docs/architecture/people/people.md section 5
 *      docs/architecture/common/observability.md section 1
 *
 * Abstract
 *
 *      POST /api/GetRoles: Static Web Apps' roles function (auth.rolesSource),
 *      called once at each sign-in with the identity provider's claims. It
 *      passes on the Entra app roles in the roles claim, keeping only the four
 *      known names, or "guest" when there are none. It is also where a sign-in
 *      is recorded for the people list (decision
 *      #43), since the claims (name, email) reach only this call; Static Web
 *      Apps blocks external calls to it.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NashaApi.Helpers;
using NashaLib.Common;
using NashaLib.People;
using NashaLib.Settings;

namespace NashaApi.Apis;

// Serialised as {"roles":[...]}, the shape Static Web Apps requires.
public sealed record GetRolesResponse(IReadOnlyList<string> Roles);

public sealed partial class RolesApi(
    IOptions<NashaOptions> options,
    IPeopleRecorder recorder,
    ILogger<RolesApi> logger
)
{
    public const string Route = "GetRoles";

    // The request carries the provider's access token too, so allow a few
    // tokens' worth and no more.
    [FixedLimit(
        FixedLimitArea.Requests,
        "Largest body the sign-in roles call accepts",
        "bytes"
    )]
    public const int MaxRequestBytes = 64 * 1024;

    // App Service authentication, which Static Web Apps' sign-in follows, may
    // name the claim either way.
    private static readonly string[] _roleClaimTypes =
    [
        "roles",
        "http://schemas.microsoft.com/ws/2008/06/identity/claims/role",
    ];

    private static readonly string[] _objectIdClaimTypes =
    [
        "oid",
        "http://schemas.microsoft.com/identity/claims/objectidentifier",
    ];

    // The claim names Entra sends for the display name and the email (the long
    // names are App Service's mapping).
    private static readonly string[] _nameClaimTypes =
    [
        "name",
        "http://schemas.xmlsoap.org/ws/2005/05/identity/claims/name",
    ];

    private static readonly string[] _emailClaimTypes =
    [
        "email",
        "http://schemas.xmlsoap.org/ws/2005/05/identity/claims/emailaddress",
    ];

    private static readonly GetRolesResponse _noRoles = new([]);

    // What a sign-in tells us: who (object id), their roles, and the claims a
    // name and email come from.
    private sealed record SignIn(
        IdentityKey ObjectId,
        IReadOnlySet<Role> Roles,
        string? NameClaim,
        string? EmailClaim
    );

    // A body we can't read gets no roles rather than an error, so the person is
    // still signed in, just without access.
    public async Task<GetRolesResponse> GetRolesAsync(
        Stream body,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(body);

        SignIn? signIn = await ReadRequestAsync(body, cancellationToken);
        if (signIn is null)
        {
            LogUnreadable(logger);
            return _noRoles;
        }

        await RecordAsync(signIn, cancellationToken);
        // No app role means "guest", the same rights as the public; it is not
        // recorded as a role.
        return new GetRolesResponse(
            signIn.Roles.Count == 0
                ? [RoleRules.GuestName]
                : signIn.Roles.Order().Select(RoleRules.ToSiteRoleName).ToList()
        );
    }

    // A failure here must not stop the sign-in: the person still gets their
    // roles, and we log that the list missed them.
    private async Task RecordAsync(
        SignIn signIn,
        CancellationToken cancellationToken
    )
    {
        // Logs may name the person. Sanitised, since the claims are the
        // caller's text.
        string name = PersonNames.Derive(
            signIn.NameClaim,
            signIn.EmailClaim,
            signIn.Roles
        );
        Who who = new(
            UntrustedText.ForLog(signIn.ObjectId.Value),
            UntrustedText.ForLog(name),
            UntrustedText.ForLog(signIn.EmailClaim),
            string.Join(
                ",",
                signIn.Roles.Order().Select(RoleRules.ToSiteRoleName)
            )
        );
        try
        {
            SignInRecording recording = await recorder.RecordAsync(
                new PersonSignIn(
                    signIn.ObjectId.Value,
                    name,
                    signIn.EmailClaim,
                    [.. signIn.Roles.Order().Select(RoleRules.ToSiteRoleName)]
                ),
                cancellationToken
            );
            LogSignedIn(
                logger,
                who.Name,
                who.Email,
                who.ObjectId,
                who.Roles,
                recording switch
                {
                    SignInRecording.Created => "true",
                    SignInRecording.Updated => "updated",
                    _ => "false",
                }
            );
        }
        catch (Exception exception)
        {
            // Never the exception's message: it can carry the document. Type
            // and status fields only.
            StorageFailure failure = StorageFailure.Describe(exception);
            switch (failure.Kind)
            {
                case StorageFailureKind.Cosmos:
                    LogRecordFailedCosmos(
                        logger,
                        failure.ExceptionType,
                        failure.StatusCode,
                        failure.SubStatusCode,
                        failure.RetryAfterMs,
                        who.Name,
                        who.Email,
                        who.ObjectId,
                        who.Roles
                    );
                    break;
                case StorageFailureKind.Cancelled:
                    // Cancelled without our token means a Cosmos or network
                    // timeout; with it, the host cut the call off.
                    LogRecordCancelled(
                        logger,
                        failure.ExceptionType,
                        cancellationToken.IsCancellationRequested,
                        who.Name,
                        who.Email,
                        who.ObjectId,
                        who.Roles
                    );
                    break;
                default:
                    LogRecordFailed(
                        logger,
                        failure.ExceptionType,
                        who.Name,
                        who.Email,
                        who.ObjectId,
                        who.Roles
                    );
                    break;
            }
        }
    }

    private sealed record Who(
        string ObjectId,
        string Name,
        string Email,
        string Roles
    );

    private async Task<SignIn?> ReadRequestAsync(
        Stream body,
        CancellationToken cancellationToken
    )
    {
        using MemoryStream buffer = new();
        byte[] chunk = new byte[8 * 1024];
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
            using JsonDocument document = JsonDocument.Parse(
                buffer.ToArray(),
                new JsonDocumentOptions { AllowDuplicateProperties = false }
            );
            return ParseRequest(document.RootElement);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private SignIn? ParseRequest(JsonElement root)
    {
        if (
            root.ValueKind != JsonValueKind.Object
            || !root.TryGetProperty(
                "identityProvider",
                out JsonElement providerElement
            )
            || providerElement.ValueKind != JsonValueKind.String
            || !SignInProviders.IsAccepted(
                providerElement.GetString(),
                options.Value.Environment
            )
        )
        {
            return null;
        }

        List<(string Type, string Value)>? claims = ReadClaims(root);
        if (claims is null)
        {
            return null;
        }

        // Trial 2: the claim names Static Web Apps sends aren't documented for
        // custom OIDC, so record them (names only).
        bool hasUserDetails =
            root.TryGetProperty("userDetails", out JsonElement detailsElement)
            && detailsElement.ValueKind == JsonValueKind.String
            && !string.IsNullOrEmpty(detailsElement.GetString());
        string claimTypes = string.Join(
            ",",
            claims
                .Select(claim => UntrustedText.ForLog(claim.Type))
                .Distinct()
                .Order()
        );
        if (!TryGetIdentity(root, claims, out IdentityKey? objectId))
        {
            LogSignInShape(
                logger,
                claimTypes,
                hasUserDetails,
                identityConsistent: false,
                roleClaims: 0
            );
            return null;
        }

        // Unknown role names (and "guest") are dropped, so only the four app
        // roles can reach the site's route rules.
        HashSet<Role> roles = new();
        foreach (
            (string Type, string Value) claim in claims.Where(claim =>
                _roleClaimTypes.Contains(claim.Type)
            )
        )
        {
            if (RoleRules.TryParseSiteRoleName(claim.Value, out Role role))
            {
                roles.Add(role);
            }
        }

        LogSignInShape(
            logger,
            claimTypes,
            hasUserDetails,
            identityConsistent: true,
            roleClaims: roles.Count
        );
        return new SignIn(
            objectId,
            roles,
            FirstClaim(claims, _nameClaimTypes),
            FirstClaim(claims, _emailClaimTypes)
        );
    }

    // Roles only for a sign-in that names exactly one account: by object id in
    // the claims, userDetails, or both agreeing.
    private static bool TryGetIdentity(
        JsonElement root,
        List<(string Type, string Value)> claims,
        [NotNullWhen(true)] out IdentityKey? identity
    )
    {
        identity = null;
        // Two different object ids in one sign-in is not something Entra sends.
        List<string> objectIds = claims
            .Where(claim => _objectIdClaimTypes.Contains(claim.Type))
            .Select(claim => claim.Value)
            .Distinct()
            .ToList();
        if (objectIds.Count > 1)
        {
            return false;
        }

        // IdentityKey takes object ids only, so an email-shaped userDetails
        // names no account.
        IdentityKey? fromDetails = null;
        if (
            root.TryGetProperty("userDetails", out JsonElement details)
            && (
                details.ValueKind != JsonValueKind.String
                || !IdentityKey.TryParse(details.GetString(), out fromDetails)
            )
        )
        {
            fromDetails = null;
        }

        IdentityKey? fromClaims = null;
        if (
            objectIds.Count == 1
            && !IdentityKey.TryParse(objectIds[0], out fromClaims)
        )
        {
            return false;
        }

        // With nameClaimType set to the object id claim, both name the same
        // account; if they disagree, trust neither.
        if (
            fromClaims is not null
            && fromDetails is not null
            && fromClaims != fromDetails
        )
        {
            return false;
        }

        identity = fromClaims ?? fromDetails;
        return identity is not null;
    }

    // More than one value for the claim means we can't tell which is right, so
    // none is used.
    private static string? FirstClaim(
        List<(string Type, string Value)> claims,
        string[] types
    )
    {
        List<string> values = claims
            .Where(claim => types.Contains(claim.Type))
            .Select(claim => claim.Value)
            .Distinct()
            .ToList();
        return values.Count == 1 ? values[0] : null;
    }

    // Missing claims is fine (no roles); claims of the wrong shape means the
    // request isn't from Static Web Apps.
    private static List<(string Type, string Value)>? ReadClaims(
        JsonElement root
    )
    {
        List<(string Type, string Value)> claims = new();
        if (!root.TryGetProperty("claims", out JsonElement claimsElement))
        {
            return claims;
        }

        if (claimsElement.ValueKind != JsonValueKind.Array)
        {
            return null;
        }

        foreach (JsonElement claim in claimsElement.EnumerateArray())
        {
            if (
                claim.ValueKind != JsonValueKind.Object
                || !claim.TryGetProperty("typ", out JsonElement type)
                || type.ValueKind != JsonValueKind.String
                || !claim.TryGetProperty("val", out JsonElement value)
                || value.ValueKind != JsonValueKind.String
            )
            {
                return null;
            }

            claims.Add((type.GetString()!, value.GetString()!));
        }

        return claims;
    }

    // Never log the object id or the roles: only what happened.
    [LoggerMessage(
        Level = LogLevel.Warning,
        Message = "GetRoles: unreadable or unaccepted sign-in request; no roles returned"
    )]
    private static partial void LogUnreadable(ILogger logger);

    // The person's name, email and object id may be logged; never the
    // exception's message.
    [LoggerMessage(
        Level = LogLevel.Warning,
        Message = "GetRoles: the sign-in couldn't be recorded in the people list ({ExceptionType}); roles were still returned. Person {Name} {Email} {ObjectId} roles={Roles}"
    )]
    private static partial void LogRecordFailed(
        ILogger logger,
        string exceptionType,
        string name,
        string email,
        string objectId,
        string roles
    );

    [LoggerMessage(
        Level = LogLevel.Warning,
        Message = "GetRoles: the sign-in couldn't be recorded in the people list ({ExceptionType}, status {StatusCode}, substatus {SubStatusCode}, retry after {RetryAfterMs} ms); roles were still returned. Person {Name} {Email} {ObjectId} roles={Roles}"
    )]
    private static partial void LogRecordFailedCosmos(
        ILogger logger,
        string exceptionType,
        int? statusCode,
        int? subStatusCode,
        int? retryAfterMs,
        string name,
        string email,
        string objectId,
        string roles
    );

    [LoggerMessage(
        Level = LogLevel.Warning,
        Message = "GetRoles: recording the sign-in was cancelled ({ExceptionType}), request cancelled {RequestCancelled}; roles were still returned. Person {Name} {Email} {ObjectId} roles={Roles}"
    )]
    private static partial void LogRecordCancelled(
        ILogger logger,
        string exceptionType,
        bool requestCancelled,
        string name,
        string email,
        string objectId,
        string roles
    );

    [LoggerMessage(
        Level = LogLevel.Information,
        Message = "Signed in: {Name} {Email} {ObjectId} roles={Roles}, recorded={Recorded}"
    )]
    private static partial void LogSignedIn(
        ILogger logger,
        string name,
        string email,
        string objectId,
        string roles,
        string recorded
    );

    // Claim names, never claim values: they are fixed protocol names, not
    // personal data.
    [LoggerMessage(
        Level = LogLevel.Information,
        Message = "GetRoles: claim types [{ClaimTypes}], userDetails present {HasUserDetails}, identity consistent {IdentityConsistent}, roles {RoleClaims}"
    )]
    private static partial void LogSignInShape(
        ILogger logger,
        string claimTypes,
        bool hasUserDetails,
        bool identityConsistent,
        int roleClaims
    );
}
