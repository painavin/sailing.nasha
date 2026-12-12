// The Process positions button (D8): Owner only on both hosts, role before body, a rebuild needs a confirm, 409 while a run is live,
// counts and plain words only in the answer, and the owner's id in the audit entry. Made-up zone and ocean data only.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

using NashaApi.Apis;
using NashaApi.Helpers;
using NashaFn.Apis.Http;
using NashaLib.Common;
using NashaLib.Tracking;

using NashaWeb.Helpers;

using Xunit;


namespace NashaLib.Tests;

public sealed class ProcessApiFacts
{
    private static CancellationToken None => CancellationToken.None;

    private static ProcessApi ApiFor(ProcessHarness harness) =>
        new(harness.Runner, harness.RunStore, new TestOptionsMonitor<ProcessOptions>(harness.ProcessOptions), new RoleGuard(), harness.Time);

    private static readonly ProcessPositionsRequest _plain = new();

    public static TheoryData<LogbookCaller> Refused() =>
        [LogbookCaller.Anonymous, LogbookCaller.Guest, LogbookCaller.Lookout, LogbookCaller.Crew, LogbookCaller.Editor];

    [Theory]
    [MemberData(nameof(Refused))]
    public async Task OnlyTheOwnerMayProcessOrReadTheLastRunAndNothingRunsForAnyoneElse(LogbookCaller caller)
    {
        ProcessHarness harness = new();
        await harness.SeedAsync();
        ProcessApi api = ApiFor(harness);

        Result<ProcessRunResponse> ran = await api.RunAsync(LogbookApiFixture.As(caller), _plain, None);
        Result<ProcessLastResponse> last = await api.LastAsync(LogbookApiFixture.As(caller), None);

        Assert.Equal(ErrorKind.Forbidden, ran.Error!.Kind);
        Assert.Equal(ErrorKind.Forbidden, last.Error!.Kind);
        Assert.Empty(((InMemoryAuditLog)harness.Audit).Entries);
        Assert.Null((await harness.RunStore.GetAsync(Vessels.Nasha, None)).Value);
    }

    [Fact]
    public async Task TheOwnerRunsItAndTheAuditEntryCarriesTheOwnersId()
    {
        ProcessHarness harness = new();
        await harness.SeedAsync();
        NashaPrincipal owner = LogbookApiFixture.Owner;

        Result<ProcessRunResponse> ran = await ApiFor(harness).RunAsync(owner, _plain, None);

        Assert.True(ran.IsSuccess, ran.Error?.Message);
        AuditEntry entry = Assert.Single(((InMemoryAuditLog)harness.Audit).Entries, audit => audit.Action == AuditActions.TrackingProcessRun);
        Assert.Equal(owner.User!.Value, entry.Actor);
        Assert.Contains("source:button", entry.ChangedFields);
        Assert.DoesNotContain(((InMemoryAuditLog)harness.Audit).Entries, audit => audit.Action == AuditActions.TrackingProcessRebuild);
    }

    [Fact]
    public async Task ARebuildWithoutAConfirmIsA400OnTheConfirmFieldAndRunsNothing()
    {
        ProcessHarness harness = new();
        await harness.SeedAsync();

        Result<ProcessRunResponse> ran = await ApiFor(harness).RunAsync(LogbookApiFixture.Owner, new ProcessPositionsRequest(Rebuild: true), None);

        Assert.Equal(ErrorKind.Validation, ran.Error!.Kind);
        Assert.Contains("confirm", ran.Error.FieldErrors!.Keys);
        Assert.Empty(((InMemoryAuditLog)harness.Audit).Entries);
        Assert.Empty((await harness.Segments.ListAsync(Vessels.Nasha, new SegmentRange(), None)).Value);
    }

    [Fact]
    public async Task AConfirmedRebuildRunsAndIsAuditedAsARebuildByTheOwner()
    {
        ProcessHarness harness = new();
        await harness.SeedAsync();
        NashaPrincipal owner = LogbookApiFixture.Owner;

        Result<ProcessRunResponse> ran = await ApiFor(harness).RunAsync(owner, new ProcessPositionsRequest(Rebuild: true, Confirm: true), None);

        Assert.True(ran.IsSuccess, ran.Error?.Message);
        AuditEntry entry = Assert.Single(((InMemoryAuditLog)harness.Audit).Entries, audit => audit.Action == AuditActions.TrackingProcessRebuild);
        Assert.Equal(owner.User!.Value, entry.Actor);
    }

    [Fact]
    public async Task ARequestWithNoBodyIsAValidationError()
    {
        ProcessHarness harness = new();

        Result<ProcessRunResponse> ran = await ApiFor(harness).RunAsync(LogbookApiFixture.Owner, null, None);

        Assert.Equal(ErrorKind.Validation, ran.Error!.Kind);
    }

    [Fact]
    public async Task ALiveRunAnswersBusyAndAnExpiredOneIsTakenOver()
    {
        ProcessHarness harness = new();
        await harness.SeedAsync();
        DateTimeOffset started = harness.Time.GetUtcNow();
        await harness.RunStore.TryWriteAsync(
            Vessels.Nasha, new TrackingRun(Vessels.Nasha, ProcessRunState.Running) { StartedAt = started, LeaseUntil = started.AddMinutes(5) }, null, None);
        ProcessApi api = ApiFor(harness);

        Result<ProcessRunResponse> busy = await api.RunAsync(LogbookApiFixture.Owner, _plain, None);
        Result<ProcessLastResponse> whileLive = await api.LastAsync(LogbookApiFixture.Owner, None);
        harness.Time.Advance(TimeSpan.FromMinutes(6));
        Result<ProcessLastResponse> afterExpiry = await api.LastAsync(LogbookApiFixture.Owner, None);
        Result<ProcessRunResponse> taken = await api.RunAsync(LogbookApiFixture.Owner, _plain, None);

        Assert.Equal(ErrorKind.Busy, busy.Error!.Kind);
        Assert.Equal(409, ApiProblems.StatusCodeFor(busy.Error, signedIn: true));
        Assert.True(whileLive.Value.Running);
        Assert.False(afterExpiry.Value.Running);
        Assert.True(taken.IsSuccess);
    }

    [Fact]
    public async Task TheAnswerIsCountsAndPlainWordsNeverAPositionOrAZone()
    {
        ProcessHarness harness = new();
        await harness.SeedAsync();

        Result<ProcessRunResponse> ran = await ApiFor(harness).RunAsync(LogbookApiFixture.Owner, _plain, None);
        Result<ProcessLastResponse> last = await ApiFor(harness).LastAsync(LogbookApiFixture.Owner, None);

        string text = JsonSerializer.Serialize(ran.Value) + JsonSerializer.Serialize(last.Value);
        Assert.Equal("Done: 1 leg and 2 stays; stats updated.", ran.Value.Message);
        foreach (string forbidden in new[] { "Hidden Berth Alpha", "40.123456", "70.654321", "latitude", "longitude", "NashaApp", "--rebuild" })
        {
            Assert.DoesNotContain(forbidden, text, StringComparison.OrdinalIgnoreCase);
        }
    }

    [Fact]
    public async Task AnEmptyLogSaysThereIsNothingToProcess()
    {
        ProcessHarness harness = new();

        Result<ProcessRunResponse> ran = await ApiFor(harness).RunAsync(LogbookApiFixture.Owner, _plain, None);

        Assert.Equal(ProcessRunner.NoPositionsMessage, ran.Value.Message);
        Assert.Equal("skipped", ran.Value.Status);
    }

    [Fact]
    public async Task WhenTheBudgetRunsOutTheAnswerSaysAfterWhichStepWithoutDeveloperWords()
    {
        ProcessHarness harness = new(processOptions: new ProcessOptions { RunBudgetSeconds = ProcessOptions.MinRunBudgetSeconds });
        await harness.SeedAsync();
        DateTimeOffset started = harness.Time.GetUtcNow();
        ProcessRunSummary stopped = new(
            ProcessRunStatus.Stopped,
            started,
            started,
            "Stopped after step 1; run the rest with NashaApp tracking process and tracking stats.",
            [
                new ProcessStepSummary(ProcessRunner.PassageLogStep, ProcessStepStatus.Done, "x", new Dictionary<string, int> { ["legs"] = 1 }),
                new ProcessStepSummary(ProcessRunner.LifetimeStatsStep, ProcessStepStatus.NotRun, "Not started.", new Dictionary<string, int>()),
            ]);

        string words = ProcessApi.Words(stopped);

        Assert.StartsWith("Stopped after step 1 of 2 because the time ran out.", words, StringComparison.Ordinal);
        Assert.DoesNotContain("NashaApp", words, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AFailedStepNamesTheStepAndKeepsTheStepsOwnWordsOut()
    {
        ProcessHarness harness = new();
        await harness.SeedAsync();
        await harness.Segments.UpsertAsync(Vessels.Nasha, [SegmentStoreContract.Make(-5000, version: "old")], None);

        Result<ProcessRunResponse> ran = await ApiFor(harness).RunAsync(LogbookApiFixture.Owner, _plain, None);

        Assert.Equal("failed", ran.Value.Status);
        Assert.StartsWith("Failed at step 1 (Passage log). Nothing was changed.", ran.Value.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("--rebuild", ran.Value.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TheLastRunSaysQueuedAndTheDelayInWords()
    {
        ProcessHarness harness = new();
        await harness.Requests.RequestAsync(Vessels.Nasha, None);
        ProcessApi api = ApiFor(harness);

        ProcessLastResponse before = (await api.LastAsync(LogbookApiFixture.Owner, None)).Value;

        Assert.True(before.Requested);
        Assert.Null(before.Last);
        Assert.Equal("The next run starts about 5 minutes after new positions arrive.", before.NextRun);
        Assert.Equal("The next run starts about 1 minute after new positions arrive.", ProcessApi.NextRunWords(1));
    }
}

public sealed class ProcessHostFacts
{
    private const string Process = "/api/tracking/process";

    private const string Last = "/api/tracking/process/last";

    private static async Task<WebApplication> StartAsync()
    {
        Result<WebApplication> built = NashaWeb.Program.TryBuild(
            ["--Nasha:Environment=Local", "--Nasha:SiteRoot=/nonexistent-nasha-site"],
            builder => builder.WebHost.UseTestServer());
        Assert.True(built.IsSuccess, built.Error?.Message);
        await built.Value.StartAsync();
        return built.Value;
    }

    private static HttpClient ClientFor(WebApplication app, string? devUser)
    {
        HttpClient client = new(app.GetTestServer().CreateHandler()) { BaseAddress = new Uri("http://localhost") };
        if (devUser is not null)
        {
            client.DefaultRequestHeaders.Add("Cookie", $"nasha_dev_user={devUser}");
        }

        return client;
    }

    private static StringContent Json(string json) => new(json, Encoding.UTF8, "application/json");

    private static string Big() => $"{{\"rebuild\":false,\"padding\":\"{new string('x', ProcessRoutes.MaxRequestBytes + 10)}\"}}";

    // ---- NashaWeb

    [Theory]
    [InlineData(null, HttpStatusCode.Unauthorized)]
    [InlineData("crew", HttpStatusCode.Forbidden)]
    [InlineData("lookout", HttpStatusCode.Forbidden)]
    [InlineData("editor", HttpStatusCode.Forbidden)]
    [InlineData("owner", HttpStatusCode.OK)]
    public async Task NashaWebOnlyTheOwnerProcessesAndReadsTheLastRunBothNoStore(string? devUser, HttpStatusCode expected)
    {
        await using WebApplication app = await StartAsync();
        using HttpClient client = ClientFor(app, devUser);

        using HttpResponseMessage post = await client.PostAsync(Process, Json("{\"rebuild\":false,\"confirm\":false}"));
        using HttpResponseMessage get = await client.GetAsync(Last);

        Assert.Equal(expected, post.StatusCode);
        Assert.Equal(expected, get.StatusCode);
        Assert.True(post.Headers.CacheControl?.NoStore);
        Assert.True(get.Headers.CacheControl?.NoStore);
    }

    [Fact]
    public async Task NashaWebARebuildWithoutAConfirmIsA400AndTheRoleIsCheckedBeforeTheBody()
    {
        await using WebApplication app = await StartAsync();
        using HttpClient owner = ClientFor(app, "owner");
        using HttpClient editor = ClientFor(app, "editor");

        using HttpResponseMessage noConfirm = await owner.PostAsync(Process, Json("{\"rebuild\":true,\"confirm\":false}"));
        using HttpResponseMessage tooBig = await owner.PostAsync(Process, Json(Big()));
        using HttpResponseMessage editorBig = await editor.PostAsync(Process, Json(Big()));
        using HttpResponseMessage notJson = await owner.PostAsync(Process, new StringContent("rebuild", Encoding.UTF8, "text/plain"));

        Assert.Equal(HttpStatusCode.BadRequest, noConfirm.StatusCode);
        Assert.Contains("confirm", await noConfirm.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, tooBig.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, editorBig.StatusCode);
        Assert.Equal(HttpStatusCode.UnsupportedMediaType, notJson.StatusCode);
    }

    [Fact]
    public async Task NashaWebALiveRunIsA409WithAProblemBody()
    {
        await using WebApplication app = await StartAsync();
        using HttpClient owner = ClientFor(app, "owner");
        IProcessRunStore store = app.Services.GetRequiredService<IProcessRunStore>();
        DateTimeOffset now = DateTimeOffset.UtcNow;
        Result<bool> written = await store.TryWriteAsync(
            Vessels.Nasha, new TrackingRun(Vessels.Nasha, ProcessRunState.Running) { StartedAt = now, LeaseUntil = now.AddMinutes(5) }, null, CancellationToken.None);
        Assert.True(written.Value);

        using HttpResponseMessage response = await owner.PostAsync(Process, Json("{\"rebuild\":false,\"confirm\":false}"));
        using HttpResponseMessage last = await owner.GetAsync(Last);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Contains("already running", await response.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        Assert.Contains("\"running\":true", await last.Content.ReadAsStringAsync(), StringComparison.Ordinal);
    }

    // ---- Passage visibility (S5), both hosts

    private const string Visibility = "/api/tracking/passages/segment:nasha:leg:1/visibility";

    [Theory]
    [InlineData(null, HttpStatusCode.Unauthorized)]
    [InlineData("crew", HttpStatusCode.Forbidden)]
    [InlineData("lookout", HttpStatusCode.Forbidden)]
    [InlineData("editor", HttpStatusCode.Forbidden)]
    [InlineData("owner", HttpStatusCode.NotFound)]
    public async Task NashaWebOnlyTheOwnerReachesThePassageVisibilityCallAndAnUnknownPassageIs404(string? devUser, HttpStatusCode expected)
    {
        await using WebApplication app = await StartAsync();
        using HttpClient client = ClientFor(app, devUser);

        using HttpResponseMessage put = await client.PutAsync(Visibility, Json("{\"visible\":false}"));

        Assert.Equal(expected, put.StatusCode);
        Assert.True(put.Headers.CacheControl?.NoStore);
    }

    [Fact]
    public async Task NashaWebTheVisibilityRoleIsCheckedBeforeTheBodyAndABadBodyIs400413Or415()
    {
        await using WebApplication app = await StartAsync();
        using HttpClient owner = ClientFor(app, "owner");
        using HttpClient crew = ClientFor(app, "crew");
        string big = $"{{\"visible\":false,\"padding\":\"{new string('x', PassageVisibilityRoutes.MaxRequestBytes + 10)}\"}}";

        using HttpResponseMessage crewBig = await crew.PutAsync(Visibility, Json(big));
        using HttpResponseMessage ownerBig = await owner.PutAsync(Visibility, Json(big));
        using HttpResponseMessage empty = await owner.PutAsync(Visibility, Json("{}"));
        using HttpResponseMessage notJson = await owner.PutAsync(Visibility, new StringContent("hide", Encoding.UTF8, "text/plain"));

        Assert.Equal(HttpStatusCode.Forbidden, crewBig.StatusCode);
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, ownerBig.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, empty.StatusCode);
        Assert.Equal(HttpStatusCode.UnsupportedMediaType, notJson.StatusCode);
    }

    [Theory]
    [MemberData(nameof(FnVisibilityCallers))]
    public async Task NashaFnOnlyTheOwnerReachesThePassageVisibilityCall(Role? role, int expected)
    {
        using ApiHarness harness = new();
        SetPassageVisibility trigger = new(harness.Get<PrincipalReader>(), harness.Get<PassageVisibilityApi>());
        DefaultHttpContext context = Context("PUT", role, "{\"visible\":false}");

        IActionResult result = await trigger.Run(context.Request, "segment:nasha:leg:1", CancellationToken.None);

        Assert.Equal(expected, StatusOf(result));
        Assert.Equal("no-store", context.Response.Headers.CacheControl.ToString());
    }

    [Fact]
    public async Task NashaFnTheVisibilityRoleIsCheckedBeforeTheBodyAndABadBodyIs400Or413()
    {
        using ApiHarness harness = new();
        SetPassageVisibility trigger = new(harness.Get<PrincipalReader>(), harness.Get<PassageVisibilityApi>());
        string big = $"{{\"visible\":false,\"padding\":\"{new string('x', PassageVisibilityRoutes.MaxRequestBytes + 10)}\"}}";

        IActionResult crewBig = await trigger.Run(Context("PUT", Role.Crew, big).Request, "segment:nasha:leg:1", CancellationToken.None);
        IActionResult editorBig = await trigger.Run(Context("PUT", Role.Editor, big).Request, "segment:nasha:leg:1", CancellationToken.None);
        IActionResult ownerBig = await trigger.Run(Context("PUT", Role.Owner, big).Request, "segment:nasha:leg:1", CancellationToken.None);
        IActionResult ownerEmpty = await trigger.Run(Context("PUT", Role.Owner, "{}").Request, "segment:nasha:leg:1", CancellationToken.None);

        Assert.Equal(403, StatusOf(crewBig));
        Assert.Equal(403, StatusOf(editorBig));
        Assert.Equal(413, StatusOf(ownerBig));
        Assert.Equal(400, StatusOf(ownerEmpty));
    }

    public static TheoryData<Role?, int> FnVisibilityCallers() => new()
    {
        { null, 401 },
        { Role.Guest, 403 },
        { Role.Lookout, 403 },
        { Role.Crew, 403 },
        { Role.Editor, 403 },
        { Role.Owner, 404 },
    };

    // ---- Stay kind (S3, open item #75), both hosts

    private const string StayKind = "/api/tracking/stays/segment:nasha:stay:1/kind";

    [Theory]
    [InlineData(null, HttpStatusCode.Unauthorized)]
    [InlineData("crew", HttpStatusCode.Forbidden)]
    [InlineData("lookout", HttpStatusCode.Forbidden)]
    [InlineData("editor", HttpStatusCode.Forbidden)]
    [InlineData("owner", HttpStatusCode.NotFound)]
    public async Task NashaWebOnlyTheOwnerReachesTheStayKindCallAndAnUnknownStayIs404(string? devUser, HttpStatusCode expected)
    {
        await using WebApplication app = await StartAsync();
        using HttpClient client = ClientFor(app, devUser);

        using HttpResponseMessage put = await client.PutAsync(StayKind, Json("{\"kind\":\"Anchor\"}"));

        Assert.Equal(expected, put.StatusCode);
        Assert.True(put.Headers.CacheControl?.NoStore);
    }

    [Fact]
    public async Task NashaWebTheStayKindRoleIsCheckedBeforeTheBodyAndABadBodyIs400413Or415()
    {
        await using WebApplication app = await StartAsync();
        using HttpClient owner = ClientFor(app, "owner");
        using HttpClient crew = ClientFor(app, "crew");
        string big = $"{{\"kind\":\"Anchor\",\"padding\":\"{new string('x', StayKindRoutes.MaxRequestBytes + 10)}\"}}";

        using HttpResponseMessage crewBig = await crew.PutAsync(StayKind, Json(big));
        using HttpResponseMessage ownerBig = await owner.PutAsync(StayKind, Json(big));
        using HttpResponseMessage empty = await owner.PutAsync(StayKind, Json("{}"));
        using HttpResponseMessage unknownKind = await owner.PutAsync(StayKind, Json("{\"kind\":\"Dock\"}"));
        using HttpResponseMessage notJson = await owner.PutAsync(StayKind, new StringContent("anchor", Encoding.UTF8, "text/plain"));

        Assert.Equal(HttpStatusCode.Forbidden, crewBig.StatusCode);
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, ownerBig.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, empty.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, unknownKind.StatusCode);
        Assert.Equal(HttpStatusCode.UnsupportedMediaType, notJson.StatusCode);
    }

    [Theory]
    [MemberData(nameof(FnVisibilityCallers))]
    public async Task NashaFnOnlyTheOwnerReachesTheStayKindCall(Role? role, int expected)
    {
        using ApiHarness harness = new();
        SetStayKind trigger = new(harness.Get<PrincipalReader>(), harness.Get<StayKindApi>());
        DefaultHttpContext context = Context("PUT", role, "{\"kind\":\"Anchor\"}");

        IActionResult result = await trigger.Run(context.Request, "segment:nasha:stay:1", CancellationToken.None);

        Assert.Equal(expected, StatusOf(result));
        Assert.Equal("no-store", context.Response.Headers.CacheControl.ToString());
    }

    [Fact]
    public async Task NashaFnTheStayKindRoleIsCheckedBeforeTheBodyAndABadBodyIs400Or413()
    {
        using ApiHarness harness = new();
        SetStayKind trigger = new(harness.Get<PrincipalReader>(), harness.Get<StayKindApi>());
        string big = $"{{\"kind\":\"Anchor\",\"padding\":\"{new string('x', StayKindRoutes.MaxRequestBytes + 10)}\"}}";

        IActionResult crewBig = await trigger.Run(Context("PUT", Role.Crew, big).Request, "segment:nasha:stay:1", CancellationToken.None);
        IActionResult ownerBig = await trigger.Run(Context("PUT", Role.Owner, big).Request, "segment:nasha:stay:1", CancellationToken.None);
        IActionResult ownerEmpty = await trigger.Run(Context("PUT", Role.Owner, "{}").Request, "segment:nasha:stay:1", CancellationToken.None);

        Assert.Equal(403, StatusOf(crewBig));
        Assert.Equal(413, StatusOf(ownerBig));
        Assert.Equal(400, StatusOf(ownerEmpty));
    }

    // ---- NashaFn triggers

    private static DefaultHttpContext Context(string method, Role? role, string? body = null, string contentType = "application/json")
    {
        DefaultHttpContext context = new();
        if (role is { } held)
        {
            string id = ApiHarness.Key(ApiHarness.OwnerId).Value;
            context.Request.Headers[ClientPrincipalHeader.Name] = ClientPrincipalHeader.Encode(SignInProviders.Entra, id, id, [held]);
        }

        context.Request.Method = method;
        if (body is not null)
        {
            context.Request.ContentType = contentType;
            context.Request.Body = new MemoryStream(Encoding.UTF8.GetBytes(body));
        }

        return context;
    }

    private static int? StatusOf(IActionResult result) => (result as ObjectResult)?.StatusCode ?? (result as StatusCodeResult)?.StatusCode;

    public static TheoryData<Role?, int> FnCallers() => new()
    {
        { null, 401 },
        { Role.Guest, 403 },
        { Role.Lookout, 403 },
        { Role.Crew, 403 },
        { Role.Editor, 403 },
        { Role.Owner, 200 },
    };

    [Theory]
    [MemberData(nameof(FnCallers))]
    public async Task NashaFnOnlyTheOwnerProcessesAndReadsTheLastRunBothNoStore(Role? role, int expected)
    {
        using ApiHarness harness = new();
        DefaultHttpContext post = Context("POST", role, "{\"rebuild\":false,\"confirm\":false}");
        DefaultHttpContext get = Context("GET", role);
        ProcessPositions trigger = new(harness.Get<PrincipalReader>(), harness.Get<ProcessApi>());
        GetLastProcessRun lastTrigger = new(harness.Get<PrincipalReader>(), harness.Get<ProcessApi>());

        IActionResult posted = await trigger.Run(post.Request, CancellationToken.None);
        IActionResult read = await lastTrigger.Run(get.Request, CancellationToken.None);

        Assert.Equal(expected, StatusOf(posted));
        Assert.Equal(expected, StatusOf(read));
        Assert.Equal("no-store", post.Response.Headers.CacheControl.ToString());
        Assert.Equal("no-store", get.Response.Headers.CacheControl.ToString());
    }

    [Fact]
    public async Task NashaFnTheRoleIsCheckedBeforeTheBodyAndARebuildNeedsAConfirm()
    {
        using ApiHarness harness = new();
        ProcessPositions trigger = new(harness.Get<PrincipalReader>(), harness.Get<ProcessApi>());

        IActionResult editorBig = await trigger.Run(Context("POST", Role.Editor, Big()).Request, CancellationToken.None);
        IActionResult ownerBig = await trigger.Run(Context("POST", Role.Owner, Big()).Request, CancellationToken.None);
        IActionResult noConfirm = await trigger.Run(Context("POST", Role.Owner, "{\"rebuild\":true,\"confirm\":false}").Request, CancellationToken.None);
        IActionResult notJson = await trigger.Run(Context("POST", Role.Owner, "rebuild", "text/plain").Request, CancellationToken.None);

        Assert.Equal(403, StatusOf(editorBig));
        Assert.Equal(413, StatusOf(ownerBig));
        Assert.Equal(400, StatusOf(noConfirm));
        Assert.Equal(400, StatusOf(notJson));
    }

    [Fact]
    public async Task NashaFnALiveRunIsA409()
    {
        using ApiHarness harness = new();
        DateTimeOffset now = DateTimeOffset.UtcNow;
        await harness.Get<IProcessRunStore>().TryWriteAsync(
            Vessels.Nasha, new TrackingRun(Vessels.Nasha, ProcessRunState.Running) { StartedAt = now, LeaseUntil = now.AddMinutes(5) }, null, CancellationToken.None);
        ProcessPositions trigger = new(harness.Get<PrincipalReader>(), harness.Get<ProcessApi>());

        IActionResult result = await trigger.Run(Context("POST", Role.Owner, "{\"rebuild\":false,\"confirm\":false}").Request, CancellationToken.None);

        Assert.Equal(409, StatusOf(result));
    }

    [Fact]
    public void EverySiteRoleRouteRuleForTheProcessRoutesIsOwnerOnly()
    {
        string config = File.ReadAllText(SiteFiles.ResolveSiteRoot("../../Webs/NashaSite/public/staticwebapp.config.json"));
        using JsonDocument document = JsonDocument.Parse(config);
        JsonElement rule = document.RootElement.GetProperty("routes").EnumerateArray()
            .Single(route => route.GetProperty("route").GetString() == "/api/tracking/process*");

        Assert.Equal(["owner"], rule.GetProperty("allowedRoles").EnumerateArray().Select(role => role.GetString()));
    }
}
