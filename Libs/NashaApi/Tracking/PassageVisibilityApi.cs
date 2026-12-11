/*
 * Module Name
 *
 *      PassageVisibilityApi.cs
 *
 * Abstract
 *
 *      PUT /api/tracking/passages/{segmentId}/visibility (S5): the Owner hides one passage (a Leg) from the public or shows it
 *      again. Owner only, checked first on every call. Idempotent; a real change is audited (field names only) and asks for a
 *      processing run, so the public record is rebuilt. Until then the stamp keeps the old record from being served.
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
    [FixedLimit(FixedLimitArea.Requests, "Largest body the passage visibility call accepts", "bytes")]
    public const int MaxRequestBytes = 256;

    // Real ids are about 40 characters; anything longer is not one.
    [FixedLimit(FixedLimitArea.Requests, "Longest segment id the passage visibility call accepts", "characters")]
    public const int MaxSegmentIdLength = 128;
}

// Visible is nullable so a body without it is refused, never read as false (which would hide the passage).
public sealed record PassageVisibilityRequest(bool? Visible);

public sealed record PassageVisibilityResponse(bool Visible);

public sealed class PassageVisibilityApi(
    ISegmentStore segmentStore,
    IPassageVisibilityStore store,
    IProcessRequests processRequests,
    IAuditLog auditLog,
    RoleGuard roleGuard,
    TimeProvider timeProvider)
{
    public const string NotFoundMessage = "There is no such passage.";

    // The role check every call starts with, so a host can run it before reading a body.
    public Result<IReadOnlySet<Role>> CheckAccess(NashaPrincipal principal)
    {
        ArgumentNullException.ThrowIfNull(principal);

        return roleGuard.RequireRole(principal, Role.Owner);
    }

    public async Task<Result<PassageVisibilityResponse>> SetAsync(
        NashaPrincipal principal, string? segmentId, PassageVisibilityRequest? request, CancellationToken cancellationToken)
    {
        Result<IReadOnlySet<Role>> access = CheckAccess(principal);
        if (access.IsFailure)
        {
            return access.Error;
        }

        if (request?.Visible is not { } visible)
        {
            return Error.Validation("visible", "The request needs a JSON body such as {\"visible\": false}.");
        }

        if (string.IsNullOrWhiteSpace(segmentId) || segmentId.Length > PassageVisibilityRoutes.MaxSegmentIdLength)
        {
            return Error.NotFound(NotFoundMessage);
        }

        Result<IReadOnlyList<Segment>> listed = await segmentStore.ListAsync(Vessels.Nasha, new SegmentRange(), cancellationToken);
        if (listed.IsFailure)
        {
            return listed.Error;
        }

        Result<IReadOnlyList<HiddenPassage>> hidden = await store.ListAsync(Vessels.Nasha, cancellationToken);
        if (hidden.IsFailure)
        {
            return hidden.Error;
        }

        // A Leg is a passage; a Stay or an unknown id is not. An id that is only a kept hidden entry may still be shown again.
        Segment? leg = listed.Value.FirstOrDefault(segment => segment.Kind == SegmentKind.Leg && segment.Id == segmentId);
        HiddenPassage? kept = hidden.Value.FirstOrDefault(entry => entry.SegmentId == segmentId);
        HiddenPassage? passage = leg is not null ? new HiddenPassage(leg.Id, leg.Start, leg.End) : visible ? kept : null;
        if (passage is null)
        {
            return Error.NotFound(NotFoundMessage);
        }

        PassageVisibilityChange change = new(passage, visible);
        IReadOnlyList<HiddenPassage>? next = HiddenPassages.Apply(hidden.Value, change);
        if (next is not null)
        {
            if (!visible && next.Count > HiddenPassages.MaxHidden)
            {
                return Error.Validation("visible", "Too many passages are hidden already; show one again before hiding another.");
            }

            // X4: the entry is written first, so a change is never unaudited. Field names only: no id and no time.
            string actor = principal.User?.Value ?? throw new InvalidOperationException("A passage visibility change reached the service without a signed-in actor.");
            await auditLog.AppendAsync(
                new AuditEntry(timeProvider.GetUtcNow(), actor, Vessels.Nasha, AuditActions.TrackingPassageVisibility, PassageVisibility.DocumentType, PassageVisibility.IdOf(Vessels.Nasha), [visible ? "shown" : "hidden"]),
                cancellationToken);
            Result<bool> applied = await store.ApplyAsync(Vessels.Nasha, change, cancellationToken);
            if (applied.IsFailure)
            {
                return applied.Error;
            }
        }

        // Asked on every call, a repeat included: an earlier call may have saved the change and then failed to queue the run.
        await processRequests.RequestAsync(Vessels.Nasha, cancellationToken);
        return new PassageVisibilityResponse(visible);
    }
}
