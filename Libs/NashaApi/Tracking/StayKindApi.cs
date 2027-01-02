/*
 * Module Name
 *
 *      StayKindApi.cs
 *
 * Reference
 *
 *      docs/architecture/tracking/gps-fix-privacy.md section 5
 *      docs/architecture/common/security.md section 1
 *
 * Abstract
 *
 *      PUT /api/tracking/stays/{segmentId}/kind: the Owner sets
 *      the kind of one Stay (Anchor, Mooring or Marina) and the source becomes
 *      Owner. Owner only, checked first on every call. Idempotent; audited
 *      (field name only). A change drops the kept public answer and asks for a
 *      processing run, whose second step recounts the night counters.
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

public sealed class StayKindApi(
    ISegmentStore segmentStore,
    IPublicAnswerCache publicAnswer,
    IProcessRequests processRequests,
    IAuditLog auditLog,
    RunLock runLock,
    RoleGuard roleGuard,
    TimeProvider timeProvider
)
{
    public const string NotFoundMessage = "There is no such stay.";

    // The role check every call starts with, so a host can run it before
    // reading a body.
    public Result<IReadOnlySet<Role>> CheckAccess(NashaPrincipal principal)
    {
        ArgumentNullException.ThrowIfNull(principal);

        return roleGuard.RequireRole(principal, Role.Owner);
    }

    public async Task<Result<StayKindResponse>> SetAsync(
        NashaPrincipal principal,
        string? segmentId,
        StayKindRequest? request,
        CancellationToken cancellationToken
    )
    {
        Result<IReadOnlySet<Role>> access = CheckAccess(principal);
        if (access.IsFailure)
        {
            return access.Error;
        }

        if (request?.Kind is not { } kind || !Enum.IsDefined(kind))
        {
            return Error.Validation(
                "kind",
                "The request needs a JSON body such as {\"kind\": \"Anchor\"}; the kind is Anchor, Mooring or Marina."
            );
        }

        if (
            string.IsNullOrWhiteSpace(segmentId)
            || segmentId.Length > StayKindRoutes.MaxSegmentIdLength
        )
        {
            return Error.NotFound(NotFoundMessage);
        }

        string actor = principal.User?.Value
            ?? throw new InvalidOperationException(
                "A stay kind change reached the service without a signed-in actor."
            );

        // A run rewrites the segments, so the change takes the run lock for
        // its write and its audit entry.
        Result<bool> set = await runLock.EditAsync(
            Vessels.Nasha,
            async lockedToken =>
            {
                Result<bool> changed = await segmentStore.SetStayKindAsync(
                    Vessels.Nasha,
                    segmentId,
                    kind,
                    lockedToken
                );
                if (changed.IsFailure)
                {
                    return changed;
                }

                // Only a change the store accepted is audited.
                // Field name only: no id, no time, no value.
                await auditLog.AppendAsync(
                    new AuditEntry(
                        timeProvider.GetUtcNow(),
                        actor,
                        Vessels.Nasha,
                        AuditActions.TrackingStayKind,
                        Segment.DocumentType,
                        $"{Segment.DocumentType}s:{Vessels.Nasha}",
                        ["kind"]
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
            // The kind is public (it rides on the public Stays) and the night
            // counters count by kind: both follow the change.
            publicAnswer.Clear();
        }

        // Also when the kind was already set: if the recount failed to queue
        // the first time, a retry must still queue it (the request is
        // idempotent).
        await processRequests.RequestPressAsync(
            Vessels.Nasha,
            new ProcessPress(actor),
            cancellationToken
        );
        return new StayKindResponse(kind, ValueSource.Owner);
    }
}
