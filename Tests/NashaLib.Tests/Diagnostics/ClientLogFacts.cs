/*
 * Module Name
 *
 *      ClientLogFacts.cs
 *
 * Abstract
 *
 *      POST /api/client-log (decision #73): who may report, the allow-lists and patterns that keep free text and
 *      private data out, the per-instance limits, the fixed log line, and the Functions trigger's answers.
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
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Infrastructure;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Testing;
using NashaApi.Apis;
using NashaApi.Helpers;
using NashaFn.Apis.Http;
using NashaLib.Common;
using Xunit;
using F = NashaLib.Tests.LogbookApiFixture;

namespace NashaLib.Tests;

public class ClientLogFacts
{
    private static readonly JsonSerializerOptions _web = new(JsonSerializerDefaults.Web);

    private sealed record Rig(ClientLogApi Api, FakeLogger<ClientLogApi> Log, FixedTimeProvider Clock);

    private static Rig CreateRig()
    {
        var clock = new FixedTimeProvider(F.Now);
        var log = new FakeLogger<ClientLogApi>();
        return new Rig(new ClientLogApi(new RoleGuard(), clock, TestRateLimiter.New(), log), log, clock);
    }

    private static ClientLogRequest Valid() => new()
    {
        Event = "upload.failed",
        Step = "block",
        Operation = "POST /api/vessels/{vesselId}/projects/{projectId}/notes/{noteId}/attachments",
        Status = 403,
        ErrorCode = "AuthorizationPermissionMismatch",
        ErrorName = "RestError",
        BlockIndex = 2,
        BlockCount = 5,
        Bytes = 4_194_304,
        Attempt = 3,
        DurationMs = 1200,
        Page = "/logbook/project",
        Reference = "0123456789ab",
        Fingerprint = "deadbeef",
        ContentType = "application/pdf",
        Browser = "safari",
        Os = "ios",
        ServerTiming = true,
        ColdStart = false,
        Online = true,
    };

    [Fact]
    public void AValidReportIsLoggedWithNamedPropertiesAndNothingElse()
    {
        var rig = CreateRig();

        var result = rig.Api.Record(F.Editor, Valid());

        Assert.Equal(ClientLogOutcome.Recorded, result.Value);
        var record = Assert.Single(rig.Log.Collector.GetSnapshot());
        Assert.Equal(LogLevel.Warning, record.Level);
        Assert.StartsWith("ClientEvent upload.failed step block ", record.Message, StringComparison.Ordinal);
        Assert.Contains("errorCode AuthorizationPermissionMismatch", record.Message, StringComparison.Ordinal);
        Assert.Contains("block 2 of 5", record.Message, StringComparison.Ordinal);
        Assert.Contains("reference 0123456789ab", record.Message, StringComparison.Ordinal);
        // The named properties are what KQL filters on (customDimensions).
        var names = record.StructuredState!.Select(pair => pair.Key).ToHashSet(StringComparer.Ordinal);
        Assert.Contains("ErrorCode", names);
        Assert.Contains("BlockIndex", names);
        Assert.Contains("Reference", names);
        // No identity of the caller is logged.
        Assert.DoesNotContain(F.EditorId.ToString("D"), record.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData(LogbookCaller.Owner)]
    [InlineData(LogbookCaller.Editor)]
    [InlineData(LogbookCaller.Crew)]
    [InlineData(LogbookCaller.Lookout)]
    public void EverySiteRoleMayReport(LogbookCaller caller)
    {
        var rig = CreateRig();

        Assert.True(rig.Api.Record(F.As(caller), Valid()).IsSuccess);
    }

    [Fact]
    public void ANotSignedInCallerIsRefusedAndNothingIsLogged()
    {
        var rig = CreateRig();

        var result = rig.Api.Record(F.As(LogbookCaller.Anonymous), Valid());

        Assert.Equal(ErrorKind.Forbidden, result.Error!.Kind);
        Assert.Empty(rig.Log.Collector.GetSnapshot());
    }

    [Fact]
    public void ASignedInPersonWithoutARoleIsRefused()
    {
        var rig = CreateRig();

        var result = rig.Api.Record(F.As(LogbookCaller.Guest), Valid());

        Assert.Equal(ErrorKind.Forbidden, result.Error!.Kind);
        Assert.Empty(rig.Log.Collector.GetSnapshot());
    }

    [Theory]
    [InlineData("event", "made.up")]
    [InlineData("event", null)]
    [InlineData("step", "free text from the page")]
    [InlineData("operation", "POST /api/vessels/nasha/projects?token=abc")]
    [InlineData("operation", "POST /api/x\nforged line")]
    [InlineData("errorCode", "navin@example.com")]
    [InlineData("errorName", "Some error with spaces")]
    [InlineData("page", "/logbook/project?id=1234")]
    [InlineData("page", "/logbook#fragment")]
    [InlineData("page", "https://evil.example/")]
    [InlineData("reference", "not-hex")]
    [InlineData("fingerprint", "1234")]
    [InlineData("contentType", "image/heic")]
    [InlineData("browser", "Mozilla/5.0 (iPhone)")]
    [InlineData("os", "iOS 17.2 on Navin's phone")]
    public void AnythingOutsideTheAllowListsAndPatternsIsRefusedWithoutEchoingIt(string field, string? value)
    {
        var rig = CreateRig();
        var request = field switch
        {
            "event" => Valid() with { Event = value },
            "step" => Valid() with { Step = value },
            "operation" => Valid() with { Operation = value },
            "errorCode" => Valid() with { ErrorCode = value },
            "errorName" => Valid() with { ErrorName = value },
            "page" => Valid() with { Page = value },
            "reference" => Valid() with { Reference = value },
            "fingerprint" => Valid() with { Fingerprint = value },
            "contentType" => Valid() with { ContentType = value },
            "browser" => Valid() with { Browser = value },
            "os" => Valid() with { Os = value },
            _ => throw new ArgumentOutOfRangeException(nameof(field)),
        };

        var result = rig.Api.Record(F.Editor, request);

        Assert.Equal(ErrorKind.Validation, result.Error!.Kind);
        Assert.Contains(field, result.Error!.FieldErrors!.Keys);
        Assert.DoesNotContain(value ?? "\0", result.Error!.Message, StringComparison.Ordinal);
        Assert.Empty(rig.Log.Collector.GetSnapshot());
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(600)]
    public void ANumberOutsideItsRangeIsRefused(int status)
    {
        var rig = CreateRig();

        Assert.True(rig.Api.Record(F.Editor, Valid() with { Status = status }).IsFailure);
    }

    [Fact]
    public void NumbersSittingOnTheirLimitsAreAccepted()
    {
        var rig = CreateRig();
        var edge = Valid() with { Status = 599, BlockIndex = 100_000, Bytes = 10_000_000_000, Attempt = 100, DurationMs = 86_400_000 };

        Assert.True(rig.Api.Record(F.Editor, edge).IsSuccess);
        Assert.True(rig.Api.Record(F.Editor, Valid() with { Status = 0, BlockIndex = 0, Bytes = 0, Attempt = 0, DurationMs = 0 }).IsSuccess);
        Assert.True(rig.Api.Record(F.Editor, Valid() with { Bytes = 10_000_000_001 }).IsFailure);
        Assert.True(rig.Api.Record(F.Editor, Valid() with { BlockIndex = 100_001 }).IsFailure);
    }

    [Fact]
    public void AMissingBodyIsRefused()
    {
        var rig = CreateRig();

        Assert.Equal(ErrorKind.Validation, rig.Api.Record(F.Editor, null).Error!.Kind);
    }

    [Fact]
    public void AMinimalReportWithOnlyAnEventIsAccepted()
    {
        var rig = CreateRig();

        Assert.True(rig.Api.Record(F.Crew, new ClientLogRequest { Event = "page.error" }).IsSuccess);
    }

    [Fact]
    public void OneCallerIsLimitedPerWindowAndAnotherIsNot()
    {
        var rig = CreateRig();
        for (var reportIdx = 0; reportIdx < ClientLogApi.PerCallerLimit; reportIdx++)
        {
            Assert.Equal(ClientLogOutcome.Recorded, rig.Api.Record(F.Editor, Valid()).Value);
        }

        Assert.Equal(ClientLogOutcome.RateLimited, rig.Api.Record(F.Editor, Valid()).Value);
        Assert.Equal(ClientLogOutcome.Recorded, rig.Api.Record(F.Owner, Valid()).Value);
        Assert.Equal(ClientLogApi.PerCallerLimit + 1, rig.Log.Collector.Count);
    }

    [Fact]
    public void EveryoneTogetherIsLimitedPerWindow()
    {
        var rig = CreateRig();
        var logged = 0;
        for (var callerIdx = 0; callerIdx < ClientLogApi.TotalLimit * 2; callerIdx++)
        {
            var caller = ApiHarness.SignedIn(Guid.NewGuid(), Role.Crew);
            logged += rig.Api.Record(caller, Valid()).Value == ClientLogOutcome.Recorded ? 1 : 0;
        }

        Assert.Equal(ClientLogApi.TotalLimit, logged);
    }

    [Fact]
    public void TheLimitResetsWhenTheWindowPassesAndSurvivesTheClockGoingBackwards()
    {
        var rig = CreateRig();
        for (var reportIdx = 0; reportIdx < ClientLogApi.PerCallerLimit; reportIdx++)
        {
            rig.Api.Record(F.Editor, Valid());
        }

        // Just inside the window: still limited.
        rig.Clock.Now = F.Now + RateLimitPolicies.ClientLog.Window - TimeSpan.FromMilliseconds(1);
        Assert.Equal(ClientLogOutcome.RateLimited, rig.Api.Record(F.Editor, Valid()).Value);

        // Exactly one window on: a fresh count.
        rig.Clock.Now = F.Now + RateLimitPolicies.ClientLog.Window;
        Assert.Equal(ClientLogOutcome.Recorded, rig.Api.Record(F.Editor, Valid()).Value);

        // A clock that jumped back starts a new window rather than locking everyone out.
        rig.Clock.Now = F.Now - TimeSpan.FromHours(1);
        Assert.Equal(ClientLogOutcome.Recorded, rig.Api.Record(F.Editor, Valid()).Value);
    }

    [Fact]
    public void ARefusedReportDoesNotUseUpTheLimit()
    {
        var rig = CreateRig();
        for (var reportIdx = 0; reportIdx < ClientLogApi.PerCallerLimit * 2; reportIdx++)
        {
            rig.Api.Record(F.Editor, Valid() with { Event = "nope" });
        }

        Assert.Equal(ClientLogOutcome.Recorded, rig.Api.Record(F.Editor, Valid()).Value);
    }

    // ---- The Functions trigger ----

    private static async Task<(int Status, HttpContext Context)> RunTriggerAsync(Rig rig, LogbookCaller caller, string? body, string contentType = "application/json")
    {
        var context = new DefaultHttpContext();
        var principal = F.As(caller);
        if (principal.User is { } user)
        {
            context.Request.Headers[ClientPrincipalHeader.Name] =
                ClientPrincipalHeader.Encode(SignInProviders.Entra, user.Value, user.Value, principal.Roles);
        }

        if (body is not null)
        {
            context.Request.ContentType = contentType;
            context.Request.Body = new MemoryStream(Encoding.UTF8.GetBytes(body));
        }

        var reader = new PrincipalReader(Microsoft.Extensions.Options.Options.Create(new NashaOptions { Environment = NashaEnvironment.Prod }));
        var result = await new ClientLog(reader, rig.Api).Run(context.Request, CancellationToken.None);
        return (Assert.IsAssignableFrom<IStatusCodeActionResult>(result).StatusCode ?? 200, context);
    }

    [Fact]
    public async Task TheTriggerAnswers204WithNoBodyAndNoStore()
    {
        var rig = CreateRig();

        var (status, context) = await RunTriggerAsync(rig, LogbookCaller.Crew, JsonSerializer.Serialize(Valid(), _web));

        Assert.Equal(204, status);
        Assert.Equal(PerUserResponse.CacheControl, context.Response.Headers.CacheControl.ToString());
        Assert.Single(rig.Log.Collector.GetSnapshot());
    }

    [Fact]
    public async Task TheTriggerAnswers401ForNotSignedInAndNeverReadsTheBody()
    {
        var rig = CreateRig();

        var (status, _) = await RunTriggerAsync(rig, LogbookCaller.Anonymous, JsonSerializer.Serialize(Valid(), _web));

        Assert.Equal(401, status);
        Assert.Empty(rig.Log.Collector.GetSnapshot());
    }

    [Fact]
    public async Task TheTriggerAnswers403ForAGuest()
    {
        var rig = CreateRig();

        var (status, _) = await RunTriggerAsync(rig, LogbookCaller.Guest, JsonSerializer.Serialize(Valid(), _web));

        Assert.Equal(403, status);
    }

    [Fact]
    public async Task TheTriggerRefusesABodyOverItsLimitWith413()
    {
        var rig = CreateRig();
        var padded = JsonSerializer.Serialize(Valid(), _web)[..^1] + ",\"x\":\"" + new string('a', ClientLogApi.MaxRequestBytes) + "\"}";

        var (status, _) = await RunTriggerAsync(rig, LogbookCaller.Editor, padded);

        Assert.Equal(413, status);
        Assert.Empty(rig.Log.Collector.GetSnapshot());
    }

    [Fact]
    public async Task TheTriggerAcceptsABodyExactlyAtItsLimit()
    {
        var rig = CreateRig();
        var json = JsonSerializer.Serialize(new ClientLogRequest { Event = "page.error" }, _web);
        var frame = json[..^1] + ",\"x\":\"\"}";
        var exact = json[..^1] + ",\"x\":\"" + new string('a', ClientLogApi.MaxRequestBytes - frame.Length) + "\"}";
        Assert.Equal(ClientLogApi.MaxRequestBytes, Encoding.UTF8.GetByteCount(exact));

        var (status, _) = await RunTriggerAsync(rig, LogbookCaller.Editor, exact);

        Assert.Equal(204, status);
    }

    [Fact]
    public async Task TheTriggerRefusesANonJsonBodyAndABadValueWith400()
    {
        var rig = CreateRig();

        Assert.Equal(400, (await RunTriggerAsync(rig, LogbookCaller.Editor, "event=upload.failed", "text/plain")).Status);
        Assert.Equal(400, (await RunTriggerAsync(rig, LogbookCaller.Editor, "{\"event\":\"upload.failed\",\"page\":\"/a?b=c\"}")).Status);
        Assert.Empty(rig.Log.Collector.GetSnapshot());
    }

    [Fact]
    public async Task TheTriggerAnswers429WhenTheCallerIsOverTheLimit()
    {
        var rig = CreateRig();
        var body = JsonSerializer.Serialize(Valid(), _web);
        for (var reportIdx = 0; reportIdx < ClientLogApi.PerCallerLimit; reportIdx++)
        {
            await RunTriggerAsync(rig, LogbookCaller.Editor, body);
        }

        Assert.Equal(429, (await RunTriggerAsync(rig, LogbookCaller.Editor, body)).Status);
    }
}
