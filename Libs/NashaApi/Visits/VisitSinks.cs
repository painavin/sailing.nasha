/*
 * Module Name
 *
 *      VisitSinks.cs
 *
 * Reference
 *
 *      docs/architecture/common/visit-telemetry.md section 2
 *      docs/architecture/common/visit-telemetry.md section 3
 *
 * Abstract
 *
 *      Where a recorded visit goes. In Azure it is a custom event in
 *      Application Insights whose location address is the visitor's, so
 *      Azure looks up country, region and city and masks the address (the
 *      stored address is 0.0.0.0). In Local it is one log line with the path
 *      only. The bot test reads the browser string and keeps nothing of it.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using Microsoft.ApplicationInsights;
using Microsoft.ApplicationInsights.DataContracts;
using Microsoft.Extensions.Logging;
using NashaLib.Common.Visits;

namespace NashaApi.Apis;

public static class VisitBots
{
    // Lower case; matched anywhere in the browser string.
    public static readonly IReadOnlyList<string> Markers =
    [
        "bot",
        "crawler",
        "spider",
        "slurp",
        "headless",
        "lighthouse",
        "curl",
        "wget",
        "python-requests",
        "scrapy",
        "monitor",
    ];

    // A request with no browser string at all is a script, so it is flagged.
    public static bool IsBot(string? userAgent)
    {
        if (string.IsNullOrWhiteSpace(userAgent))
        {
            return true;
        }

        foreach (string marker in Markers)
        {
            if (userAgent.Contains(marker, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }
}

public sealed class ApplicationInsightsVisitSink(TelemetryClient telemetry)
    : IVisitSink
{
    public void Record(VisitEvent visit, string? address)
    {
        ArgumentNullException.ThrowIfNull(visit);

        EventTelemetry events = new(visit.Name);
        events.Properties[VisitEventNames.VisitIdProperty] = visit.VisitId;
        events.Properties[VisitEventNames.IsBotProperty] = visit.IsBot
            ? "true"
            : "false";
        if (visit.Path is { } path)
        {
            events.Properties[VisitEventNames.PathProperty] = path;
        }

        if (visit.VisibleMs is { } visibleMs)
        {
            events.Metrics[VisitEventNames.VisibleMsMetric] = visibleMs;
        }

        // The one use of the address: the location the platform resolves.
        if (address is not null)
        {
            events.Context.Location.Ip = address;
        }

        telemetry.TrackEvent(events);
    }
}

public sealed partial class LogVisitSink(ILogger<LogVisitSink> logger)
    : IVisitSink
{
    public void Record(VisitEvent visit, string? address)
    {
        ArgumentNullException.ThrowIfNull(visit);

        if (visit.Path is { } path)
        {
            LogVisit(logger, path);
        }
    }

    [LoggerMessage(
        Level = LogLevel.Information,
        Message = "Visit {Path} (Local: not recorded)"
    )]
    private static partial void LogVisit(ILogger logger, string path);
}
