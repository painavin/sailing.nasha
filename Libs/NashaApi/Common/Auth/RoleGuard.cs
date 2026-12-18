/*
 * Module Name
 *
 *      RoleGuard.cs
 *
 * Reference
 *
 *      docs/architecture/people/people.md section 5
 *      docs/architecture/tracking/gps-fix-serving.md section 2
 *
 * Abstract
 *
 *      The role check every operation uses, on the server for every request.
 *      Roles are the Entra app roles Static Web Apps set at sign-in, so a
 *      change takes effect at the next sign-in.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using NashaLib.Common;

namespace NashaApi.Helpers;

public sealed class RoleGuard
{
    private static readonly IReadOnlySet<Role> _noRoles = new HashSet<Role>();

    public IReadOnlySet<Role> GetEffectiveRoles(NashaPrincipal principal)
    {
        ArgumentNullException.ThrowIfNull(principal);

        return principal.IsAuthenticated ? principal.Roles : _noRoles;
    }

    // The exact position: Crew and Lookout see it, and so do Editor and Owner
    // (who include both). Guest and anonymous callers are refused. Privacy
    // zones apply to the public only, so this is the true position.
    public Result<IReadOnlySet<Role>> RequireLocationAccess(
        NashaPrincipal principal
    )
    {
        ArgumentNullException.ThrowIfNull(principal);

        Result<IReadOnlySet<Role>> crew = RequireRole(principal, Role.Crew);
        if (crew.IsSuccess)
        {
            return crew;
        }

        Result<IReadOnlySet<Role>> lookout = RequireRole(
            principal,
            Role.Lookout
        );
        return lookout.IsSuccess ? lookout : crew;
    }

    // Forbidden says why: not signed in, or signed in without the role.
    public Result<IReadOnlySet<Role>> RequireRole(
        NashaPrincipal principal,
        Role required
    )
    {
        ArgumentNullException.ThrowIfNull(principal);

        IReadOnlySet<Role> effective = GetEffectiveRoles(principal);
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
