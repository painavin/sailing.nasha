/*
 * Module Name
 *
 *      McpPrincipal.cs
 *
 * Reference
 *
 *      docs/architecture/common/mcp-tools.md section 3
 *
 * Abstract
 *
 *      The NashaPrincipal the API classes take, built from the validated token: the object id and the site roles. Guest alone when there are none, as the site does.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using NashaApi.Helpers;
using NashaLib.Common;

namespace NashaApi.Mcp;

public static class McpPrincipal
{
    // A token with no valid oid is refused, never treated as anonymous.
    public static Result<NashaPrincipal> From(McpCaller caller)
    {
        ArgumentNullException.ThrowIfNull(caller);

        if (!IdentityKey.TryParse(caller.ObjectId, out IdentityKey? user))
        {
            return Error.Forbidden("The sign-in has no valid object id.");
        }

        return new NashaPrincipal
        {
            User = user,
            IdentityProvider = SignInProviders.Entra,
            Roles =
                caller.Roles.Count == 0
                    ? new HashSet<Role> { Role.Guest }
                    : new HashSet<Role>(caller.Roles),
        };
    }
}
