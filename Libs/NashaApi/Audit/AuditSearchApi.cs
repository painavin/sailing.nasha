/*
 * Module Name
 *
 *      AuditSearchApi.cs
 *
 * Reference
 *
 *      docs/architecture/common/audit-search.md section 5
 *      docs/architecture/common/security.md section 1
 *
 * Abstract
 *
 *      GET /api/audit, Owner only: every other caller, signed in or not, gets
 *      a 404 as if the route did not exist, before anything is read. Newest
 *      first, filtered, one bounded page at a time with an opaque cursor. The
 *      read is not audited (the assistant's call is, as mcp.tool-call). It has
 *      no write and no reindex.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NashaApi.Helpers;
using NashaLib.Common;

namespace NashaApi.Apis;

public static class AuditRoutes
{
    // GET, Owner only; a 404 for every other caller.
    public const string Search = "audit";

    public const string FromParameter = "from";

    public const string ToParameter = "to";

    public const string ActionParameter = "action";

    public const string ActionPrefixParameter = "actionPrefix";

    public const string TargetTypeParameter = "targetType";

    public const string TargetIdParameter = "targetId";

    public const string ParentIdParameter = "parentId";

    public const string RelatedToParameter = "relatedTo";

    public const string ActorParameter = "actor";

    public const string PageSizeParameter = "pageSize";

    public const string CursorParameter = "cursor";
}

// Every value as the caller sent it; the API parses and checks them, so a bad
// one is a 400 with a message, whichever host took the request.
public sealed record AuditSearchRequest
{
    public string? From { get; init; }

    public string? To { get; init; }

    public string? Action { get; init; }

    public string? ActionPrefix { get; init; }

    public string? TargetType { get; init; }

    public string? TargetId { get; init; }

    public string? ParentId { get; init; }

    public string? RelatedTo { get; init; }

    public string? Actor { get; init; }

    public string? PageSize { get; init; }

    public string? Cursor { get; init; }
}

// The actor is an object id or a fixed label such as system; never an email.
// ParentId is the project of a note, task or attachment.
public sealed record AuditEntryResponse(
    string EntryId,
    DateTimeOffset At,
    string Actor,
    string Action,
    string TargetType,
    string TargetId,
    string? ParentId,
    IReadOnlyList<string> ChangedFields
);

public sealed record AuditSearchResponse(
    IReadOnlyList<AuditEntryResponse> Entries,
    string? NextCursor
);

public sealed class AuditSearchApi(IAuditSearch search, RoleGuard roleGuard)
{
    // A 404, never a 403: a caller without the role learns nothing.
    public Result CheckAccess(NashaPrincipal principal)
    {
        ArgumentNullException.ThrowIfNull(principal);

        return roleGuard.RequireRole(principal, Role.Owner).IsSuccess
            ? Result.Success()
            : Error.NotFound("Not found.");
    }

    public async Task<Result<AuditSearchResponse>> SearchAsync(
        NashaPrincipal principal,
        AuditSearchRequest request,
        CancellationToken cancellationToken
    )
    {
        Result access = CheckAccess(principal);
        if (access.IsFailure)
        {
            return access.Error;
        }

        ArgumentNullException.ThrowIfNull(request);

        Result<AuditQuery> query = ToQuery(request);
        if (query.IsFailure)
        {
            return query.Error;
        }

        Result<AuditPage> page = await search.SearchAsync(
            query.Value,
            cancellationToken
        );
        if (page.IsFailure)
        {
            return page.Error;
        }

        return new AuditSearchResponse(
            page.Value.Records.Select(ToResponse).ToList(),
            page.Value.NextCursor
        );
    }

    private static AuditEntryResponse ToResponse(AuditRecord record) =>
        new(
            record.EntryId,
            record.Entry.At,
            record.Entry.Actor,
            record.Entry.Action,
            record.Entry.TargetType,
            record.Entry.TargetId,
            record.Entry.ParentId,
            record.Entry.ChangedFields
        );

    private static Result<AuditQuery> ToQuery(AuditSearchRequest request)
    {
        Result<DateTimeOffset?> from = ParseTime(
            AuditRoutes.FromParameter,
            request.From
        );
        if (from.IsFailure)
        {
            return from.Error;
        }

        Result<DateTimeOffset?> to = ParseTime(
            AuditRoutes.ToParameter,
            request.To
        );
        if (to.IsFailure)
        {
            return to.Error;
        }

        int pageSize = AuditLimits.DefaultSearchPageSize;
        if (
            !string.IsNullOrEmpty(request.PageSize)
            && !int.TryParse(
                request.PageSize,
                NumberStyles.None,
                CultureInfo.InvariantCulture,
                out pageSize
            )
        )
        {
            return Error.Validation(
                AuditRoutes.PageSizeParameter,
                "The page size must be a whole number."
            );
        }

        AuditQuery query = new(Vessels.Nasha)
        {
            From = from.Value,
            To = to.Value,
            Action = Blank(request.Action),
            ActionPrefix = Blank(request.ActionPrefix),
            TargetType = Blank(request.TargetType),
            TargetId = Blank(request.TargetId),
            ParentId = Blank(request.ParentId),
            RelatedTo = Blank(request.RelatedTo),
            Actor = Blank(request.Actor),
            PageSize = pageSize,
            Cursor = Blank(request.Cursor),
        };
        Result valid = query.Validate();
        return valid.IsSuccess ? query : valid.Error;
    }

    // An empty query value means it was not given.
    private static string? Blank(string? value) =>
        string.IsNullOrEmpty(value) ? null : value;

    // ISO 8601; a time with no offset is UTC.
    private static Result<DateTimeOffset?> ParseTime(string name, string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return (DateTimeOffset?)null;
        }

        return DateTimeOffset.TryParse(
            text,
            CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal,
            out DateTimeOffset parsed
        )
            ? parsed.ToUniversalTime()
            : Error.Validation(
                name,
                $"{name} must be an ISO 8601 date and time, for example 2026-12-31T08:00:00Z."
            );
    }
}
