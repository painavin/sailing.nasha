/*
 * Module Name
 *
 *      CliActor.cs
 *
 * Reference
 *
 *      docs/architecture/common/security.md section 1
 *
 * Abstract
 *
 *      The person named in the audit entry and the run record of an applied
 *      hand run.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using NashaLib.Common;

namespace NashaLib.Tracking;

internal static class CliActor
{
    public const string LocalPrefix = "local:";

    public const string OwnerPrefix = "owner:";

    // Prod is the owner id the sign-in check just verified; Local is the
    // machine's user. Never a placeholder.
    public static Result<string> For(
        NashaEnvironment environment,
        ProductionGuard guard
    )
    {
        ArgumentNullException.ThrowIfNull(guard);

        if (environment != NashaEnvironment.Prod)
        {
            return $"{LocalPrefix}{Environment.UserName}";
        }

        return string.IsNullOrEmpty(guard.VerifiedObjectId)
            ? Error.Forbidden(
                "The owner sign-in was not verified, so the audit entry has no one to name; nothing was written."
            )
            : $"{OwnerPrefix}{guard.VerifiedObjectId}";
    }
}
