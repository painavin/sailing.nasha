/*
 * Module Name
 *
 *      VisitsContracts.cs
 *
 * Reference
 *
 *      docs/architecture/common/visit-telemetry.md section 3
 *      docs/architecture/common/visit-telemetry.md section 5
 *
 * Abstract
 *
 *      The visit beacon route and the Owner's visit statistics route with
 *      their records. NashaWeb publishes them as OpenAPI, and the site's
 *      TypeScript types are generated from that document (never
 *      hand-written).
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;

namespace NashaApi.Apis;

public static class VisitsRoutes
{
    // POST, anonymous, answer 204 and no-store.
    // Body: a VisitBeacon of at most MaxBodyBytes.
    public const string Beacon = "visits";

    // GET, Owner only (404 for anyone else), answer private and no-store:
    // a VisitStatsResponse.
    public const string Stats = "stats/visits";

    // GET, Owner only (404 for anyone else), private and no-store: the next
    // page of the latest visits, a VisitLatestPage. Query: before (the
    // VisitLatestPage.Next of the page before, exclusive).
    public const string Latest = "stats/visits/latest";

    public const string BeforeParameter = "before";

    // The latest visits come LatestPageSize at a time, newest first.
    public const int LatestPageSize = 20;

    public const int MaxBodyBytes = 2048;

    public const int MaxPathLength = 200;

    // A page's visible time is capped at four hours.
    public const long MaxVisibleMs = 4L * 60 * 60 * 1000;
}

public static class VisitBeaconKinds
{
    public const string Open = "open";

    public const string Leave = "leave";
}

// "open" carries Path; "leave" carries VisibleMs. VisitId is 8 to 40
// characters of letters, digits and hyphen, held in memory by the page.
public sealed record VisitBeacon(
    string Kind,
    string VisitId,
    string? Path,
    long? VisibleMs
);

public sealed record VisitCount(string Name, int Visits);

public sealed record VisitPlaceCount(
    string? City,
    string? Region,
    string? Country,
    int Visits
);

// Period is "today", "7d" or "30d". Visits and the time and top lists count
// people only; bots are in BotVisits.
public sealed record VisitPeriod(
    string Period,
    int Visits,
    int BotVisits,
    double AverageSeconds,
    double TotalSeconds,
    IReadOnlyList<VisitCount> TopPages,
    IReadOnlyList<VisitPlaceCount> TopPlaces
);

public sealed record VisitLine(
    DateTimeOffset At,
    string? City,
    string? Region,
    string? Country,
    string Path,
    double VisibleSeconds,
    bool IsBot
);

public sealed record VisitPageTotal(
    string Path,
    long Visits,
    double TotalSeconds
);

public sealed record VisitRegionTotal(
    string? Country,
    string? Region,
    long Visits,
    double TotalSeconds,
    IReadOnlyList<VisitPageTotal> Pages
);

public sealed record VisitLifetime(
    long Visits,
    double TotalSeconds,
    DateTimeOffset? LastRolledAt,
    IReadOnlyList<VisitRegionTotal> Regions
);

// Next is the time of the oldest line in Lines when older visits exist, else
// null; it is the "before" of the request for the following page.
public sealed record VisitLatestPage(
    IReadOnlyList<VisitLine> Lines,
    DateTimeOffset? Next
);

// Available is false where there is no Application Insights (Local); the
// lists are then empty.
public sealed record VisitStatsResponse(
    bool Available,
    IReadOnlyList<VisitPeriod> Periods,
    IReadOnlyList<VisitLine> Latest,
    DateTimeOffset? LatestNext,
    VisitLifetime Lifetime
);
