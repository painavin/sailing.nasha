/*
 * Module Name
 *
 *      VisitPaths.cs
 *
 * Reference
 *
 *      docs/architecture/common/visit-telemetry.md section 5
 *      docs/architecture/common/visit-telemetry.md section 7
 *
 * Abstract
 *
 *      The pages a visit may name. Anything else is folded into one
 *      "(other)" path, so an anonymous caller cannot add rows to the
 *      permanent totals. A new page in Webs/NashaSite/src/pages is added
 *      to Pages below (the site dist-test fails until it is).
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Frozen;
using System.Collections.Generic;

namespace NashaLib.Common.Visits;

public static class VisitPaths
{
    public const string Other = "(other)";

    // Every built page, as it is served: a slash at the end. Views that
    // carry an id use a query string (stripped), so no pattern is needed.
    public static IReadOnlyList<string> Pages { get; } =
    [
        "/",
        "/account/",
        "/admin/",
        "/alerts/subscribed/",
        "/journal/",
        "/journal/edit/",
        "/journal/post/",
        "/locker/",
        "/locker/guide/",
        "/logbook/",
        "/logbook/inventory/",
        "/logbook/project/",
        "/our-story/",
        "/privacy/",
        "/stats/",
        "/the-boat/",
        "/where-we-are/",
    ];

    private static readonly FrozenSet<string> _known = Pages.ToFrozenSet(
        StringComparer.Ordinal
    );

    // A page keeps its own path (a missing end slash is added); anything
    // else, including a null, is "(other)". Exact and case-sensitive.
    public static string Classify(string? path)
    {
        if (string.IsNullOrEmpty(path))
        {
            return Other;
        }

        string slashed = path.EndsWith('/') ? path : path + "/";
        return _known.TryGetValue(slashed, out string? page) ? page : Other;
    }
}
