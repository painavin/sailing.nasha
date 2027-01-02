/*
 * Module Name
 *
 *      OwnerEndApi.cs
 *
 * Reference
 *
 *      docs/architecture/tracking/gps-fix-processing.md section 5.3
 *      docs/architecture/common/security.md section 1
 *
 * Abstract
 *
 *      PUT /api/tracking/passages/{segmentId}/owner-end: the Owner ends the
 *      newest open Leg where it is (a run then makes the Laid up Stay), or
 *      takes the mark back (the Leg reopens and the Stay goes). Owner only,
 *      checked first on every call: anyone else signed in is told 404.
 *      Idempotent; audited (field name only).
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using NashaApi.Helpers;
using NashaLib.Common;
using NashaLib.Settings;
using NashaLib.Tracking;

namespace NashaApi.Apis;

public static class OwnerEndRoutes
{
    public const string SegmentIdParameter = "segmentId";

    public const string OwnerEnd = "tracking/passages/{segmentId}/owner-end";

    // One boolean: a request body above this is refused unread.
    [FixedLimit(
        FixedLimitArea.Requests,
        "Largest body the end-of-Leg call accepts",
        "bytes"
    )]
    public const int MaxRequestBytes = 256;

    // Real ids are about 40 characters; anything longer is not one.
    [FixedLimit(
        FixedLimitArea.Requests,
        "Longest segment id the end-of-Leg call accepts",
        "characters"
    )]
    public const int MaxSegmentIdLength = 128;
}

// Ended is nullable so a body without it is refused, never read as false.
public sealed record OwnerEndRequest(bool? Ended);

public sealed record OwnerEndResponse(bool Ended);

public sealed class OwnerEndApi(
    OwnerLegEnd legEnd,
    IPublicAnswerCache publicAnswer,
    IProcessRequests processRequests,
    IAuditLog auditLog,
    RunLock runLock,
    RoleGuard roleGuard,
    TimeProvider timeProvider
)
{
    // The role check every call starts with, so a host can run it before
    // reading a body. A signed-in caller below Owner is told 404, as on the
    // logbook routes; one who is not signed in is told 401.
    public Result<IReadOnlySet<Role>> CheckAccess(NashaPrincipal principal)
    {
        ArgumentNullException.ThrowIfNull(principal);

        Result<IReadOnlySet<Role>> access = roleGuard.RequireRole(
            principal,
            Role.Owner
        );
        return access.IsFailure && principal.IsAuthenticated
            ? Error.NotFound(OwnerLegEnd.NotFoundMessage)
            : access;
    }

    public async Task<Result<OwnerEndResponse>> SetAsync(
        NashaPrincipal principal,
        string? segmentId,
        OwnerEndRequest? request,
        CancellationToken cancellationToken
    )
    {
        Result<IReadOnlySet<Role>> access = CheckAccess(principal);
        if (access.IsFailure)
        {
            return access.Error;
        }

        if (request?.Ended is not { } ended)
        {
            return Error.Validation(
                "ended",
                "The request needs a JSON body such as {\"ended\": true}."
            );
        }

        if (
            string.IsNullOrWhiteSpace(segmentId)
            || segmentId.Length > OwnerEndRoutes.MaxSegmentIdLength
        )
        {
            return Error.NotFound(OwnerLegEnd.NotFoundMessage);
        }

        string actor = principal.User?.Value
            ?? throw new InvalidOperationException(
                "An end-of-Leg change reached the service without a signed-in actor."
            );

        // A run rewrites the segments, so the change takes the run lock for
        // its writes and its audit entry.
        Result<bool> set = await runLock.EditAsync(
            Vessels.Nasha,
            async lockedToken =>
            {
                Result<bool> changed = await legEnd.SetAsync(
                    Vessels.Nasha,
                    segmentId,
                    ended,
                    lockedToken
                );
                if (changed.IsFailure)
                {
                    return changed;
                }

                // Only a change the store accepted is audited; a repeat is
                // audited too (Owner only, rare). Field name only.
                await auditLog.AppendAsync(
                    new AuditEntry(
                        timeProvider.GetUtcNow(),
                        actor,
                        Vessels.Nasha,
                        AuditActions.TrackingLegEnd,
                        Segment.DocumentType,
                        $"{Segment.DocumentType}s:{Vessels.Nasha}",
                        [ended ? "ended" : "reopened"]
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

        if (set.Value)
        {
            publicAnswer.Clear();
        }

        // Also on a repeat: if the run failed to queue the first time, a retry
        // must still queue it.
        await processRequests.RequestPressAsync(
            Vessels.Nasha,
            new ProcessPress(actor),
            cancellationToken
        );
        return new OwnerEndResponse(ended);
    }
}
