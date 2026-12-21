/*
 * Module Name
 *
 *      UserRules.cs
 *
 * Reference
 *
 *      docs/architecture/people/people.md section 5
 *
 * Abstract
 *
 *      Pure rules for the users verbs: email checks, identity classification,
 *      the site roles, and the UPN pattern that `users create` copies from an
 *      existing code account.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using NashaLib.Common;

namespace NashaLib.People;

public sealed record SiteRoleInfo(string Name, string Meaning);

public static partial class UserRules
{
    public const string WebAppName = "svnasha-web";

    public const string SignUpFlowName = "svnasha-signin";

    public const string SignUpUrl =
        "https://www.sailingnasha.com/.auth/login/entra?post_login_redirect_uri=/account/%3Ffrom%3Dsignin";

    public const string AccountUrl = "https://www.sailingnasha.com/account/";

    // Architecture §4: the roles are the Entra app role values on svnasha-web.
    public static IReadOnlyList<SiteRoleInfo> SiteRoles { get; } =
    [
        new(
            "owner",
            "Everything an Editor can do, plus the Admin area (settings, alarm recipients)."
        ),
        new(
            "editor",
            "Edits the logbook, money, documents and public pages; includes Lookout and Crew."
        ),
        new(
            "lookout",
            "The person ashore keeping an eye out for the boat: everything Crew sees (the logbook, Crew posts, the exact position, alarms); never edits."
        ),
        new("crew", "Reads the logbook, Crew posts and the exact position."),
    ];

    // A recognised site role means they can make entries or be assigned work;
    // anyone else is a Guest.
    public static bool HoldsSiteRole(IEnumerable<string> roles) =>
        roles.Any(role =>
            SiteRoles.Any(site =>
                string.Equals(site.Name, role, StringComparison.Ordinal)
            )
        );

    // Not assignable: the effective role of anyone signed in with no role, with
    // the public's rights.
    public static SiteRoleInfo GuestInfo { get; } =
        new(
            RoleRules.GuestName,
            "Implicit, never assigned: signed in with no role. Same as the public; no private area."
        );

    public const string GuestLabel = RoleRules.GuestName;

    // The tenant's own administrator (issuer exactly "MicrosoftAccount", UPN
    // with #EXT#): not a site visitor, so not a Guest.
    public const string TenantAdminName = "admin";

    public const string TenantAdminLabel = "admin (tenant)";

    public static bool IsTenantAdmin(DirectoryUser user)
    {
        ArgumentNullException.ThrowIfNull(user);

        return user.Identities.Any(identity =>
            string.Equals(
                identity.SignInType,
                "federated",
                StringComparison.OrdinalIgnoreCase
            )
            && string.Equals(
                identity.Issuer,
                "MicrosoftAccount",
                StringComparison.OrdinalIgnoreCase
            )
        );
    }

    // Why a role can't be given, or null when it can be tried; "shorecontact"
    // is the old name of lookout.
    public static string? RefusalFor(string? role) =>
        role?.Trim().ToLowerInvariant() switch
        {
            RoleRules.GuestName =>
                "guest can't be assigned: it is what a person with no role is. Give them a real role instead, or none.",
            RoleRules.RetiredShoreContactName =>
                "shorecontact was renamed to lookout; use --role lookout.",
            _ => null,
        };

    public static bool TryNormaliseEmail(string? text, out string email)
    {
        email = string.Empty;
        string? trimmed = text?.Trim();
        if (
            string.IsNullOrEmpty(trimmed)
            || trimmed.Length > 254
            || !PlainAddress().IsMatch(trimmed)
        )
        {
            return false;
        }

        email = trimmed.ToLowerInvariant();
        return true;
    }

    public static bool TryParseRole(string? text, out string role)
    {
        role = string.Empty;
        string? match = RoleRules.SiteRoleNames.FirstOrDefault(name =>
            string.Equals(
                name,
                text?.Trim(),
                StringComparison.OrdinalIgnoreCase
            )
        );
        if (match is null)
        {
            return false;
        }

        role = match;
        return true;
    }

    // Code account: federated issuer "mail"; password account: an emailAddress
    // identity.
    public static IdentityKind Classify(DirectoryUser user)
    {
        ArgumentNullException.ThrowIfNull(user);

        IdentityKind[] priority =
        [
            IdentityKind.CodeAccount,
            IdentityKind.MicrosoftAccount,
            IdentityKind.Google,
            IdentityKind.PasswordAccount,
        ];
        HashSet<IdentityKind> kinds = user
            .Identities.Select(KindOf)
            .ToHashSet();
        return priority.FirstOrDefault(kinds.Contains);
    }

    public static string Describe(IdentityKind kind) =>
        kind switch
        {
            IdentityKind.CodeAccount => "code",
            IdentityKind.MicrosoftAccount => "microsoft",
            IdentityKind.Google => "google",
            IdentityKind.PasswordAccount => "password",
            _ => "other",
        };

    // Only code (`mail`) and password (`emailAddress`) identities carry the
    // address; Google's is a numeric id, Microsoft's is empty.
    public static string? EmailOf(DirectoryUser user)
    {
        ArgumentNullException.ThrowIfNull(user);

        string? address = user
            .Identities.Where(CarriesEmail)
            .Select(identity => identity.IssuerAssignedId)
            .FirstOrDefault(id => !string.IsNullOrEmpty(id));
        return address ?? user.Mail;
    }

    public static bool HasEmail(DirectoryUser user, string email) =>
        user.Identities.Any(identity =>
            CarriesEmail(identity) && IsSame(identity.IssuerAssignedId, email)
        ) || IsSame(user.Mail, email);

    private static bool CarriesEmail(DirectoryIdentity identity) =>
        KindOf(identity)
            is IdentityKind.CodeAccount
                or IdentityKind.PasswordAccount;

    // The UPN identity is a copy of the address in some shape; learn the shape
    // from one existing code account.
    public static bool TryDeriveUpnPattern(
        string sampleEmail,
        string sampleUpn,
        out string pattern
    )
    {
        pattern = string.Empty;
        int at = sampleEmail.LastIndexOf('@');
        if (at < 1 || at == sampleEmail.Length - 1)
        {
            return false;
        }

        string local = sampleEmail[..at];
        string domain = sampleEmail[(at + 1)..];
        // A bare local part under four letters would match inside the tenant's
        // own domain, so it is not trusted.
        foreach (
            (string? token, string? placeholder) in new[]
            {
                (sampleEmail, "{email}"),
                ($"{local}_{domain}", "{local}_{domain}"),
                (local, "{local}"),
            }
        )
        {
            int position = sampleUpn.IndexOf(
                token,
                StringComparison.OrdinalIgnoreCase
            );
            if (position < 0 || (placeholder == "{local}" && local.Length < 4))
            {
                continue;
            }

            string candidate =
                sampleUpn[..position]
                + placeholder
                + sampleUpn[(position + token.Length)..];
            if (
                string.Equals(
                    ApplyUpnPattern(candidate, sampleEmail, Guid.Empty),
                    sampleUpn,
                    StringComparison.OrdinalIgnoreCase
                )
            )
            {
                pattern = candidate;
                return true;
            }
        }

        return false;
    }

    // A real code account's UPN is an opaque GUID at the default domain; the
    // new one gets a fresh GUID, never the template's.
    public static bool TryDeriveGuidPattern(
        string sampleUpn,
        string defaultDomain,
        out string pattern
    )
    {
        pattern = string.Empty;
        int at = sampleUpn.LastIndexOf('@');
        if (
            at < 1
            || !string.Equals(
                sampleUpn[(at + 1)..],
                defaultDomain,
                StringComparison.OrdinalIgnoreCase
            )
            || !Guid.TryParseExact(sampleUpn[..at], "D", out _)
        )
        {
            return false;
        }

        pattern = "{guid}@" + defaultDomain;
        return true;
    }

    // Sign-in names (not emails) still show their shape only: the account name
    // itself is never printed. Shows a sign-in name's shape only: letters
    // become 'a', digits '9', the domain stays.
    public static string MaskUpnShape(string upn)
    {
        int at = upn.LastIndexOf('@');
        string local = at < 0 ? upn : upn[..at];
        string shape = new(
            local
                .Select(character =>
                    char.IsDigit(character) ? '9'
                    : char.IsLetter(character) ? 'a'
                    : character
                )
                .ToArray()
        );
        return at < 0 ? shape : shape + upn[at..];
    }

    public static string ApplyUpnPattern(
        string pattern,
        string email,
        Guid freshGuid
    )
    {
        int at = email.LastIndexOf('@');
        string local = email[..at];
        string domain = email[(at + 1)..];
        return pattern
            .Replace(
                "{guid}",
                freshGuid.ToString("D"),
                StringComparison.Ordinal
            )
            .Replace("{email}", email, StringComparison.Ordinal)
            .Replace(
                "{local}_{domain}",
                $"{local}_{domain}",
                StringComparison.Ordinal
            )
            .Replace("{local}", local, StringComparison.Ordinal);
    }

    private static IdentityKind KindOf(DirectoryIdentity identity)
    {
        if (
            string.Equals(
                identity.SignInType,
                "emailAddress",
                StringComparison.OrdinalIgnoreCase
            )
        )
        {
            return IdentityKind.PasswordAccount;
        }

        if (
            !string.Equals(
                identity.SignInType,
                "federated",
                StringComparison.OrdinalIgnoreCase
            )
        )
        {
            return IdentityKind.Other;
        }

        return identity.Issuer.ToLower(CultureInfo.InvariantCulture) switch
        {
            "mail" => IdentityKind.CodeAccount,
            "microsoftaccount" or "login.live.com" =>
                IdentityKind.MicrosoftAccount,
            "google.com" => IdentityKind.Google,
            _ => IdentityKind.Other,
        };
    }

    private static bool IsSame(string? left, string? right) =>
        left is not null
        && string.Equals(
            left.Trim(),
            right?.Trim(),
            StringComparison.OrdinalIgnoreCase
        );

    [GeneratedRegex(
        @"^[^@\s'""<>(),;:\\\[\]]+@[^@\s'""<>(),;:\\\[\]]+\.[^@\s'""<>(),;:\\\[\]]+$"
    )]
    private static partial Regex PlainAddress();
}
