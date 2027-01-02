/*
 * Module Name
 *
 *      DiagnosticsLogFacts.cs
 *
 * Reference
 *
 *      docs/architecture/common/observability.md section 1
 *
 * Abstract
 *
 *      What the server logs so a failure can be diagnosed from Application
 *      Insights: the ApiOutcome line for every refused or failed call, the
 *      attachment flow's step lines, the trace id header, and that no link,
 *      file name, caption or note text ever reaches a log line.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Testing;
using NashaApi.Apis;
using NashaApi.Helpers;
using NashaLib.Common;
using NashaLib.Logbook;
using Xunit;
using F = NashaLib.Tests.LogbookApiFixture;

namespace NashaLib.Tests;

public class DiagnosticsLogFacts
{
    private static readonly DateTimeOffset _processStart = new(
        2026,
        12,
        9,
        12,
        0,
        0,
        TimeSpan.Zero
    );

    private static CancellationToken None => CancellationToken.None;

    // ---- ApiOutcome ----

    private static (ApiTiming Timing, FakeLogger<ApiTiming> Log) Timing()
    {
        FixedTimeProvider clock = new(_processStart.AddMinutes(10));
        ProcessInfo process = new(_processStart, "instance-1", clock);
        process.TryClaimFirstRequest();
        FakeLogger<ApiTiming> log = new();
        return (new ApiTiming(clock, process, log), log);
    }

    [Fact]
    public void ASuccessfulCallLogsNoOutcome()
    {
        (ApiTiming? timing, FakeLogger<ApiTiming>? log) = Timing();

        timing.Finish(timing.Begin("ListProjects"), 200);
        timing.Finish(timing.Begin("ListProjects"), 204);

        Assert.DoesNotContain(log.Collector.GetSnapshot(), record =>
            record.Message.StartsWith("ApiOutcome", StringComparison.Ordinal)
        );
    }

    [Fact]
    public void AValidationRefusalLogsItsReasonAndFieldNamesAtInformation()
    {
        (ApiTiming? timing, FakeLogger<ApiTiming>? log) = Timing();
        RequestTimer timer = timing.Begin("RequestAttachmentUpload");
        using (timer.MakeCurrent())
        {
            ApiProblems.ToProblemDetails(
                Error.Validation(
                    "sizeBytes",
                    "A photo can be at most 1000000 bytes."
                ),
                signedIn: true
            );
        }

        timing.Finish(timer, 400);

        FakeLogRecord record = Assert.Single(log.Collector.GetSnapshot());
        Assert.Equal(LogLevel.Information, record.Level);
        Assert.Contains(
            "ApiOutcome RequestAttachmentUpload refused status 400 kind Validation fields sizeBytes reason A photo can be at most 1000000 bytes.",
            record.Message,
            StringComparison.Ordinal
        );
        Assert.Equal(
            "sizeBytes",
            record.StructuredState!.Single(pair => pair.Key == "Fields").Value
        );
    }

    [Theory]
    [InlineData(ErrorKind.NotFound, 404, LogLevel.Information, true)]
    [InlineData(ErrorKind.Conflict, 412, LogLevel.Information, true)]
    [InlineData(ErrorKind.Forbidden, 403, LogLevel.Warning, true)]
    [InlineData(ErrorKind.Forbidden, 401, LogLevel.Warning, false)]
    public void EachRefusalKindLogsAtTheLevelThatSuitsIt(
        ErrorKind kind,
        int status,
        LogLevel level,
        bool signedIn
    )
    {
        (ApiTiming? timing, FakeLogger<ApiTiming>? log) = Timing();
        RequestTimer timer = timing.Begin("GetProject");
        using (timer.MakeCurrent())
        {
            ApiProblems.ToProblemDetails(new Error(kind, "Nope."), signedIn);
        }

        timing.Finish(timer, status);

        FakeLogRecord record = Assert.Single(log.Collector.GetSnapshot());
        Assert.Equal(level, record.Level);
        Assert.Contains(
            $"kind {kind} ",
            record.Message,
            StringComparison.Ordinal
        );
    }

    [Fact]
    public void AServerFailureWithNoRefusalLogsAsFailedAtWarning()
    {
        (ApiTiming? timing, FakeLogger<ApiTiming>? log) = Timing();

        timing.Finish(timing.Begin("CompleteAttachmentUpload"), 500);

        FakeLogRecord record = Assert.Single(log.Collector.GetSnapshot());
        Assert.Equal(LogLevel.Warning, record.Level);
        Assert.Contains(
            "ApiOutcome CompleteAttachmentUpload failed status 500 kind None",
            record.Message,
            StringComparison.Ordinal
        );
    }

    [Fact]
    public void ARefusalReasonIsCleanedOfControlCharactersAndTruncated()
    {
        (ApiTiming? timing, FakeLogger<ApiTiming>? log) = Timing();
        RequestTimer timer = timing.Begin("CreateProjectNote");
        using (timer.MakeCurrent())
        {
            ApiProblems.ToProblemDetails(
                Error.Validation(
                    "text",
                    "bad\r\nforged line " + new string('x', 500)
                ),
                signedIn: true
            );
        }

        timing.Finish(timer, 400);

        string message = Assert.Single(log.Collector.GetSnapshot()).Message;
        Assert.DoesNotContain('\n', message);
        Assert.DoesNotContain('\r', message);
        Assert.True(message.Length < 400, message.Length.ToString());
    }

    [Fact]
    public void OnlyTheFirstRefusalOfACallIsKept()
    {
        (ApiTiming? timing, FakeLogger<ApiTiming>? log) = Timing();
        RequestTimer timer = timing.Begin("UpdateProject");
        using (timer.MakeCurrent())
        {
            ApiProblems.ToProblemDetails(
                Error.NotFound("First."),
                signedIn: true
            );
            ApiProblems.ToProblemDetails(
                Error.Validation("title", "Second."),
                signedIn: true
            );
        }

        timing.Finish(timer, 404);

        Assert.Contains(
            "reason First.",
            Assert.Single(log.Collector.GetSnapshot()).Message,
            StringComparison.Ordinal
        );
    }

    [Fact]
    public void BuildingAProblemOutsideATimedCallStillWorks()
    {
        ProblemDetails problem = ApiProblems.ToProblemDetails(
            Error.NotFound("Gone."),
            signedIn: true
        );

        Assert.Equal(404, problem.Status);
    }

    // ---- The trace id header ----

    private sealed class CapturingResponseFeature : HttpResponseFeature
    {
        public List<(
            Func<object, Task> Callback,
            object State
        )> Starting { get; } = [];

        public override void OnStarting(
            Func<object, Task> callback,
            object state
        ) => Starting.Add((callback, state));
    }

    [Fact]
    public async Task TheTraceIdIsOnTheResponseWhenItStartsAndIsTheCurrentActivitysTraceId()
    {
        CapturingResponseFeature feature = new();
        DefaultHttpContext context = new();
        context.Features.Set<IHttpResponseFeature>(feature);
        using ActivitySource source = new ActivitySource("test");
        using ActivityListener listener = new ActivityListener
        {
            ShouldListenTo = _ => true,
            Sample = (ref ActivityCreationOptions<ActivityContext> _) =>
                ActivitySamplingResult.AllData,
        };
        ActivitySource.AddActivityListener(listener);
        using Activity? activity = source.StartActivity("request");

        TraceReference.Expose(context);
        foreach (
            (Func<object, Task>? callback, object? state) in feature.Starting
        )
        {
            await callback(state);
        }

        Assert.Equal(
            activity!.TraceId.ToString(),
            context.Response.Headers[TraceReference.HeaderName].ToString()
        );
        Assert.Equal(
            32,
            context
                .Response.Headers[TraceReference.HeaderName]
                .ToString()
                .Length
        );
    }

    [Fact]
    public void WithoutAnActivityTheAspNetIdentifierIsTheFallback()
    {
        Activity.Current = null;
        DefaultHttpContext context = new() { TraceIdentifier = "fallback-id" };

        Assert.Equal("fallback-id", TraceReference.Of(context));
    }

    [Fact]
    public async Task TheFixed500CarriesTheSameTraceIdInItsBodyAndTheHeaderValueMatches()
    {
        DefaultHttpContext context = new() { TraceIdentifier = "t-1" };
        context.Response.Body = new MemoryStream();

        await UnhandledFailure.WriteAsync(
            context,
            new InvalidOperationException("boom"),
            new FakeLogger<ApiTiming>()
        );

        context.Response.Body.Position = 0;
        string body = await new StreamReader(
            context.Response.Body
        ).ReadToEndAsync();
        Assert.Contains(
            "\"traceId\":\"" + TraceReference.Of(context) + "\"",
            body,
            StringComparison.Ordinal
        );
        Assert.DoesNotContain("boom", body, StringComparison.Ordinal);
    }

    // ---- The attachment flow ----

    private static string BlobOf(string url) =>
        new Uri("http://localhost" + url).AbsolutePath[
            "/api/local-media/".Length..
        ];

    private static Func<string, string?> QueryOf(string url)
    {
        NameValueCollection query = System.Web.HttpUtility.ParseQueryString(
            new Uri("http://localhost" + url).Query
        );
        return name => query[name];
    }

    private static AttachmentRef Ref(LogbookSeed seed, string attachmentId) =>
        new(
            seed.Note.Value.VesselId,
            seed.Note.Value.ProjectId,
            seed.Note.Value.Id,
            attachmentId
        );

    private static IReadOnlyList<string> Messages(F fixture) =>
        [
            .. fixture
                .Logger.Collector.GetSnapshot()
                .Select(record => record.Message),
        ];

    private static async Task<UploadAttachmentResponse> RequestAsync(
        F fixture,
        LogbookSeed seed,
        long size,
        string fileName = "winch.jpg",
        string? caption = null
    )
    {
        UploadAttachmentRequest request = new(
            NoteAttachmentKind.Photo,
            fileName,
            MediaFiles.JpegType,
            size,
            false
        )
        {
            Caption = caption,
        };
        return (
            await fixture.Api.RequestUploadAsync(
                F.Editor,
                new UploadAttachmentCommand(seed.NoteRef, request),
                None
            )
        ).Value;
    }

    private static async Task PutAsync(
        F fixture,
        UploadGrantResponse grant,
        byte[] bytes
    ) =>
        Assert.True(
            (
                await fixture.Media.PutAsync(
                    BlobOf(grant.Url),
                    QueryOf(grant.Url),
                    new MemoryStream(bytes),
                    None
                )
            ).IsSuccess
        );

    [Fact]
    public async Task RequestingAnUploadLogsKindTypeSizeBlocksAndTheLinksLifetimeButNeverTheLinkOrTheName()
    {
        F fixture = new();
        LogbookSeed seed = await fixture.SeedAsync();

        UploadAttachmentResponse requested = await RequestAsync(
            fixture,
            seed,
            900,
            "secret-winch.jpg",
            "Private caption"
        );

        IReadOnlyList<string> messages = Messages(fixture);
        Assert.Contains(messages, message =>
            message.Contains(
                $"UploadRequested attachment {requested.Attachment.Id}",
                StringComparison.Ordinal
            )
            && message.Contains(
                "kind Photo, image/jpeg, 900 bytes, 1 block(s)",
                StringComparison.Ordinal
            )
        );
        Assert.Contains(messages, message =>
            message.Contains(
                $"SasIssued write for attachment {requested.Attachment.Id}, valid {fixture.MediaSettings.UploadUrlMinutes * 60} s",
                StringComparison.Ordinal
            )
        );
        AssertNothingSensitive(
            messages,
            requested.Upload!.Url,
            "secret-winch",
            "Private caption",
            "sig="
        );
    }

    [Fact]
    public async Task ACompletedUploadLogsItsVerifiedSize()
    {
        F fixture = new();
        LogbookSeed seed = await fixture.SeedAsync();
        UploadAttachmentResponse requested = await RequestAsync(
            fixture,
            seed,
            900
        );
        await PutAsync(
            fixture,
            requested.Upload!,
            F.FileBytes(MediaFiles.JpegType, 900)
        );

        await fixture.Api.CompleteUploadAsync(
            F.Editor,
            Ref(seed, requested.Attachment.Id),
            None
        );

        Assert.Contains(Messages(fixture), message =>
            message.Contains("UploadVerified", StringComparison.Ordinal)
            && message.Contains("900 bytes", StringComparison.Ordinal)
        );
    }

    [Fact]
    public async Task ACompleteWithNoBlobLogsTheMissingBlobAtWarning()
    {
        F fixture = new();
        LogbookSeed seed = await fixture.SeedAsync();
        UploadAttachmentResponse requested = await RequestAsync(
            fixture,
            seed,
            900
        );

        Result<ProjectNoteResponse> result =
            await fixture.Api.CompleteUploadAsync(
                F.Editor,
                Ref(seed, requested.Attachment.Id),
                None
            );

        Assert.True(result.IsFailure);
        FakeLogRecord record = Assert.Single(
            fixture.Logger.Collector.GetSnapshot(),
            candidate =>
                candidate.Message.StartsWith(
                    "UploadBlobMissing",
                    StringComparison.Ordinal
                )
        );
        Assert.Equal(LogLevel.Warning, record.Level);
        Assert.Contains(
            "expected 900 bytes",
            record.Message,
            StringComparison.Ordinal
        );
    }

    [Fact]
    public async Task ASizeMismatchLogsExpectedAndActualBytesAndTheRemoval()
    {
        F fixture = new();
        LogbookSeed seed = await fixture.SeedAsync();
        UploadAttachmentResponse requested = await RequestAsync(
            fixture,
            seed,
            900
        );
        await PutAsync(
            fixture,
            requested.Upload!,
            F.FileBytes(MediaFiles.JpegType, 800)
        );

        Result<ProjectNoteResponse> result =
            await fixture.Api.CompleteUploadAsync(
                F.Editor,
                Ref(seed, requested.Attachment.Id),
                None
            );

        Assert.True(result.IsFailure);
        FakeLogRecord record = Assert.Single(
            fixture.Logger.Collector.GetSnapshot(),
            candidate =>
                candidate.Message.StartsWith(
                    "UploadVerifyFailed",
                    StringComparison.Ordinal
                )
        );
        Assert.Equal(LogLevel.Warning, record.Level);
        Assert.Contains(
            "size check failed",
            record.Message,
            StringComparison.Ordinal
        );
        Assert.Contains(
            "expected 900 bytes, actual 800 bytes",
            record.Message,
            StringComparison.Ordinal
        );
        Assert.Contains(Messages(fixture), message =>
            message.StartsWith("AttachmentRemoved", StringComparison.Ordinal)
            || message.Contains("removed", StringComparison.Ordinal)
        );
    }

    [Fact]
    public async Task ARenamedFileLogsTheSignatureFailure()
    {
        F fixture = new();
        LogbookSeed seed = await fixture.SeedAsync();
        UploadAttachmentResponse requested = await RequestAsync(
            fixture,
            seed,
            900
        );
        await PutAsync(fixture, requested.Upload!, new byte[900]);

        await fixture.Api.CompleteUploadAsync(
            F.Editor,
            Ref(seed, requested.Attachment.Id),
            None
        );

        Assert.Contains(Messages(fixture), message =>
            message.StartsWith("UploadVerifyFailed", StringComparison.Ordinal)
            && message.Contains(
                "signature check failed",
                StringComparison.Ordinal
            )
        );
    }

    [Fact]
    public async Task ACompleteRepeatedAfterReadyLogsThatNothingWasDone()
    {
        F fixture = new();
        LogbookSeed seed = await fixture.SeedAsync();

        await fixture.Api.CompleteUploadAsync(
            F.Editor,
            Ref(seed, F.PhotoId),
            None
        );

        Assert.Contains(Messages(fixture), message =>
            message.StartsWith("UploadAlreadyReady", StringComparison.Ordinal)
        );
    }

    [Fact]
    public async Task ReadingAFileLogsTheReadLinksLifetimeNotTheLink()
    {
        F fixture = new();
        LogbookSeed seed = await fixture.SeedAsync();

        Result<AttachmentReadResponse> read =
            await fixture.Api.GetAttachmentReadAsync(
                F.Editor,
                Ref(seed, F.PhotoId),
                None
            );

        IReadOnlyList<string> messages = Messages(fixture);
        Assert.Contains(messages, message =>
            message.Contains(
                $"SasIssued read for attachment {F.PhotoId}, valid {fixture.MediaSettings.ReadUrlMinutes * 60} s",
                StringComparison.Ordinal
            )
        );
        AssertNothingSensitive(
            messages,
            read.Value.Url,
            "chainplate",
            "Chainplate before"
        );
    }

    [Fact]
    public async Task RenewingAndRemovingAFileEachLogAStep()
    {
        F fixture = new();
        LogbookSeed seed = await fixture.SeedAsync();

        await fixture.Api.RenewUploadAsync(
            F.Editor,
            Ref(seed, F.PendingId),
            None
        );
        await fixture.Api.DeleteAttachmentAsync(
            F.Editor,
            Ref(seed, F.PendingId),
            None
        );

        IReadOnlyList<string> messages = Messages(fixture);
        Assert.Contains(messages, message =>
            message.StartsWith("UploadRenewed", StringComparison.Ordinal)
        );
        Assert.Contains(messages, message =>
            message.StartsWith("AttachmentRemoved", StringComparison.Ordinal)
            && message.Contains("was Pending", StringComparison.Ordinal)
        );
    }

    [Fact]
    public async Task WritingANoteLogsCountsAndFlagsButNeverItsText()
    {
        F fixture = new();
        LogbookSeed seed = await fixture.SeedAsync();
        const string text = "The private torque figure is 42 Nm.";

        await fixture.Api.CreateNoteAsync(
            F.Editor,
            new CreateNoteCommand(
                seed.ProjectRef,
                new ProjectNoteRequest(text, null) { FilesFollow = true }
            ),
            None
        );

        string line = Assert.Single(Messages(fixture), message =>
            message.StartsWith("NoteWritten create", StringComparison.Ordinal)
        );
        Assert.Contains(
            $"text {text.Length} chars",
            line,
            StringComparison.Ordinal
        );
        Assert.Contains("filesFollow True", line, StringComparison.Ordinal);
        AssertNothingSensitive([line], "torque", "42 Nm");
    }

    private static void AssertNothingSensitive(
        IEnumerable<string> messages,
        params string[] forbidden
    )
    {
        foreach (string message in messages)
        {
            foreach (string secret in forbidden)
            {
                Assert.DoesNotContain(
                    secret,
                    message,
                    StringComparison.OrdinalIgnoreCase
                );
            }
        }
    }
}
