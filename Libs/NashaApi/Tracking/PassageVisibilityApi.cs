/*
 * Module Name
 *
 *      PassageVisibilityApi.cs
 *
 * Reference
 *
 *      docs/architecture/tracking/gps-fix-privacy.md section 9
 *      docs/architecture/common/security.md section 1
 *
 * Abstract
 *
 *      PUT /api/tracking/passages/{segmentId}/visibility: the Owner hides one
 *      passage (a Leg) or one Stay from the public or shows it again by setting
 *      the flag on the stored Leg or Stay (each has its own). Owner only,
 *      checked first on every call. Idempotent; audited (field names only). The
 *      public answer is computed at request time, so a hide shows within the
 *      cache windows.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NashaApi.Helpers;
using NashaLib.Common;
using NashaLib.Settings;
using NashaLib.Tracking;

namespace NashaApi.Apis;

public static class PassageVisibilityRoutes
{
    public const string SegmentIdParameter = "segmentId";

    public const string Visibility = "tracking/passages/{segmentId}/visibility";

    // One boolean: a request body above this is refused unread.
    [FixedLimit(
        FixedLimitArea.Requests,
        "Largest body the passage visibility call accepts",
        "bytes"
    )]
    public const int MaxRequestBytes = 256;

    // Real ids are about 40 characters; anything longer is not one.
    [FixedLimit(
        FixedLimitArea.Requests,
        "Longest segment id the passage visibility call accepts",
        "characters"
    )]
    public const int MaxSegmentIdLength = 128;
}

// Visible is nullable so a body without it is refused, never read as false
// (which would hide the passage).
public sealed record PassageVisibilityRequest(bool? Visible);

public sealed record PassageVisibilityResponse(bool Visible);

public sealed class PassageVisibilityApi(
    ISegmentStore segmentStore,
    IPublicAnswerCache publicAnswer,
    IAuditLog auditLog,
    RunLock runLock,
    RoleGuard roleGuard,
    TimeProvider timeProvider
)
{
    public const string NotFoundMessage = "There is no such passage.";

    // The role check every call starts with, so a host can run it before
    // reading a body.
    public Result<IReadOnlySet<Role>> CheckAccess(NashaPrincipal principal)
    {
        ArgumentNullException.ThrowIfNull(principal);

        return roleGuard.RequireRole(principal, Role.Owner);
    }

    public async Task<Result<PassageVisibilityResponse>> SetAsync(
        NashaPrincipal principal,
        string? segmentId,
        PassageVisibilityRequest? request,
        CancellationToken cancellationToken
    )
    {
        Result<IReadOnlySet<Role>> access = CheckAccess(principal);
        if (access.IsFailure)
        {
            return access.Error;
        }

        if (request?.Visible is not { } visible)
        {
            return Error.Validation(
                "visible",
                "The request needs a JSON body such as {\"visible\": false}."
            );
        }

        if (
            string.IsNullOrWhiteSpace(segmentId)
            || segmentId.Length > PassageVisibilityRoutes.MaxSegmentIdLength
        )
        {
            return Error.NotFound(NotFoundMessage);
        }

        string actor = principal.User?.Value
            ?? throw new InvalidOperationException(
                "A passage visibility change reached the service without a signed-in actor."
            );

        // A run rewrites the segments, so the change takes the run lock for
        // its write and its audit entry.
        Result<bool> set = await runLock.EditAsync(
            Vessels.Nasha,
            async lockedToken =>
            {
                Result<bool> changed = await segmentStore.SetPublicVisibleAsync(
                    Vessels.Nasha,
                    segmentId,
                    visible,
                    lockedToken
                );
                if (changed.IsFailure)
                {
                    return changed;
                }

                // Only a change the store accepted is audited; a repeat is
                // audited too (Owner only, rare). Field names only.
                await auditLog.AppendAsync(
                    new AuditEntry(
                        timeProvider.GetUtcNow(),
                        actor,
                        Vessels.Nasha,
                        AuditActions.TrackingPassageVisibility,
                        Segment.DocumentType,
                        $"{Segment.DocumentType}s:{Vessels.Nasha}",
                        [visible ? "shown" : "hidden"]
                    ),
                    lockedToken
                );
                return changed;
            },
            cancellationToken
        );
        if (set.IsFailure)
        {
            return set.Error;
        }

        // The public answer is computed from the stored Legs, so there is no
        // run to wait for; this host drops its kept answer at once.
        publicAnswer.Clear();
        return new PassageVisibilityResponse(visible);
    }
}
