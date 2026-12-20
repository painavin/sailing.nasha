/*
 * Module Name
 *
 *      VisitsApiFacts.cs
 *
 * Reference
 *
 *      docs/architecture/common/visit-telemetry.md section 2
 *      docs/architecture/common/visit-telemetry.md section 3
 *      docs/architecture/common/visit-telemetry.md section 6
 *
 * Abstract
 *
 *      POST /api/visits: the two beacon shapes, every field's limit, the
 *      bot flag, the rate limit, and that the visitor's address reaches the
 *      sink only as its location argument and no event field or log line.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.ApplicationInsights;
using Microsoft.ApplicationInsights.Channel;
using Microsoft.ApplicationInsights.DataContracts;
using Microsoft.ApplicationInsights.Extensibility;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging.Testing;
using NashaApi.Apis;
using NashaLib.Common;
using NashaLib.Common.Visits;
using Xunit;

namespace NashaLib.Tests;

public class VisitsApiFacts
{
    private const string Address = "203.0.113.77";

    private const string Browser =
        "Mozilla/5.0 (Macintosh) AppleWebKit/605.1.15 Safari/605.1.15";

    private static readonly DateTimeOffset _now = new(
        2026,
        12,
        17,
        12,
        0,
        0,
        TimeSpan.Zero
    );

    private sealed class RecordingSink : IVisitSink
    {
        public List<(VisitEvent Visit, int Count)> Seen { get; } = [];

        public void Record(VisitEvent visit) => Seen.Add((visit, 0));
    }

    private sealed record Rig(
        VisitsApi Api,
        RecordingSink Sink,
        FixedTimeProvider Clock
    );

    private static Rig CreateRig()
    {
        RecordingSink sink = new();
        FixedTimeProvider clock = new(_now);
        return new Rig(
            new VisitsApi(sink, TestRateLimiter.New(), clock),
            sink,
            clock
        );
    }

    private static HttpRequest Post(
        string body,
        string userAgent = Browser,
        string address = Address
    )
    {
        DefaultHttpContext context = new();
        byte[] bytes = Encoding.UTF8.GetBytes(body);
        context.Request.Body = new MemoryStream(bytes);
        context.Request.ContentLength = bytes.Length;
        context.Request.ContentType = "application/json";
        context.Request.Headers["X-Forwarded-For"] = address;
        context.Request.Headers.UserAgent = userAgent;
        return context.Request;
    }

    private const string Open =
        """{"kind":"open","visitId":"abc12345-def","path":"/our-story/"}""";

    [Fact]
    public async Task AnOpenBeaconIsRecordedWithItsPath()
    {
        Rig rig = CreateRig();

        Result result = await rig.Api.RecordAsync(Post(Open), default);

        Assert.True(result.IsSuccess);
        VisitEvent visit = Assert.Single(rig.Sink.Seen).Visit;
        Assert.Equal("Visit", visit.Name);
        Assert.Equal("/our-story/", visit.Path);
        Assert.Equal("abc12345-def", visit.VisitId);
        Assert.Null(visit.VisibleMs);
        Assert.False(visit.IsBot);
    }

    [Fact]
    public async Task ALeaveBeaconIsRecordedWithItsTime()
    {
        Rig rig = CreateRig();

        Result result = await rig.Api.RecordAsync(
            Post(
                """{"kind":"leave","visitId":"abc12345-def","visibleMs":41230}"""
            ),
            default
        );

        Assert.True(result.IsSuccess);
        VisitEvent visit = Assert.Single(rig.Sink.Seen).Visit;
        Assert.Equal("VisitLeave", visit.Name);
        Assert.Equal(41230, visit.VisibleMs);
        Assert.Null(visit.Path);
    }

    [Fact]
    public async Task ATimeOnTheLimitIsKeptAndOneOverIsCut()
    {
        Rig rig = CreateRig();
        long max = VisitsRoutes.MaxVisibleMs;

        await rig.Api.RecordAsync(Post(Leave(max)), default);
        await rig.Api.RecordAsync(Post(Leave(max + 1)), default);
        await rig.Api.RecordAsync(Post(Leave(0)), default);

        Assert.Equal(
            [max, max, 0L],
            rig.Sink.Seen.Select(seen => seen.Visit.VisibleMs!.Value)
        );
    }

    [Theory]
    [InlineData("""{"kind":"leave","visitId":"abc12345-def","visibleMs":-1}""")]
    [InlineData("""{"kind":"leave","visitId":"abc12345-def"}""")]
    [InlineData(
        """{"kind":"leave","visitId":"abc12345-def","visibleMs":5,"path":"/"}"""
    )]
    [InlineData("""{"kind":"open","visitId":"abc12345-def"}""")]
    [InlineData(
        """{"kind":"open","visitId":"abc12345-def","path":"/","visibleMs":5}"""
    )]
    [InlineData(
        """{"kind":"open","visitId":"abc12345-def","path":"no-slash"}"""
    )]
    [InlineData("""{"kind":"click","visitId":"abc12345-def","path":"/"}""")]
    [InlineData("""{"visitId":"abc12345-def","path":"/"}""")]
    [InlineData("""{"kind":"open","path":"/"}""")]
    [InlineData("""{"kind":"open","visitId":"short","path":"/"}""")]
    [InlineData("""{"kind":"open","visitId":"abc12345 def","path":"/"}""")]
    [InlineData(
        """{"kind":"open","visitId":"abc12345-def","path":"/","role":"owner"}"""
    )]
    [InlineData(
        """{"kind":"open","visitId":"abc12345-def","path":"/","referrer":"x"}"""
    )]
    [InlineData("not json")]
    [InlineData("[]")]
    [InlineData("null")]
    [InlineData("")]
    public async Task AMalformedBodyIsRefusedAndNothingIsRecorded(string body)
    {
        Rig rig = CreateRig();

        Result result = await rig.Api.RecordAsync(Post(body), default);

        Assert.Equal(ErrorKind.Validation, result.Error?.Kind);
        Assert.Empty(rig.Sink.Seen);
    }

    [Fact]
    public async Task AVisitIdOfTheLimitsIsAcceptedAndOneOutsideIsNot()
    {
        Rig rig = CreateRig();

        Assert.True(
            (
                await rig.Api.RecordAsync(
                    Post(Open.Replace("abc12345-def", new string('a', 8))),
                    default
                )
            ).IsSuccess
        );
        Assert.True(
            (
                await rig.Api.RecordAsync(
                    Post(Open.Replace("abc12345-def", new string('a', 40))),
                    default
                )
            ).IsSuccess
        );
        Assert.True(
            (
                await rig.Api.RecordAsync(
                    Post(Open.Replace("abc12345-def", new string('a', 41))),
                    default
                )
            ).IsFailure
        );
        Assert.True(
            (
                await rig.Api.RecordAsync(
                    Post(Open.Replace("abc12345-def", new string('a', 7))),
                    default
                )
            ).IsFailure
        );
        Assert.Equal(2, rig.Sink.Seen.Count);
    }

    [Fact]
    public async Task ABodyOverTwoKilobytesIsRefusedAndNothingIsRecorded()
    {
        Rig rig = CreateRig();
        string padding = new('x', VisitsRoutes.MaxBodyBytes);
        string big = Open.Replace("/our-story/", "/" + padding);

        // Without a Content-Length too: the read itself is bounded.
        HttpRequest chunked = Post(big);
        chunked.ContentLength = null;

        Result declared = await rig.Api.RecordAsync(Post(big), default);
        Result undeclared = await rig.Api.RecordAsync(chunked, default);

        Assert.Equal(ErrorKind.Validation, declared.Error?.Kind);
        Assert.Equal(ErrorKind.Validation, undeclared.Error?.Kind);
        Assert.Empty(rig.Sink.Seen);
    }

    [Fact]
    public void APathLosesItsQueryFragmentAndControlCharactersAndIsCut()
    {
        Assert.Equal("/a/b", VisitsApi.CleanPath("/a/b?token=1#top"));
        Assert.Equal("/ab", VisitsApi.CleanPath("/a\u0000\n\tb"));
        Assert.Equal(
            VisitsRoutes.MaxPathLength,
            VisitsApi.CleanPath("/" + new string('x', 500))!.Length
        );
        Assert.Null(VisitsApi.CleanPath("?only=query"));
        Assert.Null(VisitsApi.CleanPath("https://x.example/"));
    }

    [Fact]
    public async Task APathWithAQueryIsRecordedWithoutIt()
    {
        Rig rig = CreateRig();

        await rig.Api.RecordAsync(
            Post(Open.Replace("/our-story/", "/our-story/?email=a@b.c#x")),
            default
        );

        Assert.Equal("/our-story/", rig.Sink.Seen.Single().Visit.Path);
    }

    [Fact]
    public async Task APathOfNoKnownPageIsRecordedAsOtherAndAnswered204()
    {
        Rig rig = CreateRig();

        Result result = await rig.Api.RecordAsync(
            Post(Open.Replace("/our-story/", "/secret-token-abc/")),
            default
        );

        Assert.Equal(VisitPaths.Other, rig.Sink.Seen.Single().Visit.Path);
        Assert.True(result.IsSuccess);
    }

    [Theory]
    [InlineData("Googlebot/2.1 (+http://www.google.com/bot.html)", true)]
    [InlineData("curl/8.4.0", true)]
    [InlineData("python-requests/2.31", true)]
    [InlineData("Mozilla/5.0 HeadlessChrome/120", true)]
    [InlineData("Mozilla/5.0 Chrome-Lighthouse", true)]
    [InlineData("UptimeMonitor/1.0", true)]
    [InlineData("", true)]
    [InlineData(Browser, false)]
    public async Task TheBotFlagComesFromTheBrowserString(
        string userAgent,
        bool isBot
    )
    {
        Rig rig = CreateRig();

        await rig.Api.RecordAsync(Post(Open, userAgent), default);

        Assert.Equal(isBot, rig.Sink.Seen.Single().Visit.IsBot);
    }

    [Fact]
    public async Task TheAddressIsNeverGivenToTheSinkAndIsInNoEventField()
    {
        Rig rig = CreateRig();

        await rig.Api.RecordAsync(Post(Open), default);
        await rig.Api.RecordAsync(Post(Leave(5)), default);

        Assert.All(rig.Sink.Seen, seen =>
        {
            string fields = string.Join(
                '|',
                new[]
                {
                    seen.Visit.Name,
                    seen.Visit.VisitId,
                    seen.Visit.Path,
                    seen.Visit.IsBot.ToString(),
                    seen.Visit.VisibleMs?.ToString(),
                }
            );
            Assert.DoesNotContain(Address, fields, StringComparison.Ordinal);
            Assert.DoesNotContain("Mozilla", fields, StringComparison.Ordinal);
        });
    }

    [Fact]
    public async Task TheEventCarriesNoAddressAnywhere()
    {
        List<ITelemetry> sent = [];
        TelemetryConfiguration configuration = new()
        {
            ConnectionString =
                "InstrumentationKey=00000000-0000-0000-0000-000000000000",
            TelemetryChannel = new CapturingChannel(sent),
        };
        TelemetryClient client = new(configuration);
        VisitsApi api = new(
            new ApplicationInsightsVisitSink(client),
            TestRateLimiter.New(),
            new FixedTimeProvider(_now)
        );

        await api.RecordAsync(Post(Open), default);
        await api.RecordAsync(Post(Leave(900)), default);

        Assert.Equal(2, sent.Count);
        foreach (ITelemetry item in sent)
        {
            EventTelemetry telemetry = Assert.IsType<EventTelemetry>(item);
            Assert.True(string.IsNullOrEmpty(telemetry.Context.Location.Ip));
            string everythingElse = string.Join(
                '|',
                new[]
                {
                    telemetry.Name,
                    telemetry.Context.User.Id,
                    telemetry.Context.User.AuthenticatedUserId,
                    telemetry.Context.Session.Id,
                    telemetry.Context.Operation.Name,
                    string.Join(
                        '|',
                        telemetry.Properties.Select(pair =>
                            pair.Key + "=" + pair.Value
                        )
                    ),
                    string.Join(
                        '|',
                        telemetry.Metrics.Select(pair =>
                            pair.Key + "=" + pair.Value
                        )
                    ),
                }
            );
            Assert.DoesNotContain(
                Address,
                everythingElse,
                StringComparison.Ordinal
            );
            Assert.DoesNotContain(
                "Mozilla",
                everythingElse,
                StringComparison.Ordinal
            );
            Assert.All(telemetry.Properties.Keys, key =>
                Assert.Contains(key, new[] { "path", "isBot", "visitId" })
            );
        }
    }

    [Fact]
    public async Task TheLocalSinkLogsThePathOnly()
    {
        FakeLogger<LogVisitSink> log = new();
        VisitsApi api = new(
            new LogVisitSink(log),
            TestRateLimiter.New(),
            new FixedTimeProvider(_now)
        );

        await api.RecordAsync(Post(Open), default);
        await api.RecordAsync(Post(Leave(5)), default);

        Microsoft.Extensions.Logging.Testing.FakeLogRecord line = Assert.Single(
            log.Collector.GetSnapshot()
        );
        Assert.Contains("/our-story/", line.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(Address, line.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(
            "abc12345",
            line.Message,
            StringComparison.Ordinal
        );
        Assert.DoesNotContain(
            "Mozilla",
            line.Message,
            StringComparison.Ordinal
        );
    }

    [Fact]
    public async Task AnAddressOverTheLimitIsRefusedUntilTheMinuteEnds()
    {
        Rig rig = CreateRig();

        for (
            int beaconIdx = 0;
            beaconIdx < VisitsApi.PerAddressPerMinute;
            beaconIdx++
        )
        {
            Assert.True(
                (await rig.Api.RecordAsync(Post(Open), default)).IsSuccess
            );
        }

        Result over = await rig.Api.RecordAsync(Post(Open), default);
        Result other = await rig.Api.RecordAsync(
            Post(Open, address: "198.51.100.9"),
            default
        );
        rig.Clock.Now = _now.AddMinutes(1);
        Result later = await rig.Api.RecordAsync(Post(Open), default);

        Assert.Equal(ErrorKind.RateLimited, over.Error?.Kind);
        Assert.True(other.IsSuccess);
        Assert.True(later.IsSuccess);
        Assert.Equal(VisitsApi.PerAddressPerMinute + 2, rig.Sink.Seen.Count);
    }

    private static string Leave(long visibleMs) => $$"""
        {"kind":"leave","visitId":"abc12345-def","visibleMs":{{visibleMs}}}
        """;

    private sealed class CapturingChannel(List<ITelemetry> sent)
        : ITelemetryChannel
    {
        public bool? DeveloperMode { get; set; }

        public string? EndpointAddress { get; set; }

        public void Send(ITelemetry item) => sent.Add(item);

        public void Flush() { }

        public void Dispose() { }
    }
}
