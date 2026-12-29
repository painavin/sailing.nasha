/*
 * Module Name
 *
 *      McpScopes.cs
 *
 * Reference
 *
 *      docs/architecture/common/mcp-connector.md section 4
 *
 * Abstract
 *
 *      The delegated scope of the MCP server registration, and reading the
 *      caller's claims (`scp`, `oid`, `roles`).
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

public static class McpScopes
{
    // The only scope the registration defines; the roles do the gating.
    public const string Access = "mcp.access";

    // `scp` is one space-separated claim; an unauthenticated caller has none.
    public static IReadOnlyList<string> Of(ClaimsPrincipal? user)
    {
        if (user?.Identity?.IsAuthenticated != true)
        {
            return [];
        }

        return user.FindAll("scp")
            .SelectMany(claim =>
                claim.Value.Split(' ', StringSplitOptions.RemoveEmptyEntries)
            )
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal)
            .ToList();
    }

    // The caller's object id: the only stable key, as tokens carry no email.
    public static string? ObjectId(ClaimsPrincipal? user) =>
        user?.FindFirst("oid")?.Value;

    // The site roles on the token (`roles` claims), sorted; any other value
    // is ignored.
    public static IReadOnlyList<string> Roles(ClaimsPrincipal? user) =>
        user?.Identity?.IsAuthenticated != true
            ? []
            : user.FindAll("roles")
                .Select(claim => claim.Value)
                .Where(name => RoleRules.TryParseSiteRoleName(name, out _))
                .Distinct(StringComparer.Ordinal)
                .Order(StringComparer.Ordinal)
                .ToList();
}
