/*
 * Module Name
 *
 *      Roles.cs
 *
 * Abstract
 *
 *      The site's roles (A1-A4, A8) and how they include each other. Roles are Entra app roles on
 *      svnasha-web (decision #35), so this only names them; who has which role lives in Entra.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;

namespace NashaLib.Domain;

// Public is zero: no role, or default(Role), means the least access (A1). It is never an app role.
public enum Role
{
    Public = 0,
    Crew = 1,
    ShoreContact = 2,
    Editor = 3,
    Owner = 4,
}

public static class RoleRules
{
    // The app role values on svnasha-web, which are also the names staticwebapp.config.json uses in allowedRoles.
    private static readonly Dictionary<string, Role> _bySiteName = new(StringComparer.Ordinal)
    {
        ["crew"] = Role.Crew,
        ["shorecontact"] = Role.ShoreContact,
        ["editor"] = Role.Editor,
        ["owner"] = Role.Owner,
    };

    public static IReadOnlyCollection<string> SiteRoleNames => _bySiteName.Keys;

    // Owner includes Editor; Editor includes Crew and ShoreContact. Crew and ShoreContact don't include each other (A8).
    public static bool Satisfies(IReadOnlySet<Role> effective, Role required)
    {
        ArgumentNullException.ThrowIfNull(effective);

        return required switch
        {
            Role.Public => true,
            Role.Crew => effective.Contains(Role.Crew) || effective.Contains(Role.Editor) || effective.Contains(Role.Owner),
            Role.ShoreContact => effective.Contains(Role.ShoreContact) || effective.Contains(Role.Editor) || effective.Contains(Role.Owner),
            Role.Editor => effective.Contains(Role.Editor) || effective.Contains(Role.Owner),
            Role.Owner => effective.Contains(Role.Owner),
            _ => false,
        };
    }

    public static string ToSiteRoleName(Role role) =>
        role == Role.Public ? throw new ArgumentOutOfRangeException(nameof(role), "Public is not an app role.") : role.ToString().ToLowerInvariant();

    // Exact and case-sensitive, like Entra's role values: "Owner", " owner" or "4" are not roles.
    public static bool TryParseSiteRoleName(string? text, out Role role)
    {
        role = Role.Public;
        return text is not null && _bySiteName.TryGetValue(text, out role);
    }
}
