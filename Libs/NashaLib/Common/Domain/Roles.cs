/*
 * Module Name
 *
 *      Roles.cs
 *
 * Reference
 *
 *      docs/architecture/people/people.md section 5
 *      docs/architecture/common/security.md section 1
 *
 * Abstract
 *
 *      The site's roles (people section 5-A4, people section 5) and how they
 *      include each other. Roles are Entra app roles on svnasha-web, so this
 *      only names them; who has which role lives in Entra. Guest is the
 *      exception: the effective role of anyone signed in with no app role.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;

namespace NashaLib.Common;

// Public is zero: no role, or default(Role), means the least access. It is
// never an app role.
public enum Role
{
    Public = 0,
    Crew = 1,
    Lookout = 2,
    Editor = 3,
    Owner = 4,

    // Signed in, no app role: the same rights as Public, never assigned and
    // never an Entra app role.
    Guest = 5,
}

public static class RoleRules
{
    // The app role values on svnasha-web, which are also the names
    // staticwebapp.config.json uses in allowedRoles.
    private static readonly Dictionary<string, Role> _bySiteName = new(
        StringComparer.Ordinal
    )
    {
        ["crew"] = Role.Crew,
        ["lookout"] = Role.Lookout,
        ["editor"] = Role.Editor,
        ["owner"] = Role.Owner,
    };

    public static IReadOnlyCollection<string> SiteRoleNames => _bySiteName.Keys;

    public const string GuestName = "guest";

    // The one place the retired name lives, so the users verbs can say it was
    // renamed.
    public const string RetiredShoreContactName = "shorecontact";

    // Owner includes Editor; Editor includes Crew and Lookout. Crew and Lookout
    // don't include each other.
    public static bool Satisfies(IReadOnlySet<Role> effective, Role required)
    {
        ArgumentNullException.ThrowIfNull(effective);

        return required switch
        {
            Role.Public => true,
            Role.Crew => effective.Contains(Role.Crew)
                || effective.Contains(Role.Editor)
                || effective.Contains(Role.Owner),
            Role.Lookout => effective.Contains(Role.Lookout)
                || effective.Contains(Role.Editor)
                || effective.Contains(Role.Owner),
            Role.Editor => effective.Contains(Role.Editor)
                || effective.Contains(Role.Owner),
            Role.Owner => effective.Contains(Role.Owner),
            _ => false,
        };
    }

    public static string ToSiteRoleName(Role role) =>
        role == Role.Public
            ? throw new ArgumentOutOfRangeException(
                nameof(role),
                "Public is not an app role."
            )
            : role.ToString().ToLowerInvariant();

    // The roles that are Entra app roles: everything but Public and Guest.
    public static bool IsAppRole(Role role) =>
        role is not (Role.Public or Role.Guest);

    // Exact and case-sensitive, like Entra's role values: "Owner", " owner" or
    // "4" are not roles. "guest" is not one either.
    public static bool TryParseSiteRoleName(string? text, out Role role)
    {
        role = Role.Public;
        return text is not null && _bySiteName.TryGetValue(text, out role);
    }
}
