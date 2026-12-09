/*
 * Module Name
 *
 *      LogbookFnTriggerFacts.cs
 *
 * Abstract
 *
 *      The 14 logbook Functions triggers, called with DefaultHttpContext requests (no Functions host): each sets
 *      no-store, reads the principal, checks roles before the body, turns a bad or oversized body into 400 or 413.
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
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Infrastructure;
using Microsoft.Azure.Functions.Worker;

using NashaApi.Apis;
using NashaApi.Helpers;

using NashaLib.Domain;
using NashaLib.Domain.Logbook;

using Xunit;

using F = NashaLib.Tests.LogbookApiFixture;

namespace NashaLib.Tests;

public class LogbookFnTriggerFacts
{
    private sealed record TriggerSpec(bool Write, string? BodyKind, string? ETagOf);

    // Every logbook trigger; TheListCoversEveryLogbookTrigger fails if one is added without a line here.
    private static readonly Dictionary<string, TriggerSpec> _triggers = new(StringComparer.Ordinal)
    {
        ["GetLogbookSettings"] = new(false, null, null),
        ["GetLogbookDashboard"] = new(false, null, null),
        ["ListProjects"] = new(false, null, null),
        ["GetProject"] = new(false, null, null),
        ["CreateProject"] = new(true, "project", null),
        ["UpdateProject"] = new(true, "project", "project"),
        ["DeleteProject"] = new(true, null, "project"),
        ["CreateTask"] = new(true, "task", null),
        ["UpdateTask"] = new(true, "task", "task"),
        ["DeleteTask"] = new(true, null, "task"),
        ["ListProjectNotes"] = new(false, null, null),
        ["CreateProjectNote"] = new(true, "note", null),
        ["UpdateProjectNote"] = new(true, "noteUpdate", "note"),
        ["DeleteProjectNote"] = new(true, null, "note"),
        ["RequestAttachmentUpload"] = new(true, "upload", null),
        ["RenewAttachmentUpload"] = new(true, null, null),
        ["CompleteAttachmentUpload"] = new(true, null, null),
        ["GetAttachmentReadLink"] = new(false, null, null),
        ["DeleteAttachment"] = new(true, null, null),
    };

    private static readonly JsonSerializerOptions _web = new(JsonSerializerDefaults.Web);

    private static readonly Assembly _functions = typeof(NashaFn.Apis.Http.GetProject).Assembly;

    private sealed record TriggerCall(string Name, LogbookCaller Caller)
    {
        // Null sends the trigger's valid body; set it to send something else.
        public string? Body { get; init; }

        public string ContentType { get; init; } = "application/json";

        public bool SendIfMatch { get; init; } = true;

        public string? Query { get; init; }
    }

    public static TheoryData<string> EveryTrigger() => [.. _triggers.Keys];

    public static TheoryData<string> BodyTriggers() => [.. _triggers.Where(trigger => trigger.Value.BodyKind is not null).Select(trigger => trigger.Key)];

    public static TheoryData<string> IfMatchTriggers() => [.. _triggers.Where(trigger => trigger.Value.ETagOf is not null).Select(trigger => trigger.Key)];

    private static string ValidBody(string kind) => kind switch
    {
        "project" => JsonSerializer.Serialize(F.ProjectRequest(), _web),
        "task" => JsonSerializer.Serialize(F.TaskRequest(), _web),
        "note" => JsonSerializer.Serialize(F.NoteRequest(), _web),
        "noteUpdate" => JsonSerializer.Serialize(new ProjectNoteUpdateRequest("Rigger booked."), _web),
        "upload" => JsonSerializer.Serialize(F.UploadRequest(), _web),
        _ => throw new ArgumentOutOfRangeException(nameof(kind)),
    };

    private static DefaultHttpContext Request(LogbookSeed seed, TriggerCall call)
    {
        var spec = _triggers[call.Name];
        var context = new DefaultHttpContext();
        var principal = F.As(call.Caller);
        if (principal.User is { } user)
        {
            context.Request.Headers[ClientPrincipalHeader.Name] =
                ClientPrincipalHeader.Encode(SignInProviders.Entra, user.Value, user.Value, principal.Roles);
        }

        if (call.Query is not null)
        {
            context.Request.QueryString = new QueryString(call.Query);
        }

        var body = call.Body ?? (spec.BodyKind is { } kind ? ValidBody(kind) : null);
        if (body is not null)
        {
            context.Request.ContentType = call.ContentType;
            context.Request.Body = new MemoryStream(Encoding.UTF8.GetBytes(body));
        }

        if (call.SendIfMatch && spec.ETagOf is { } target)
        {
            context.Request.Headers[LogbookRoutes.IfMatchHeader] = target switch
            {
                "project" => seed.Project.ETag,
                "task" => seed.Task.ETag,
                _ => seed.Note.ETag,
            };
        }

        return context;
    }

    private static async Task<(int Status, HttpContext Context)> RunAsync(F fixture, LogbookSeed seed, TriggerCall call)
    {
        var type = _functions.GetType($"NashaFn.Apis.Http.{call.Name}", throwOnError: true)!;
        var reader = new PrincipalReader(Microsoft.Extensions.Options.Options.Create(new NashaOptions { Environment = NashaEnvironment.Prod }));
        var trigger = Activator.CreateInstance(type, reader, fixture.Api)!;
        var run = type.GetMethod("Run")!;
        var context = Request(seed, call);

        var arguments = run.GetParameters().Select(parameter => parameter.Name switch
        {
            "request" => (object)context.Request,
            "vesselId" => seed.Project.Value.VesselId,
            "projectId" => seed.Project.Value.Id,
            "taskId" => seed.Task.Value.Id,
            "noteId" => seed.Note.Value.Id,
            "attachmentId" => call.Name is "RenewAttachmentUpload" or "CompleteAttachmentUpload" ? F.PendingId : F.PhotoId,
            "cancellationToken" => CancellationToken.None,
            _ => throw new InvalidOperationException($"{call.Name} has an unexpected parameter {parameter.Name}."),
        }).ToArray();

        var result = await (Task<IActionResult>)run.Invoke(trigger, arguments)!;
        var status = Assert.IsAssignableFrom<IStatusCodeActionResult>(result).StatusCode ?? 200;
        return (status, context);
    }

    private static async Task<(int Status, HttpContext Context, F Fixture)> RunAsync(TriggerCall call)
    {
        var fixture = new F();
        var seed = await fixture.SeedAsync();
        var (status, context) = await RunAsync(fixture, seed, call);
        return (status, context, fixture);
    }

    private static void AssertNoStore(HttpContext context) =>
        Assert.Equal(PerUserResponse.CacheControl, context.Response.Headers.CacheControl.ToString());

    [Fact]
    public void TheListCoversEveryLogbookTrigger()
    {
        var logbookTriggers = _functions.GetTypes()
            .Where(type => type.GetMethod("Run")?.GetCustomAttribute<FunctionAttribute>() is not null)
            .Where(type => type.GetMethod("Run")!.GetParameters()
                .Select(parameter => parameter.GetCustomAttribute<HttpTriggerAttribute>()?.Route)
                .Any(route => route?.StartsWith("vessels/", StringComparison.Ordinal) == true))
            .Select(type => type.Name)
            .Order(StringComparer.Ordinal);

        Assert.Equal(_triggers.Keys.Order(StringComparer.Ordinal), logbookTriggers);
    }

    [Theory]
    [MemberData(nameof(EveryTrigger))]
    public async Task AnEditorsValidCallSucceedsAndIsNoStore(string name)
    {
        var (status, context, fixture) = await RunAsync(new TriggerCall(name, LogbookCaller.Editor));

        Assert.Equal(name.StartsWith("Delete", StringComparison.Ordinal) && name != "DeleteAttachment" ? 204 : 200, status);
        AssertNoStore(context);
        Assert.Equal(_triggers[name].Write ? 1 : 0, fixture.Audit.Entries.Count);
    }

    [Theory]
    [MemberData(nameof(EveryTrigger))]
    public async Task TheTriggerReadsThePrincipal(string name)
    {
        var (anonymous, anonymousContext, _) = await RunAsync(new TriggerCall(name, LogbookCaller.Anonymous));
        var (crew, crewContext, crewFixture) = await RunAsync(new TriggerCall(name, LogbookCaller.Crew));

        Assert.Equal(401, anonymous);
        Assert.Equal(_triggers[name].Write ? 403 : 200, crew);
        AssertNoStore(anonymousContext);
        AssertNoStore(crewContext);
        Assert.Empty(crewFixture.Audit.Entries);
    }

    [Theory]
    [MemberData(nameof(BodyTriggers))]
    public async Task ABadBodyIsA400OnlyAfterTheRoleCheck(string name)
    {
        var (editor, editorContext, editorFixture) = await RunAsync(new TriggerCall(name, LogbookCaller.Editor) { Body = "{\"name\": " });
        var (crew, _, _) = await RunAsync(new TriggerCall(name, LogbookCaller.Crew) { Body = "{\"name\": " });
        var (anonymous, _, _) = await RunAsync(new TriggerCall(name, LogbookCaller.Anonymous) { Body = "{\"name\": " });
        var (notJson, _, _) = await RunAsync(new TriggerCall(name, LogbookCaller.Editor) { ContentType = "text/plain" });

        Assert.Equal(400, editor);
        Assert.Equal(403, crew);
        Assert.Equal(401, anonymous);
        Assert.Equal(400, notJson);
        AssertNoStore(editorContext);
        Assert.Empty(editorFixture.Audit.Entries);
    }

    [Theory]
    [MemberData(nameof(BodyTriggers))]
    public async Task ABodyOverTheCapIsA413AndUnreadForRefusedCallers(string name)
    {
        var oversized = "{\"text\":\"" + new string('x', LogbookApi.MaxRequestBytes) + "\"}";

        var (editor, editorContext, _) = await RunAsync(new TriggerCall(name, LogbookCaller.Editor) { Body = oversized });
        var (crew, crewContext, _) = await RunAsync(new TriggerCall(name, LogbookCaller.Crew) { Body = oversized });

        Assert.Equal(413, editor);
        Assert.Equal(403, crew);
        Assert.Equal(0, crewContext.Request.Body.Position);
        AssertNoStore(editorContext);
    }

    // The same RFC 9457 "errors" map NashaWeb sends, as application/problem+json.
    [Fact]
    public async Task AValidationFailureCarriesTheErrorsMap()
    {
        var fixture = new F();
        var seed = await fixture.SeedAsync();
        var reader = new PrincipalReader(Microsoft.Extensions.Options.Options.Create(new NashaOptions { Environment = NashaEnvironment.Prod }));
        var trigger = new NashaFn.Apis.Http.CreateProject(reader, fixture.Api);
        var context = Request(seed, new TriggerCall("CreateProject", LogbookCaller.Editor)
        {
            Body = JsonSerializer.Serialize(F.ProjectRequest() with { Title = "", Category = "Sails" }, _web),
        });

        var result = Assert.IsType<ObjectResult>(await trigger.Run(context.Request, Vessels.Nasha, CancellationToken.None));

        Assert.Equal(400, result.StatusCode);
        Assert.Contains("application/problem+json", result.ContentTypes);
        Assert.Equal(["title", "category"], Assert.IsType<HttpValidationProblemDetails>(result.Value).Errors.Keys);
    }

    private static string Base64(string text) => Convert.ToBase64String(Encoding.UTF8.GetBytes(text));

    private const string ValidOid = "bbbbbbbb-0000-4000-8000-000000000003";

    // Each is a header Static Web Apps would never send; ClientPrincipalHeader reads every one as anonymous.
    public static TheoryData<string, string[]> MalformedPrincipals() => new()
    {
        { "not base64", ["%%% not base64 %%%"] },
        { "base64 of not JSON", [Base64("not json")] },
        { "JSON array", [Base64("[]")] },
        { "email identity", [Base64($$"""{"identityProvider":"entra","userId":"u","userDetails":"navin@example.com","userRoles":["crew"]}""")] },
        { "unknown provider", [Base64($$"""{"identityProvider":"github","userId":"u","userDetails":"{{ValidOid}}","userRoles":["crew"]}""")] },
        { "dev provider outside Local", [Base64($$"""{"identityProvider":"dev","userId":"u","userDetails":"{{ValidOid}}","userRoles":["crew"]}""")] },
        { "no userDetails", [Base64("""{"identityProvider":"entra","userId":"u","userRoles":["crew"]}""")] },
        { "duplicate property", [Base64($$"""{"identityProvider":"entra","userId":"u","userDetails":"{{ValidOid}}","userDetails":"{{ValidOid}}","userRoles":["crew"]}""")] },
        { "roles not an array", [Base64($$"""{"identityProvider":"entra","userId":"u","userDetails":"{{ValidOid}}","userRoles":"crew"}""")] },
        { "two header values", [ClientPrincipalHeader.Encode(SignInProviders.Entra, "u", ValidOid, [Role.Crew]), ClientPrincipalHeader.Encode(SignInProviders.Entra, "u", ValidOid, [Role.Crew])] },
        { "over the size cap", [new string('A', ClientPrincipalHeader.MaxEncodedLength + 4)] },
    };

    // 401 means exactly "no valid principal": a malformed header is anonymous, never a signed-in caller with no roles.
    [Theory]
    [MemberData(nameof(MalformedPrincipals))]
    public async Task AMalformedPrincipalIsA401(string why, string[] headerValues)
    {
        var fixture = new F();
        var reader = new PrincipalReader(Microsoft.Extensions.Options.Options.Create(new NashaOptions { Environment = NashaEnvironment.Prod }));
        var context = new DefaultHttpContext();
        context.Request.Headers[ClientPrincipalHeader.Name] = new Microsoft.Extensions.Primitives.StringValues(headerValues);

        var result = await new NashaFn.Apis.Http.GetLogbookSettings(reader, fixture.Api).Run(context.Request, Vessels.Nasha, CancellationToken.None);

        Assert.True(Assert.IsAssignableFrom<IStatusCodeActionResult>(result).StatusCode == 401, why);
        Assert.False(reader.Read(context.Request).IsAuthenticated, why);
    }

    [Fact]
    public async Task AValidPrincipalWithoutTheRoleIs403Not401()
    {
        var (status, _, _) = await RunAsync(new TriggerCall("GetLogbookSettings", LogbookCaller.Public));

        Assert.Equal(403, status);
    }

    [Theory]
    [MemberData(nameof(IfMatchTriggers))]
    public async Task AMissingIfMatchIsA400ForEditorsAnd403ForCrew(string name)
    {
        var (editor, _, fixture) = await RunAsync(new TriggerCall(name, LogbookCaller.Editor) { SendIfMatch = false });
        var (crew, _, _) = await RunAsync(new TriggerCall(name, LogbookCaller.Crew) { SendIfMatch = false });

        Assert.Equal(400, editor);
        Assert.Equal(403, crew);
        Assert.Empty(fixture.Audit.Entries);
    }

    // Decision #44: the trigger passes section, cursor and limit on, and a bad one is the same 400 problem NashaWeb sends.
    [Fact]
    public async Task ListProjectsReadsTheSectionCursorAndLimitFromTheQueryString()
    {
        var fixture = new F();
        var seed = await fixture.SeedAsync();
        await fixture.Api.CreateProjectAsync(F.Editor, new CreateProjectCommand(Vessels.Nasha, F.ProjectRequest() with { Status = ProjectStatus.Planned, Priority = ProjectPriority.Normal }), CancellationToken.None);

        var (status, context) = await RunAsync(fixture, seed, new TriggerCall("ListProjects", LogbookCaller.Crew) { Query = "?section=planned&limit=1" });
        var section = Assert.Single(await ReadListAsync(fixture, seed, "?section=planned&limit=1"));
        var (more, _) = await RunAsync(fixture, seed, new TriggerCall("ListProjects", LogbookCaller.Crew) { Query = $"?section=planned&cursor={section.NextCursor}" });
        var (everything, _) = await RunAsync(fixture, seed, new TriggerCall("ListProjects", LogbookCaller.Crew));

        Assert.Equal((200, 200, 200), (status, more, everything));
        Assert.Equal((1, 2), (section.Items.Count, section.Total));
        AssertNoStore(context);
    }

    // Decision #46: the trigger passes `view` on too.
    [Fact]
    public async Task ListProjectsReadsTheViewFromTheQueryString()
    {
        var fixture = new F();
        var seed = await fixture.SeedAsync();
        await fixture.Api.CreateProjectAsync(F.Editor, new CreateProjectCommand(Vessels.Nasha, F.ProjectRequest() with { Status = ProjectStatus.Planned, Priority = ProjectPriority.Normal }), CancellationToken.None);

        var (status, context) = await RunAsync(fixture, seed, new TriggerCall("ListProjects", LogbookCaller.Crew) { Query = "?view=open&limit=1" });
        var pane = await ReadPaneAsync(fixture, seed, "?view=open&limit=1");
        var (more, _) = await RunAsync(fixture, seed, new TriggerCall("ListProjects", LogbookCaller.Crew) { Query = $"?view=open&cursor={pane.NextCursor}" });

        Assert.Equal((200, 200), (status, more));
        Assert.Equal((ProjectView.Open, 1, 2), (pane.View, pane.Items.Count, pane.Total));
        AssertNoStore(context);
    }

    [Theory]
    [InlineData("?section=nope")]
    [InlineData("?view=nope")]
    [InlineData("?view=open&section=planned")]
    [InlineData("?view=open&cursor=garbage")]
    [InlineData("?section=planned&cursor=garbage")]
    [InlineData("?section=planned&limit=0")]
    [InlineData("?limit=5")]
    public async Task ListProjectsRefusesABadQueryOnlyAfterTheRoleCheck(string query)
    {
        var (crew, crewContext, _) = await RunAsync(new TriggerCall("ListProjects", LogbookCaller.Crew) { Query = query });
        var (anonymous, _, _) = await RunAsync(new TriggerCall("ListProjects", LogbookCaller.Anonymous) { Query = query });
        var (shore, _, _) = await RunAsync(new TriggerCall("ListProjects", LogbookCaller.ShoreContact) { Query = query });

        Assert.Equal((400, 401, 403), (crew, anonymous, shore));
        AssertNoStore(crewContext);
    }

    private static async Task<ProjectPaneResponse> ReadPaneAsync(F fixture, LogbookSeed seed, string query)
    {
        var reader = new PrincipalReader(Microsoft.Extensions.Options.Options.Create(new NashaOptions { Environment = NashaEnvironment.Prod }));
        var context = Request(seed, new TriggerCall("ListProjects", LogbookCaller.Crew) { Query = query });
        var result = await new NashaFn.Apis.Http.ListProjects(reader, fixture.Api).Run(context.Request, Vessels.Nasha, CancellationToken.None);
        return Assert.IsType<ProjectListResponse>(Assert.IsType<OkObjectResult>(result).Value).Pane!;
    }

    private static async Task<IReadOnlyList<ProjectSectionResponse>> ReadListAsync(F fixture, LogbookSeed seed, string query)
    {
        var reader = new PrincipalReader(Microsoft.Extensions.Options.Options.Create(new NashaOptions { Environment = NashaEnvironment.Prod }));
        var context = Request(seed, new TriggerCall("ListProjects", LogbookCaller.Crew) { Query = query });
        var result = await new NashaFn.Apis.Http.ListProjects(reader, fixture.Api).Run(context.Request, Vessels.Nasha, CancellationToken.None);
        return Assert.IsType<ProjectListResponse>(Assert.IsType<OkObjectResult>(result).Value).Sections;
    }
}
