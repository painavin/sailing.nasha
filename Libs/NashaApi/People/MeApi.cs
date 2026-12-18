/*
 * Module Name
 *
 *      MeApi.cs
 *
 * Abstract
 *
 *      GET /api/me: the caller's id and roles as NashaApi sees them, for the
 *      account page.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.Linq;
using NashaApi.Helpers;
using NashaLib.Common;

namespace NashaApi.Apis;

// {"signedIn","id","roles"}. Id is the caller's own object id, shown on
// /account so the Owner can find them in Entra. No name or email: the browser
// already has those from /.auth/me.
public sealed record MeResponse(
    bool SignedIn,
    string? Id,
    IReadOnlyList<string> Roles
);

public sealed class MeApi(RoleGuard roleGuard)
{
    public const string Route = "me";

    public MeResponse Get(NashaPrincipal principal)
    {
        ArgumentNullException.ThrowIfNull(principal);

        IReadOnlySet<Role> roles = roleGuard.GetEffectiveRoles(principal);
        return new MeResponse(
            principal.IsAuthenticated,
            principal.User?.Value,
            roles.Order().Select(RoleRules.ToSiteRoleName).ToList()
        );
    }
}
