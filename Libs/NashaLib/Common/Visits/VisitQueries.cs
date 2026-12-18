/*
 * Module Name
 *
 *      VisitQueries.cs
 *
 * Reference
 *
 *      docs/architecture/common/visit-telemetry.md section 5
 *      docs/architecture/common/visit-telemetry.md section 7
 *
 * Abstract
 *
 *      The Kusto queries over the AppEvents table of the workspace behind
 *      Application Insights: a visit is a "Visit" event joined to its
 *      "VisitLeave" event by the page's random id, the only use of that id.
 *      Only instants and numbers are put into the text, never anything a
 *      visitor sent.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Globalization;

namespace NashaLib.Common.Visits;

public static class VisitEventNames
{
    public const string Open = "Visit";

    public const string Leave = "VisitLeave";

    public const string PathProperty = "path";

    public const string IsBotProperty = "isBot";

    public const string VisitIdProperty = "visitId";

    public const string VisibleMsMetric = "visibleMs";

    // The Functions host's own request telemetry for the beacon route
    // (the function PostVisit): its city, region and country come from the
    // visitor's address, which Application Insights masks after the lookup.
    public const string BeaconRequestName = "PostVisit";
}

public static class VisitQueries
{
    public const int TopCount = 10;

    // A leave can arrive after the page's day ends, so leaves are read a day
    // past the end of the visits.
    private const int LeaveSlackDays = 1;

    // One row per visit: t, path, isBot, city, region, country, ms (0 when
    // the page never reported a leave).
    public static string Visits(DateTimeOffset from, DateTimeOffset to) => $"""
        let visitFrom = {Literal(from)};
        let visitTo = {Literal(to)};
        let leaves = AppEvents
            | where TimeGenerated >= visitFrom
            | where TimeGenerated < visitTo + {LeaveSlackDays}d
            | where Name == "{VisitEventNames.Leave}"
            | summarize ms = max(todouble(
                Measurements["{VisitEventNames.VisibleMsMetric}"]))
                by visitId = tostring(
                    Properties["{VisitEventNames.VisitIdProperty}"]);
        let places = AppRequests
            | where TimeGenerated >= visitFrom - 1h
            | where TimeGenerated < visitTo + 1h
            | where Name == "{VisitEventNames.BeaconRequestName}"
            | summarize city = max(ClientCity),
                region = max(ClientStateOrProvince),
                country = max(ClientCountryOrRegion)
                by OperationId;
        let visits = AppEvents
            | where TimeGenerated >= visitFrom and TimeGenerated < visitTo
            | where Name == "{VisitEventNames.Open}"
            | extend visitId = tostring(
                Properties["{VisitEventNames.VisitIdProperty}"])
            | join kind=leftouter leaves on visitId
            | join kind=leftouter places on OperationId
            | project t = TimeGenerated,
                path = tostring(Properties["{VisitEventNames.PathProperty}"]),
                isBot = tobool(Properties["{VisitEventNames.IsBotProperty}"]),
                city,
                region,
                country,
                ms = coalesce(ms, 0.0);
        """;

    // One row: visits and botVisits, timed (people's visits that reported a
    // time) and totalMs.
    public static string Summary(DateTimeOffset from, DateTimeOffset to) => $"""
        {Visits(from, to)}
        visits
        | summarize
            visits = countif(isBot == false),
            botVisits = countif(isBot == true),
            timed = countif(isBot == false and ms > 0),
            totalMs = sumif(ms, isBot == false)
        """;

    public static string TopPages(
        DateTimeOffset from,
        DateTimeOffset to
    ) => $"""
        {Visits(from, to)}
        visits
        | where isBot == false
        | summarize visits = count() by path
        | order by visits desc, path asc
        | take {TopCount}
        """;

    public static string TopPlaces(
        DateTimeOffset from,
        DateTimeOffset to
    ) => $"""
        {Visits(from, to)}
        visits
        | where isBot == false
        | summarize visits = count() by city, region, country
        | order by visits desc, country asc, region asc, city asc
        | take {TopCount}
        """;

    // Newest first, at most count lines; the caller asks for one more than
    // it shows, to know whether older visits remain.
    public static string Latest(
        DateTimeOffset from,
        DateTimeOffset to,
        int count
    ) => $"""
        {Visits(from, to)}
        visits
        | order by t desc
        | take {count}
        """;

    // People only, grouped for the lifetime totals. The city is dropped
    // here, so it never reaches the stored record.
    public static string Day(DateTimeOffset dayStart) => $"""
        {Visits(dayStart, dayStart.AddDays(1))}
        visits
        | where isBot == false
        | summarize visits = count(), totalMs = sum(ms)
            by country, region, path
        """;

    private static string Literal(DateTimeOffset instant) =>
        string.Create(
            CultureInfo.InvariantCulture,
            $"datetime({Stamp(instant)})"
        );

    private static string Stamp(DateTimeOffset instant) =>
        instant
            .ToUniversalTime()
            .ToString(
                "yyyy-MM-ddTHH:mm:ss.fffffffZ",
                CultureInfo.InvariantCulture
            );
}
