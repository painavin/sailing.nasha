/*
 * Module Name
 *
 *      RoleGuard.cs
 *
 * Abstract
 *
 *      The role check every operation uses, on the server for every request. Roles are the Entra app
 *      roles Static Web Apps set at sign-in (decision #35), so a change takes effect at the next sign-in.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;

using NashaLib;
using NashaLib.Domain;

namespace NashaApi.Helpers;

public sealed class RoleGuard
{
    private static readonly IReadOnlySet<Role> _noRoles = new HashSet<Role>();

    public IReadOnlySet<Role> GetEffectiveRoles(NashaPrincipal principal)
    {
        ArgumentNullException.ThrowIfNull(principal);

        return principal.IsAuthenticated ? principal.Roles : _noRoles;
    }

    // Forbidden says why: not signed in, or signed in without the role.
    public Result<IReadOnlySet<Role>> RequireRole(NashaPrincipal principal, Role required)
    {
        ArgumentNullException.ThrowIfNull(principal);

        var effective = GetEffectiveRoles(principal);
        if (required == Role.Public)
        {
            return Result.Success(effective);
        }

        if (!principal.IsAuthenticated)
        {
            return Error.Forbidden("Sign in first.");
        }

        return RoleRules.Satisfies(effective, required)
            ? Result.Success(effective)
            : Error.Forbidden($"This needs the {required} role.");
    }
}
