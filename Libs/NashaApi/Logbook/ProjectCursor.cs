/*
 * Module Name
 *
 *      ProjectCursor.cs
 *
 * Reference
 *
 *      docs/architecture/logbook/logbook.md section 6
 *
 * Abstract
 *
 *      The opaque cursor GET projects hands out for "load more": a base64url
 *      JSON position, bound to the vessel and the section or view it was issued
 *      for. It names a place in a list, never authority: the vessel and the
 *      caller's role are checked on every request, and a forged position only
 *      moves the page.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Buffers.Text;
using System.Text.Json;
using NashaLib.Common;
using NashaLib.Logbook;

namespace NashaApi.Apis;

public static class ProjectCursor
{
    public const int MaxLength = 512;

    private const int MaxIdLength = 100;

    private sealed record Payload(
        string Vessel,
        string Scope,
        int Rank,
        long Ticks,
        string Id
    );

    public static string Encode(
        string vesselId,
        ProjectSection section,
        ProjectPosition position
    ) => Encode(vesselId, ScopeOf(section), position);

    public static string Encode(
        string vesselId,
        ProjectView view,
        ProjectPosition position
    ) => Encode(vesselId, ScopeOf(view), position);

    // Anything that isn't a cursor this API issued for this vessel and section
    // is a 400, never an exception.
    public static Result<ProjectPosition> Decode(
        string cursor,
        string vesselId,
        ProjectSection section
    ) => Decode(cursor, vesselId, ScopeOf(section));

    public static Result<ProjectPosition> Decode(
        string cursor,
        string vesselId,
        ProjectView view
    ) => Decode(cursor, vesselId, ScopeOf(view));

    // The prefix keeps a section's cursor from opening a view of the same name.
    private static string ScopeOf(ProjectSection section) =>
        $"section:{section}";

    private static string ScopeOf(ProjectView view) => $"view:{view}";

    private static string Encode(
        string vesselId,
        string scope,
        ProjectPosition position
    )
    {
        ArgumentNullException.ThrowIfNull(position);

        return Base64Url.EncodeToString(
            JsonSerializer.SerializeToUtf8Bytes(
                new Payload(
                    vesselId,
                    scope,
                    position.Rank,
                    position.At.UtcTicks,
                    position.Id
                )
            )
        );
    }

    private static Result<ProjectPosition> Decode(
        string cursor,
        string vesselId,
        string scope
    )
    {
        ArgumentNullException.ThrowIfNull(cursor);

        if (cursor.Length is 0 or > MaxLength || !Base64Url.IsValid(cursor))
        {
            return Invalid();
        }

        Payload? payload;
        try
        {
            payload = JsonSerializer.Deserialize<Payload>(
                Base64Url.DecodeFromChars(cursor)
            );
        }
        catch (Exception exception)
            when (exception
                    is JsonException
                        or FormatException
                        or NotSupportedException
            )
        {
            return Invalid();
        }

        if (
            payload is null
            || !string.Equals(
                payload.Vessel,
                vesselId,
                StringComparison.Ordinal
            )
            || !string.Equals(payload.Scope, scope, StringComparison.Ordinal)
            || payload.Rank is < 0 or > ProjectSections.MaxRank
            || payload.Ticks < DateTime.MinValue.Ticks
            || payload.Ticks > DateTime.MaxValue.Ticks
            || string.IsNullOrEmpty(payload.Id)
            || payload.Id.Length > MaxIdLength
        )
        {
            return Invalid();
        }

        return new ProjectPosition(
            payload.Rank,
            new DateTimeOffset(payload.Ticks, TimeSpan.Zero),
            payload.Id
        );
    }

    private static Error Invalid() =>
        Error.Validation(
            LogbookRoutes.CursorParameter,
            "The cursor isn't valid for this list. Reload the page."
        );
}
