/*
 * Module Name
 *
 *      NashaPrincipal.cs
 *
 * Reference
 *
 *      docs/architecture/people/people.md section 5
 *
 * Abstract
 *
 *      Who is calling and their roles, from Static Web Apps'
 *      x-ms-client-principal header. Static Web Apps sets userRoles at sign-in
 *      from our roles function, which passes on the Entra app roles only the
 *      four known roles count, and none means Guest.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Primitives;
using NashaLib.Common;
using NashaLib.Settings;

namespace NashaApi.Helpers;

public sealed record NashaPrincipal
{
    public static NashaPrincipal Anonymous { get; } = new();

    public IdentityKey? User { get; init; }

    public string? IdentityProvider { get; init; }

    // Empty unless signed in; a signed-in person with no app role holds Guest
    // alone.
    public IReadOnlySet<Role> Roles { get; init; } = new HashSet<Role>();

    public bool IsAuthenticated => User is not null;
}

// One provider, External ID with email codes (staticwebapp.config.json), plus
// NashaWeb's development sign-in.
public static class SignInProviders
{
    public const string Entra = "entra";

    // Accepted only in Local.
    public const string Dev = "dev";

    public static bool IsAccepted(
        string? provider,
        NashaEnvironment environment
    ) =>
        provider == Entra
        || (provider == Dev && environment == NashaEnvironment.Local);
}

public static class ClientPrincipalHeader
{
    public const string Name = "x-ms-client-principal";

    // Far above a real principal (no claims are forwarded to the API); anything
    // larger is refused unread.
    [FixedLimit(
        FixedLimitArea.Requests,
        "Longest sign-in principal header accepted; a longer one is refused unread",
        "characters"
    )]
    public const int MaxEncodedLength = 8 * 1024;

    // Static Web Apps' two built-in roles plus our four, with room to spare;
    // more means the header isn't one it sent.
    [FixedLimit(
        FixedLimitArea.Requests,
        "Most roles a sign-in principal may carry",
        "roles"
    )]
    public const int MaxRoles = 16;

    private static readonly string[] _builtInRoles =
    [
        "anonymous",
        "authenticated",
    ];

    // Strict: anything missing, malformed, duplicated or from an unknown
    // provider is anonymous.
    public static NashaPrincipal Parse(
        string? encoded,
        NashaEnvironment environment
    )
    {
        if (string.IsNullOrEmpty(encoded) || encoded.Length > MaxEncodedLength)
        {
            return NashaPrincipal.Anonymous;
        }

        byte[] buffer = new byte[encoded.Length];
        if (!Convert.TryFromBase64String(encoded, buffer, out int length))
        {
            return NashaPrincipal.Anonymous;
        }

        string json;
        try
        {
            json = new UTF8Encoding(
                encoderShouldEmitUTF8Identifier: false,
                throwOnInvalidBytes: true
            ).GetString(buffer, 0, length);
        }
        catch (DecoderFallbackException)
        {
            return NashaPrincipal.Anonymous;
        }

        try
        {
            using JsonDocument document = JsonDocument.Parse(
                json,
                new JsonDocumentOptions { AllowDuplicateProperties = false }
            );
            return FromJson(document.RootElement, environment);
        }
        catch (JsonException)
        {
            return NashaPrincipal.Anonymous;
        }
    }

    // The same shape Static Web Apps sends; used by NashaWeb's development
    // sign-in and the tests.
    public static string Encode(
        string identityProvider,
        string userId,
        string userDetails,
        IEnumerable<Role> roles
    )
    {
        ArgumentNullException.ThrowIfNull(roles);

        string json = JsonSerializer.Serialize(
            new
            {
                identityProvider,
                userId,
                userDetails,
                userRoles = _builtInRoles
                    .Concat(
                        roles
                            .Distinct()
                            .Order()
                            .Select(RoleRules.ToSiteRoleName)
                    )
                    .ToArray(),
            }
        );
        return Convert.ToBase64String(Encoding.UTF8.GetBytes(json));
    }

    private static NashaPrincipal FromJson(
        JsonElement root,
        NashaEnvironment environment
    )
    {
        if (
            root.ValueKind != JsonValueKind.Object
            || !TryGetString(root, "identityProvider", out string? provider)
            || !TryGetString(root, "userId", out _)
            || !TryGetString(root, "userDetails", out string? userDetails)
        )
        {
            return NashaPrincipal.Anonymous;
        }

        if (
            !SignInProviders.IsAccepted(provider, environment)
            || !IdentityKey.TryParse(userDetails, out IdentityKey? user)
        )
        {
            return NashaPrincipal.Anonymous;
        }

        if (!TryReadRoles(root, out IReadOnlySet<Role>? roles))
        {
            return NashaPrincipal.Anonymous;
        }

        // Signed in with no app role is Guest, whatever the header says; it
        // never reads "guest" from it.
        return new NashaPrincipal
        {
            User = user,
            IdentityProvider = provider,
            Roles = roles.Count == 0 ? new HashSet<Role> { Role.Guest } : roles,
        };
    }

    // A malformed userRoles marks the header as not from Static Web Apps. Names
    // we don't know are not roles here.
    private static bool TryReadRoles(
        JsonElement root,
        out IReadOnlySet<Role> roles
    )
    {
        HashSet<Role> known = new();
        roles = known;
        if (!root.TryGetProperty("userRoles", out JsonElement element))
        {
            return true;
        }

        if (
            element.ValueKind != JsonValueKind.Array
            || element.GetArrayLength() > MaxRoles
        )
        {
            return false;
        }

        foreach (JsonElement name in element.EnumerateArray())
        {
            if (name.ValueKind != JsonValueKind.String)
            {
                return false;
            }

            if (RoleRules.TryParseSiteRoleName(name.GetString(), out Role role))
            {
                known.Add(role);
            }
        }

        return true;
    }

    private static bool TryGetString(
        JsonElement element,
        string name,
        out string value
    )
    {
        value = string.Empty;
        if (
            !element.TryGetProperty(name, out JsonElement property)
            || property.ValueKind != JsonValueKind.String
        )
        {
            return false;
        }

        value = property.GetString() ?? string.Empty;
        return value.Length > 0;
    }
}

public sealed class PrincipalReader(IOptions<NashaOptions> options)
{
    // More than one header value can't have come from Static Web Apps alone.
    public NashaPrincipal Read(HttpRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        StringValues values = request.Headers[ClientPrincipalHeader.Name];
        return values.Count == 1
            ? ClientPrincipalHeader.Parse(values[0], options.Value.Environment)
            : NashaPrincipal.Anonymous;
    }
}
