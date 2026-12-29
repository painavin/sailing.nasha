/*
 * Module Name
 *
 *      McpCaller.cs
 *
 * Reference
 *
 *      docs/architecture/common/mcp-connector.md section 7
 *
 * Abstract
 *
 *      Who is calling a tool, read from the validated token: the object id,
 *      the site roles (none means Public) and the scopes. No email, no
 *      tenant.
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
using NashaLib.Common;

namespace NashaApi.Mcp;

public sealed record McpCaller(
    string ObjectId,
    IReadOnlySet<Role> Roles,
    IReadOnlyList<string> Scopes
)
{
    public static McpCaller From(ClaimsPrincipal? user)
    {
        HashSet<Role> roles = [];
        foreach (string name in McpScopes.Roles(user))
        {
            if (RoleRules.TryParseSiteRoleName(name, out Role role))
            {
                roles.Add(role);
            }
        }

        return new McpCaller(
            McpScopes.ObjectId(user) ?? "unknown",
            roles,
            McpScopes.Of(user)
        );
    }

    // The role names a caller holds; "Public" when none.
    public IReadOnlyList<string> RoleNames =>
        Roles.Count == 0
            ? ["Public"]
            : Roles
                .OrderBy(RoleRules.LevelOf)
                .Select(RoleRules.ToSiteRoleName)
                .ToList();

    public bool MayUse(Role minimum) => RoleRules.Satisfies(Roles, minimum);
}
