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

    // The order, lowest first: Public (anonymous or Guest), Crew, Lookout,
    // Editor, Owner. Each includes everything the ones before it can do.
    public static int LevelOf(Role role) =>
        role switch
        {
            Role.Public or Role.Guest => 0,
            Role.Crew => 1,
            Role.Lookout => 2,
            Role.Editor => 3,
            Role.Owner => 4,
            _ => -1,
        };

    // The highest level any of the roles reaches; no roles is Public.
    public static int HighestLevelOf(IReadOnlySet<Role> effective)
    {
        ArgumentNullException.ThrowIfNull(effective);

        int highest = 0;
        foreach (Role role in effective)
        {
            highest = Math.Max(highest, LevelOf(role));
        }

        return highest;
    }

    // True when the caller's highest level is at or above the required one.
    // Guest or an undefined value as the requirement is never met.
    public static bool Satisfies(IReadOnlySet<Role> effective, Role required)
    {
        ArgumentNullException.ThrowIfNull(effective);

        if (required == Role.Public)
        {
            return true;
        }

        return required != Role.Guest
            && LevelOf(required) > 0
            && HighestLevelOf(effective) >= LevelOf(required);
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
