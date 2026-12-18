/*
 * Module Name
 *
 *      QueryRedactingTelemetryProcessorFacts.cs
 *
 * Abstract
 *
 *      No dependency record leaves NashaFn with a query string: the Pushover
 *      application token and a Blob signature stay out of Application Insights
 *      (open item 40). Fake values only.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System.Collections.Generic;
using Microsoft.ApplicationInsights.Channel;
using Microsoft.ApplicationInsights.DataContracts;
using Microsoft.ApplicationInsights.Extensibility;
using NashaFn;
using Xunit;

namespace NashaLib.Tests;

public sealed class QueryRedactingTelemetryProcessorFacts
{
    private sealed class Sink : ITelemetryProcessor
    {
        public List<ITelemetry> Seen { get; } = [];

        public void Process(ITelemetry item) => Seen.Add(item);
    }

    [Theory]
    [InlineData(
        "https://api.pushover.net/1/receipts/rFAKE.json?token=aFAKETOKEN",
        "https://api.pushover.net/1/receipts/rFAKE.json?redacted"
    )]
    [InlineData(
        "https://svnashastorage.blob.core.windows.net/media/a.jpg?sig=FAKE&se=2026",
        "https://svnashastorage.blob.core.windows.net/media/a.jpg?redacted"
    )]
    [InlineData(
        "https://api.pushover.net/1/messages.json",
        "https://api.pushover.net/1/messages.json"
    )]
    [InlineData("?token=x", "?redacted")]
    [InlineData("", "")]
    public void AnythingFromTheQuestionMarkOnIsRemoved(
        string data,
        string expected
    )
    {
        Sink sink = new();
        DependencyTelemetry dependency = new(
            "Http",
            "api.pushover.net",
            "GET /1/receipts/rFAKE.json",
            data
        );

        new QueryRedactingTelemetryProcessor(sink).Process(dependency);

        Assert.Same(dependency, Assert.Single(sink.Seen));
        Assert.Equal(expected, dependency.Data);
        Assert.DoesNotContain(
            "FAKE",
            dependency.Data.Replace(
                "rFAKE",
                string.Empty,
                System.StringComparison.Ordinal
            ),
            System.StringComparison.Ordinal
        );
    }

    [Fact]
    public void ANameWithAQueryIsRedactedAndOtherTelemetryPassesOnUntouched()
    {
        Sink sink = new();
        QueryRedactingTelemetryProcessor processor = new(sink);
        DependencyTelemetry named = new(
            "Http",
            "t",
            "GET /x?token=FAKE",
            "https://t/x"
        );
        TraceTelemetry trace = new("a message with a ? in it");

        processor.Process(named);
        processor.Process(trace);

        Assert.Equal("GET /x?redacted", named.Name);
        Assert.Equal("a message with a ? in it", trace.Message);
        Assert.Equal(2, sink.Seen.Count);
    }
}
