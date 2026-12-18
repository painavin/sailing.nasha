/*
 * Module Name
 *
 *      QueryRedactingTelemetryProcessor.cs
 *
 * Abstract
 *
 *      Application Insights telemetry processor: removes the query string from
 *      every dependency's address before it is sent. Pushover's receipt call
 *      carries the application token in its query (open item 40); a Blob
 *      address can carry a signature the same way.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using Microsoft.ApplicationInsights.Channel;
using Microsoft.ApplicationInsights.DataContracts;
using Microsoft.ApplicationInsights.Extensibility;

namespace NashaFn;

public sealed class QueryRedactingTelemetryProcessor(ITelemetryProcessor next)
    : ITelemetryProcessor
{
    public const string Redacted = "?redacted";

    public void Process(ITelemetry item)
    {
        if (item is DependencyTelemetry dependency)
        {
            dependency.Data = Redact(dependency.Data);
            dependency.Name = Redact(dependency.Name);
        }

        next.Process(item);
    }

    // Everything from the first ? on goes, even when the text is not a
    // well-formed address.
    public static string? Redact(string? text)
    {
        int queryAt = text?.IndexOf('?', StringComparison.Ordinal) ?? -1;
        return queryAt < 0 ? text : text![..queryAt] + Redacted;
    }
}
