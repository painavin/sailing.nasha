/*
 * Module Name
 *
 *      CrossSiteCheckFacts.cs
 *
 *      The cross-site check: every header combination, then NashaFn's real
 *      triggers for each route that has it. A refused request is a fixed 403
 *      that changes nothing and says nothing about who called; a role outside
 *      the list is still refused as before for an allowed origin.
 *
 * Reference
 *
 *      docs/architecture/common/security.md section 6
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Primitives;
using NashaApi.Apis;
using NashaApi.Helpers;
using NashaFn.Apis.Http;
using NashaLib.Common;
using NashaLib.Common.Visits;
using Xunit;

namespace NashaLib.Tests;

public sealed class CrossSiteCheckFacts
{
    private const string Own = "https://www.svnasha.com";

    private static readonly string _person = AlertFixture.Id(
        LogbookApiFixture.ShoreId
    );

    private static CrossSiteCheck NewCheck() =>
        new(new TestOptionsMonitor<SiteOptions>(new SiteOptions()));

    private static DefaultHttpContext Context(
        string? fetchSite,
        string? origin,
        string scheme = "https",
        string host = "func.internal.example"
    )
    {
        DefaultHttpContext context = new();
        context.Request.Method = "POST";
        context.Request.Scheme = scheme;
        context.Request.Host = new HostString(host);
        if (fetchSite is not null)
        {
            context.Request.Headers["Sec-Fetch-Site"] = fetchSite;
        }

        if (origin is not null)
        {
            context.Request.Headers.Origin = origin;
        }

        return context;
    }

    // ---- The header rules

    [Theory]
    [InlineData("cross-site", null, false)]
    [InlineData("Cross-Site", null, false)]
    [InlineData("CROSS-SITE", Own, false)]
    [InlineData("same-origin", null, true)]
    [InlineData("SAME-ORIGIN", null, true)]
    [InlineData("same-site", null, false)]
    [InlineData("none", null, true)]
    [InlineData("none", "https://evil.example", true)]
    [InlineData("bogus", null, false)]
    [InlineData("", null, false)]
    [InlineData("same-origin, cross-site", null, false)]
    [InlineData(null, null, true)]
    [InlineData(null, Own, true)]
    [InlineData(null, Own + "/", false)]
    [InlineData(null, "HTTPS://WWW.SVNASHA.COM", true)]
    [InlineData(null, "https://evil.example", false)]
    [InlineData(null, "null", false)]
    [InlineData(null, "", false)]
    [InlineData(null, "https://www.svnasha.com.evil.example", false)]
    [InlineData(null, "https://evil.example/www.svnasha.com", false)]
    [InlineData(null, "https://www.svnasha.com/path", false)]
    [InlineData(null, "https://www.svnasha.com:8443", false)]
    [InlineData(null, "http://www.svnasha.com", false)]
    [InlineData(null, "https://svnasha.com", false)]
    [InlineData(null, "https://www.sailingnasha.com", false)]
    public void TheHeaderRulesDecideWhoIsRefused(
        string? fetchSite,
        string? origin,
        bool allowed
    )
    {
        Result result = NewCheck().Check(Context(fetchSite, origin).Request);

        Assert.Equal(allowed, result.IsSuccess);
        if (!allowed)
        {
            Assert.Equal(ErrorKind.Forbidden, result.Error!.Kind);
            Assert.Equal(CrossSiteCheck.Refused, result.Error.Message);
        }
    }

    [Fact]
    public void ARepeatedFetchSiteHeaderIsRefusedEvenIfEveryValueIsFine()
    {
        DefaultHttpContext context = Context(null, null);
        context.Request.Headers["Sec-Fetch-Site"] = new StringValues([
            "same-origin",
            "same-origin",
        ]);

        Assert.True(NewCheck().Check(context.Request).IsFailure);
    }

    [Fact]
    public void ARepeatedOriginHeaderIsRefused()
    {
        DefaultHttpContext context = Context(null, null);
        context.Request.Headers.Origin = new StringValues([Own, Own]);

        Assert.True(NewCheck().Check(context.Request).IsFailure);
    }

    [Fact]
    public void FetchMetadataWinsOverTheOriginHeader()
    {
        Assert.True(
            NewCheck().Check(Context("cross-site", Own).Request).IsFailure
        );
        Assert.True(
            NewCheck()
                .Check(Context("same-origin", "https://evil.example").Request)
                .IsSuccess
        );
    }

    [Fact]
    public void TheDevelopmentHostIsAllowedByItsOwnOrigin()
    {
        HttpRequest own = Context(
            null,
            "http://localhost:5080",
            "http",
            "localhost:5080"
        ).Request;
        HttpRequest other = Context(
            null,
            "http://localhost:9999",
            "http",
            "localhost:5080"
        ).Request;

        Assert.True(NewCheck().Check(own).IsSuccess);
        Assert.True(NewCheck().Check(other).IsFailure);
    }

    [Fact]
    public void TheConfiguredPublicAddressIsTheOneAllowed()
    {
        CrossSiteCheck check = new(
            new TestOptionsMonitor<SiteOptions>(
                new SiteOptions
                {
                    PublicUrl = new Uri("https://other.example/"),
                }
            )
        );

        Assert.True(
            check
                .Check(Context(null, "https://other.example").Request)
                .IsSuccess
        );
        Assert.True(check.Check(Context(null, Own).Request).IsFailure);
    }

    [Theory]
    [InlineData("")]
    [InlineData("not a host")]
    [InlineData("a b:99999999")]
    public void AnOddHostIsRefusedNotAnError(string host)
    {
        DefaultHttpContext context = Context(null, "https://evil.example");
        context.Request.Host = new HostString(host);

        Assert.True(NewCheck().Check(context.Request).IsFailure);
    }

    [Fact]
    public void TheRefusalIsOneFixed403ForEveryCaller()
    {
        ProblemDetails problem = CrossSiteCheck.Problem();

        Assert.Equal(403, problem.Status);
        Assert.Equal("Forbidden", problem.Title);
        Assert.Equal("cross-site request refused", problem.Detail);
        Assert.Empty(problem.Extensions);
    }

    // ---- Each route, through its real NashaFn trigger

    private sealed class RecordingVisits : IVisitSink
    {
        public int Count { get; private set; }

        public void Record(VisitEvent visit) => Count++;
    }

    private sealed record VisitRig(VisitsApi Api, RecordingVisits Sink);

    private sealed record Case(
        string Name,
        Func<
            ApiHarness,
            AlertFixture,
            VisitRig,
            HttpRequest,
            Task<IActionResult>
        > Run
    );

    private static readonly CancellationToken _none = CancellationToken.None;

    private static readonly Case[] _cases =
    [
        new("SubscribePushover", (harness, fixture, _, request) =>
            new SubscribePushover(
                harness.Get<PrincipalReader>(),
                harness.Get<CrossSiteCheck>(),
                fixture.Api
            ).Run(request, _none)
        ),
        new("UnsubscribePushover", (harness, fixture, _, request) =>
            new UnsubscribePushover(
                harness.Get<PrincipalReader>(),
                harness.Get<CrossSiteCheck>(),
                fixture.Api
            ).Run(request, _none)
        ),
        new("ClearAlertEmail", (harness, fixture, _, request) =>
            new ClearAlertEmail(
                harness.Get<PrincipalReader>(),
                harness.Get<CrossSiteCheck>(),
                fixture.Api
            ).Run(request, _person, _none)
        ),
        new("RemovePushoverSubscriber", (harness, fixture, _, request) =>
            new RemovePushoverSubscriber(
                harness.Get<PrincipalReader>(),
                harness.Get<CrossSiteCheck>(),
                fixture.Api
            ).Run(request, _person, _none)
        ),
        new("CheckPushoverSubscribers", (harness, fixture, _, request) =>
            new CheckPushoverSubscribers(
                harness.Get<PrincipalReader>(),
                harness.Get<CrossSiteCheck>(),
                fixture.Api
            ).Run(request, _none)
        ),
        new("RenewAttachmentUpload", (harness, _, _, request) =>
            new RenewAttachmentUpload(
                harness.Get<PrincipalReader>(),
                harness.Get<CrossSiteCheck>(),
                harness.Get<LogbookApi>()
            ).Run(request, "v", "p", "n", "a", _none)
        ),
        new("CompleteAttachmentUpload", (harness, _, _, request) =>
            new CompleteAttachmentUpload(
                harness.Get<PrincipalReader>(),
                harness.Get<CrossSiteCheck>(),
                harness.Get<LogbookApi>()
            ).Run(request, "v", "p", "n", "a", _none)
        ),
        new("CompletePostPhotoUpload", (harness, _, _, request) =>
            new CompletePostPhotoUpload(
                harness.Get<PrincipalReader>(),
                harness.Get<CrossSiteCheck>(),
                harness.Get<ContentApi>()
            ).Run(request, "v", "p", "m", _none)
        ),
        new("PostVisit", (harness, _, visits, request) =>
            new PostVisit(
                harness.Get<PrincipalReader>(),
                harness.Get<CrossSiteCheck>(),
                visits.Api
            ).Run(request, _none)
        ),
    ];

    public static TheoryData<int> CaseIndexes()
    {
        TheoryData<int> data = [];
        for (int caseIdx = 0; caseIdx < _cases.Length; caseIdx++)
        {
            data.Add(caseIdx);
        }

        return data;
    }

    private const string OpenBeacon =
        """{"kind":"open","visitId":"abc12345-def","path":"/our-story/"}""";

    private static HttpRequest Request(
        string? fetchSite,
        string? origin,
        Role? role
    )
    {
        DefaultHttpContext context = Context(fetchSite, origin);
        byte[] body = Encoding.UTF8.GetBytes(OpenBeacon);
        context.Request.Body = new MemoryStream(body);
        context.Request.ContentLength = body.Length;
        context.Request.ContentType = "application/json";
        if (role is { } held)
        {
            string id = ApiHarness.Key(LogbookApiFixture.OwnerId).Value;
            context.Request.Headers[ClientPrincipalHeader.Name] =
                ClientPrincipalHeader.Encode(
                    SignInProviders.Entra,
                    id,
                    id,
                    [held]
                );
        }

        return context.Request;
    }

    private static VisitRig NewVisitRig()
    {
        RecordingVisits sink = new();
        return new VisitRig(
            new VisitsApi(
                sink,
                TestRateLimiter.New(),
                new FixedTimeProvider(
                    new DateTimeOffset(2026, 12, 20, 12, 0, 0, TimeSpan.Zero)
                )
            ),
            sink
        );
    }

    [Theory]
    [MemberData(nameof(CaseIndexes))]
    public async Task ACrossSiteRequestIsRefusedWithTheSameFixed403ForEveryCaller(
        int caseIdx
    )
    {
        Case route = _cases[caseIdx];
        using ApiHarness harness = new();
        AlertFixture fixture = new();
        await fixture.SeedAsync();
        VisitRig visits = NewVisitRig();
        int audited = fixture.Audit.Entries.Count;

        foreach (Role? role in new Role?[] { null, Role.Guest, Role.Owner })
        {
            HttpRequest request = Request("cross-site", null, role);
            IActionResult result = await route.Run(
                harness,
                fixture,
                visits,
                request
            );

            ObjectResult refused = Assert.IsType<ObjectResult>(result);
            Assert.Equal(403, refused.StatusCode);
            ProblemDetails problem = Assert.IsType<ProblemDetails>(
                refused.Value
            );
            Assert.Equal("cross-site request refused", problem.Detail);
            Assert.Equal(
                "no-store",
                request.HttpContext.Response.Headers.CacheControl.ToString()
            );
        }

        Assert.Equal(audited, fixture.Audit.Entries.Count);
        Assert.Empty(fixture.Pushover.Validated);
        Assert.Empty(fixture.Secrets.Values);
        Assert.Equal(0, visits.Sink.Count);
    }

    // What each route answered before the check existed: (a caller who is
    // not signed in, a signed-in Guest). Logbook and content answer 404.
    private static (int Anonymous, int Guest) Expected(string name) =>
        name switch
        {
            "PostVisit" => (204, 204),
            "RenewAttachmentUpload"
            or "CompleteAttachmentUpload"
            or "CompletePostPhotoUpload" => (404, 404),
            _ => (401, 403),
        };

    private static int StatusOf(IActionResult result) =>
        result switch
        {
            ObjectResult { StatusCode: { } status } => status,
            StatusCodeResult status => status.StatusCode,
            _ => 200,
        };

    [Theory]
    [MemberData(nameof(CaseIndexes))]
    public async Task AnAllowedOriginStillMeetsTheRoleCheckAsBefore(int caseIdx)
    {
        Case route = _cases[caseIdx];
        (int anonymousStatus, int guestStatus) = Expected(route.Name);
        using ApiHarness harness = new();
        AlertFixture fixture = new();
        await fixture.SeedAsync();
        VisitRig visits = NewVisitRig();

        foreach (
            (string? fetchSite, string? origin) in new (string?, string?)[]
            {
                ("same-origin", null),
                ("none", null),
                (null, Own),
                (null, null),
            }
        )
        {
            IActionResult anonymous = await route.Run(
                harness,
                fixture,
                visits,
                Request(fetchSite, origin, null)
            );
            IActionResult guest = await route.Run(
                harness,
                fixture,
                visits,
                Request(fetchSite, origin, Role.Guest)
            );

            Assert.Equal(anonymousStatus, StatusOf(anonymous));
            Assert.Equal(guestStatus, StatusOf(guest));
        }
    }

    [Theory]
    [MemberData(nameof(CaseIndexes))]
    public async Task AnOwnerFromTheSameOriginIsStillServed(int caseIdx)
    {
        Case route = _cases[caseIdx];
        using ApiHarness harness = new();
        AlertFixture fixture = new();
        await fixture.SeedAsync();

        IActionResult result = await route.Run(
            harness,
            fixture,
            NewVisitRig(),
            Request("same-origin", null, Role.Owner)
        );

        // The logbook and content calls answer an Owner who is no member of
        // the made-up vessel 404; the rest are served.
        Assert.NotEqual(403, StatusOf(result));
        Assert.NotEqual(401, StatusOf(result));
        if (route.Name == "UnsubscribePushover")
        {
            // Only a subscribed person can leave: a 400, not a refusal.
            Assert.Equal(400, StatusOf(result));
        }
        else if (caseIdx < 5 || route.Name == "PostVisit")
        {
            Assert.InRange(StatusOf(result), 200, 299);
        }
    }

    [Fact]
    public async Task ACrossSiteBeaconDoesNotUseUpTheVisitorsRateLimitBudget()
    {
        using ApiHarness harness = new();
        AlertFixture fixture = new();
        VisitRig visits = NewVisitRig();
        Case beacon = _cases.Single(route => route.Name == "PostVisit");

        for (
            int attemptIdx = 0;
            attemptIdx < VisitsApi.PerAddressPerMinute + 10;
            attemptIdx++
        )
        {
            IActionResult refused = await beacon.Run(
                harness,
                fixture,
                visits,
                Request("cross-site", null, null)
            );
            Assert.Equal(403, ((ObjectResult)refused).StatusCode);
        }

        IActionResult recorded = await beacon.Run(
            harness,
            fixture,
            visits,
            Request("same-origin", null, null)
        );

        Assert.IsType<NoContentResult>(recorded);
        Assert.Equal(1, visits.Sink.Count);
    }
}
