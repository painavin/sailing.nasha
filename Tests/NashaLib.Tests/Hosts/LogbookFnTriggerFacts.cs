/*
 * Module Name
 *
 *      LogbookFnTriggerFacts.cs
 *
 * Reference
 *
 *      docs/architecture/logbook/logbook.md section 6
 *
 * Abstract
 *
 *      The 14 logbook Functions triggers, called with DefaultHttpContext
 *      requests (no Functions host): each sets no-store, reads the principal,
 *      checks roles before the body, turns a bad or oversized body into 400 or
 *      413.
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
using NashaFn.Apis.Http;
using NashaLib.Common;
using NashaLib.Logbook;
using Xunit;
using F = NashaLib.Tests.LogbookApiFixture;

namespace NashaLib.Tests;

public class LogbookFnTriggerFacts
{
    private sealed record TriggerSpec(
        bool Write,
        string? BodyKind,
        string? ETagOf
    )
    {
        // A query string the trigger needs to succeed (search refuses an empty
        // one).
        public string? ValidQuery { get; init; }
    }

    // Every logbook trigger; TheListCoversEveryLogbookTrigger fails if one is
    // added without a line here.
    private static readonly Dictionary<string, TriggerSpec> _triggers = new(
        StringComparer.Ordinal
    )
    {
        ["GetLogbookSettings"] = new(false, null, null),
        ["GetLogbookDashboard"] = new(false, null, null),
        ["SearchLogbook"] = new(false, null, null)
        {
            ValidQuery = "?q=rigging",
        },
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
        ["UpdateAttachment"] = new(true, "attachmentUpdate", null),
        ["DeleteAttachment"] = new(true, null, null),
    };

    private static readonly JsonSerializerOptions _web = new(
        JsonSerializerDefaults.Web
    );

    private static readonly Assembly _functions =
        typeof(NashaFn.Apis.Http.GetProject).Assembly;

    private sealed record TriggerCall(string Name, LogbookCaller Caller)
    {
        // Null sends the trigger's valid body; set it to send something else.
        public string? Body { get; init; }

        public string ContentType { get; init; } = "application/json";

        public bool SendIfMatch { get; init; } = true;

        public string? Query { get; init; }
    }

    public static TheoryData<string> EveryTrigger() => [.. _triggers.Keys];

    public static TheoryData<string> BodyTriggers() =>
        [
            .. _triggers
                .Where(trigger => trigger.Value.BodyKind is not null)
                .Select(trigger => trigger.Key),
        ];

    public static TheoryData<string> IfMatchTriggers() =>
        [
            .. _triggers
                .Where(trigger => trigger.Value.ETagOf is not null)
                .Select(trigger => trigger.Key),
        ];

    private static string ValidBody(string kind) =>
        kind switch
        {
            "project" => JsonSerializer.Serialize(F.ProjectRequest(), _web),
            "task" => JsonSerializer.Serialize(F.TaskRequest(), _web),
            "note" => JsonSerializer.Serialize(F.NoteRequest(), _web),
            "noteUpdate" => JsonSerializer.Serialize(
                new ProjectNoteUpdateRequest("Rigger booked."),
                _web
            ),
            "upload" => JsonSerializer.Serialize(F.UploadRequest(), _web),
            "attachmentUpdate" => JsonSerializer.Serialize(
                new UpdateAttachmentRequest { Caption = "Bow" },
                _web
            ),
            _ => throw new ArgumentOutOfRangeException(nameof(kind)),
        };

    private static DefaultHttpContext Request(
        LogbookSeed seed,
        TriggerCall call
    )
    {
        TriggerSpec spec = _triggers[call.Name];
        DefaultHttpContext context = new();
        NashaPrincipal principal = F.As(call.Caller);
        if (principal.User is { } user)
        {
            context.Request.Headers[ClientPrincipalHeader.Name] =
                ClientPrincipalHeader.Encode(
                    SignInProviders.Entra,
                    user.Value,
                    user.Value,
                    principal.Roles
                );
        }

        if ((call.Query ?? spec.ValidQuery) is { } query)
        {
            context.Request.QueryString = new QueryString(query);
        }

        string? body = call.Body
            ?? (spec.BodyKind is { } kind ? ValidBody(kind) : null);
        if (body is not null)
        {
            context.Request.ContentType = call.ContentType;
            context.Request.Body = new MemoryStream(
                Encoding.UTF8.GetBytes(body)
            );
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

    private static async Task<(int Status, HttpContext Context)> RunAsync(
        F fixture,
        LogbookSeed seed,
        TriggerCall call
    )
    {
        Type type = _functions.GetType(
            $"NashaFn.Apis.Http.{call.Name}",
            throwOnError: true
        )!;
        PrincipalReader reader = new(
            Microsoft.Extensions.Options.Options.Create(
                new NashaOptions { Environment = NashaEnvironment.Prod }
            )
        );
        CrossSiteCheck crossSite = new(
            new TestOptionsMonitor<SiteOptions>(new SiteOptions())
        );
        // The body-less routes also take the cross-site check.
        object[] constructorArguments =
            type.GetConstructors()[0].GetParameters().Length == 3
                ? [reader, crossSite, fixture.Api]
                : [reader, fixture.Api];
        object trigger = Activator.CreateInstance(type, constructorArguments)!;
        MethodInfo run = type.GetMethod("Run")!;
        DefaultHttpContext context = Request(seed, call);

        object[] arguments = run.GetParameters()
            .Select(parameter =>
                parameter.Name switch
                {
                    "request" => (object)context.Request,
                    "vesselId" => seed.Project.Value.VesselId,
                    "projectId" => seed.Project.Value.Id,
                    "taskId" => seed.Task.Value.Id,
                    "noteId" => seed.Note.Value.Id,
                    "attachmentId" => call.Name
                        is "RenewAttachmentUpload"
                            or "CompleteAttachmentUpload"
                        ? F.PendingId
                        : F.PhotoId,
                    "cancellationToken" => CancellationToken.None,
                    _ => throw new InvalidOperationException(
                        $"{call.Name} has an unexpected parameter {parameter.Name}."
                    ),
                }
            )
            .ToArray();

        IActionResult result = await (Task<IActionResult>)
            run.Invoke(trigger, arguments)!;
        int status = Assert
            .IsAssignableFrom<IStatusCodeActionResult>(result)
            .StatusCode
            ?? 200;
        return (status, context);
    }

    private static async Task<(
        int Status,
        HttpContext Context,
        F Fixture
    )> RunAsync(TriggerCall call)
    {
        F fixture = new();
        LogbookSeed seed = await fixture.SeedAsync();
        (int status, HttpContext context) = await RunAsync(fixture, seed, call);
        return (status, context, fixture);
    }

    private static void AssertNoStore(HttpContext context) =>
        Assert.Equal(
            PerUserResponse.CacheControl,
            context.Response.Headers.CacheControl.ToString()
        );

    // The posts and readings routes share the vessel prefix; they are covered by
    // the Content, Readings and Inventory tests.
    private static bool IsContentRoute(string route) =>
        route.EndsWith("/journal", StringComparison.Ordinal)
        || route.EndsWith("/money", StringComparison.Ordinal)
        || route.Contains("/inventory", StringComparison.Ordinal)
        || route.Contains("/posts/", StringComparison.Ordinal)
        || route.Contains("/readings/", StringComparison.Ordinal);

    [Fact]
    public void TheListCoversEveryLogbookTrigger()
    {
        IOrderedEnumerable<string> logbookTriggers = _functions
            .GetTypes()
            .Where(type =>
                type.GetMethod("Run")?.GetCustomAttribute<FunctionAttribute>()
                    is not null
            )
            .Where(type =>
                type.GetMethod("Run")!
                    .GetParameters()
                    .Select(parameter =>
                        parameter
                            .GetCustomAttribute<HttpTriggerAttribute>()
                            ?.Route
                    )
                    .Any(route =>
                        route?.StartsWith("vessels/", StringComparison.Ordinal)
                            == true
                        && !IsContentRoute(route)
                    )
            )
            .Select(type => type.Name)
            .Order(StringComparer.Ordinal);

        Assert.Equal(
            _triggers.Keys.Order(StringComparer.Ordinal),
            logbookTriggers
        );
    }

    [Theory]
    [MemberData(nameof(EveryTrigger))]
    public async Task AnEditorsValidCallSucceedsAndIsNoStore(string name)
    {
        (int status, HttpContext context, F fixture) = await RunAsync(
            new TriggerCall(name, LogbookCaller.Editor)
        );

        Assert.Equal(
            name.StartsWith("Delete", StringComparison.Ordinal)
            && name != "DeleteAttachment"
                ? 204
                : 200,
            status
        );
        AssertNoStore(context);
        Assert.Equal(
            _triggers[name].Write ? 1 : 0,
            fixture.Audit.Entries.Count
        );
    }

    [Theory]
    [MemberData(nameof(EveryTrigger))]
    public async Task TheTriggerReadsThePrincipal(string name)
    {
        (int anonymous, HttpContext anonymousContext, F _) = await RunAsync(
            new TriggerCall(name, LogbookCaller.Anonymous)
        );
        (int crew, HttpContext crewContext, F crewFixture) = await RunAsync(
            new TriggerCall(name, LogbookCaller.Crew)
        );

        Assert.Equal(401, anonymous);
        Assert.Equal(_triggers[name].Write ? 404 : 200, crew);
        AssertNoStore(anonymousContext);
        AssertNoStore(crewContext);
        Assert.Empty(crewFixture.Audit.Entries);
    }

    [Theory]
    [MemberData(nameof(BodyTriggers))]
    public async Task ABadBodyIsA400OnlyAfterTheRoleCheck(string name)
    {
        (int editor, HttpContext editorContext, F editorFixture) =
            await RunAsync(
                new TriggerCall(name, LogbookCaller.Editor)
                {
                    Body = "{\"name\": ",
                }
            );
        (int crew, HttpContext _, F _) = await RunAsync(
            new TriggerCall(name, LogbookCaller.Crew) { Body = "{\"name\": " }
        );
        (int anonymous, HttpContext _, F _) = await RunAsync(
            new TriggerCall(name, LogbookCaller.Anonymous)
            {
                Body = "{\"name\": ",
            }
        );
        (int notJson, HttpContext _, F _) = await RunAsync(
            new TriggerCall(name, LogbookCaller.Editor)
            {
                ContentType = "text/plain",
            }
        );

        Assert.Equal(400, editor);
        Assert.Equal(404, crew);
        Assert.Equal(401, anonymous);
        Assert.Equal(400, notJson);
        AssertNoStore(editorContext);
        Assert.Empty(editorFixture.Audit.Entries);
    }

    [Theory]
    [MemberData(nameof(BodyTriggers))]
    public async Task ABodyOverTheCapIsA413AndUnreadForRefusedCallers(
        string name
    )
    {
        string oversized =
            "{\"text\":\""
            + new string('x', LogbookApi.MaxRequestBytes)
            + "\"}";

        (int editor, HttpContext editorContext, F _) = await RunAsync(
            new TriggerCall(name, LogbookCaller.Editor) { Body = oversized }
        );
        (int crew, HttpContext crewContext, F _) = await RunAsync(
            new TriggerCall(name, LogbookCaller.Crew) { Body = oversized }
        );

        Assert.Equal(413, editor);
        Assert.Equal(404, crew);
        Assert.Equal(0, crewContext.Request.Body.Position);
        AssertNoStore(editorContext);
    }

    // The same RFC 9457 "errors" map NashaWeb sends, as
    // application/problem+json.
    [Fact]
    public async Task AValidationFailureCarriesTheErrorsMap()
    {
        F fixture = new();
        LogbookSeed seed = await fixture.SeedAsync();
        PrincipalReader reader = new(
            Microsoft.Extensions.Options.Options.Create(
                new NashaOptions { Environment = NashaEnvironment.Prod }
            )
        );
        CreateProject trigger = new(reader, fixture.Api);
        DefaultHttpContext context = Request(
            seed,
            new TriggerCall("CreateProject", LogbookCaller.Editor)
            {
                Body = JsonSerializer.Serialize(
                    F.ProjectRequest() with
                    {
                        Title = "",
                        Category = "Sails",
                    },
                    _web
                ),
            }
        );

        ObjectResult result = Assert.IsType<ObjectResult>(
            await trigger.Run(
                context.Request,
                Vessels.Nasha,
                CancellationToken.None
            )
        );

        Assert.Equal(400, result.StatusCode);
        Assert.Contains("application/problem+json", result.ContentTypes);
        Assert.Equal(
            ["title", "category"],
            Assert
                .IsType<HttpValidationProblemDetails>(result.Value)
                .Errors.Keys
        );
    }

    private static string Base64(string text) =>
        Convert.ToBase64String(Encoding.UTF8.GetBytes(text));

    private const string ValidOid = "bbbbbbbb-0000-4000-8000-000000000003";

    // Each is a header Static Web Apps would never send; ClientPrincipalHeader
    // reads every one as anonymous.
    public static TheoryData<string, string[]> MalformedPrincipals() =>
        new()
        {
            { "not base64", ["%%% not base64 %%%"] },
            { "base64 of not JSON", [Base64("not json")] },
            { "JSON array", [Base64("[]")] },
            {
                "email identity",
                [
                    Base64(
                        $$"""{"identityProvider":"entra","userId":"u","userDetails":"navin@example.com","userRoles":["crew"]}"""
                    ),
                ]
            },
            {
                "unknown provider",
                [
                    Base64(
                        $$"""{"identityProvider":"github","userId":"u","userDetails":"{{ValidOid}}","userRoles":["crew"]}"""
                    ),
                ]
            },
            {
                "dev provider outside Local",
                [
                    Base64(
                        $$"""{"identityProvider":"dev","userId":"u","userDetails":"{{ValidOid}}","userRoles":["crew"]}"""
                    ),
                ]
            },
            {
                "no userDetails",
                [
                    Base64(
                        """{"identityProvider":"entra","userId":"u","userRoles":["crew"]}"""
                    ),
                ]
            },
            {
                "duplicate property",
                [
                    Base64(
                        $$"""{"identityProvider":"entra","userId":"u","userDetails":"{{ValidOid}}","userDetails":"{{ValidOid}}","userRoles":["crew"]}"""
                    ),
                ]
            },
            {
                "roles not an array",
                [
                    Base64(
                        $$"""{"identityProvider":"entra","userId":"u","userDetails":"{{ValidOid}}","userRoles":"crew"}"""
                    ),
                ]
            },
            {
                "two header values",
                [
                    ClientPrincipalHeader.Encode(
                        SignInProviders.Entra,
                        "u",
                        ValidOid,
                        [Role.Crew]
                    ),
                    ClientPrincipalHeader.Encode(
                        SignInProviders.Entra,
                        "u",
                        ValidOid,
                        [Role.Crew]
                    ),
                ]
            },
            {
                "over the size cap",
                [new string('A', ClientPrincipalHeader.MaxEncodedLength + 4)]
            },
        };

    // 401 means exactly "no valid principal": a malformed header is anonymous,
    // never a signed-in caller with no roles.
    [Theory]
    [MemberData(nameof(MalformedPrincipals))]
    public async Task AMalformedPrincipalIsA401(
        string why,
        string[] headerValues
    )
    {
        F fixture = new();
        PrincipalReader reader = new(
            Microsoft.Extensions.Options.Options.Create(
                new NashaOptions { Environment = NashaEnvironment.Prod }
            )
        );
        DefaultHttpContext context = new();
        context.Request.Headers[ClientPrincipalHeader.Name] =
            new Microsoft.Extensions.Primitives.StringValues(headerValues);

        IActionResult result = await new NashaFn.Apis.Http.GetLogbookSettings(
            reader,
            fixture.Api
        ).Run(context.Request, Vessels.Nasha, CancellationToken.None);

        Assert.True(
            Assert.IsAssignableFrom<IStatusCodeActionResult>(result).StatusCode
                == 401,
            why
        );
        Assert.False(reader.Read(context.Request).IsAuthenticated, why);
    }

    [Fact]
    public async Task AValidPrincipalWithoutTheRoleGets404()
    {
        (int status, HttpContext _, F _) = await RunAsync(
            new TriggerCall("GetLogbookSettings", LogbookCaller.Guest)
        );

        Assert.Equal(404, status);
    }

    [Theory]
    [MemberData(nameof(IfMatchTriggers))]
    public async Task AMissingIfMatchIsA400ForEditorsAnd404ForCrew(string name)
    {
        (int editor, HttpContext _, F fixture) = await RunAsync(
            new TriggerCall(name, LogbookCaller.Editor) { SendIfMatch = false }
        );
        (int crew, HttpContext _, F _) = await RunAsync(
            new TriggerCall(name, LogbookCaller.Crew) { SendIfMatch = false }
        );

        Assert.Equal(400, editor);
        Assert.Equal(404, crew);
        Assert.Empty(fixture.Audit.Entries);
    }

    // The trigger passes section, cursor and limit on, and a bad one is the
    // same 400 problem NashaWeb sends.
    [Fact]
    public async Task ListProjectsReadsTheSectionCursorAndLimitFromTheQueryString()
    {
        F fixture = new();
        LogbookSeed seed = await fixture.SeedAsync();
        await fixture.Api.CreateProjectAsync(
            F.Editor,
            new CreateProjectCommand(
                Vessels.Nasha,
                F.ProjectRequest() with
                {
                    Status = ProjectStatus.Planned,
                    Priority = ProjectPriority.Normal,
                }
            ),
            CancellationToken.None
        );

        (int status, HttpContext context) = await RunAsync(
            fixture,
            seed,
            new TriggerCall("ListProjects", LogbookCaller.Crew)
            {
                Query = "?section=planned&limit=1",
            }
        );
        ProjectSectionResponse section = Assert.Single(
            await ReadListAsync(fixture, seed, "?section=planned&limit=1")
        );
        (int more, HttpContext _) = await RunAsync(
            fixture,
            seed,
            new TriggerCall("ListProjects", LogbookCaller.Crew)
            {
                Query = $"?section=planned&cursor={section.NextCursor}",
            }
        );
        (int everything, HttpContext _) = await RunAsync(
            fixture,
            seed,
            new TriggerCall("ListProjects", LogbookCaller.Crew)
        );

        Assert.Equal((200, 200, 200), (status, more, everything));
        Assert.Equal((1, 2), (section.Items.Count, section.Total));
        AssertNoStore(context);
    }

    // The trigger passes `view` on too.
    [Fact]
    public async Task SearchLogbookReadsQFromTheQueryStringAndRefusesABadOneOnlyAfterTheRoleCheck()
    {
        (int found, HttpContext foundContext, F _) = await RunAsync(
            new TriggerCall("SearchLogbook", LogbookCaller.Crew)
            {
                Query = "?q=rigger%20quote",
            }
        );
        (int empty, HttpContext _, F _) = await RunAsync(
            new TriggerCall("SearchLogbook", LogbookCaller.Crew)
            {
                Query = "?q=%20%20",
            }
        );
        (int missing, HttpContext _, F _) = await RunAsync(
            new TriggerCall("SearchLogbook", LogbookCaller.Crew)
            {
                Query = string.Empty,
            }
        );
        (int anonymous, HttpContext _, F _) = await RunAsync(
            new TriggerCall("SearchLogbook", LogbookCaller.Anonymous)
            {
                Query = "?q=%20",
            }
        );
        (int shore, HttpContext _, F _) = await RunAsync(
            new TriggerCall("SearchLogbook", LogbookCaller.Guest)
            {
                Query = "?q=%20",
            }
        );

        Assert.Equal(200, found);
        Assert.Equal(400, empty);
        Assert.Equal(400, missing);
        Assert.Equal(401, anonymous);
        Assert.Equal(404, shore);
        AssertNoStore(foundContext);
    }

    [Fact]
    public async Task ListProjectsReadsTheViewFromTheQueryString()
    {
        F fixture = new();
        LogbookSeed seed = await fixture.SeedAsync();
        await fixture.Api.CreateProjectAsync(
            F.Editor,
            new CreateProjectCommand(
                Vessels.Nasha,
                F.ProjectRequest() with
                {
                    Status = ProjectStatus.Planned,
                    Priority = ProjectPriority.Normal,
                }
            ),
            CancellationToken.None
        );

        (int status, HttpContext context) = await RunAsync(
            fixture,
            seed,
            new TriggerCall("ListProjects", LogbookCaller.Crew)
            {
                Query = "?view=open&limit=1",
            }
        );
        ProjectPaneResponse pane = await ReadPaneAsync(
            fixture,
            seed,
            "?view=open&limit=1"
        );
        (int more, HttpContext _) = await RunAsync(
            fixture,
            seed,
            new TriggerCall("ListProjects", LogbookCaller.Crew)
            {
                Query = $"?view=open&cursor={pane.NextCursor}",
            }
        );

        Assert.Equal((200, 200), (status, more));
        Assert.Equal(
            (ProjectView.Open, 1, 2),
            (pane.View, pane.Items.Count, pane.Total)
        );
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
    public async Task ListProjectsRefusesABadQueryOnlyAfterTheRoleCheck(
        string query
    )
    {
        (int crew, HttpContext crewContext, F _) = await RunAsync(
            new TriggerCall("ListProjects", LogbookCaller.Crew)
            {
                Query = query,
            }
        );
        (int anonymous, HttpContext _, F _) = await RunAsync(
            new TriggerCall("ListProjects", LogbookCaller.Anonymous)
            {
                Query = query,
            }
        );
        (int shore, HttpContext _, F _) = await RunAsync(
            new TriggerCall("ListProjects", LogbookCaller.Guest)
            {
                Query = query,
            }
        );

        Assert.Equal((400, 401, 404), (crew, anonymous, shore));
        AssertNoStore(crewContext);
    }

    [Fact]
    public async Task TheTriggersReadKindAndSeriesFromTheQueryString()
    {
        F fixture = new();
        LogbookSeed seed = await fixture.SeedAsync();
        ProjectResponse job = (
            await fixture.Api.CreateProjectAsync(
                F.Editor,
                new CreateProjectCommand(
                    Vessels.Nasha,
                    F.ProjectRequest() with
                    {
                        Title = "Port engine oil",
                        Kind = ProjectKind.Maintenance,
                        Maintenance = new MaintenanceRequest
                        {
                            RepeatDays = 90,
                        },
                    }
                ),
                CancellationToken.None
            )
        ).Value;

        ProjectPaneResponse jobs = await ReadPaneAsync(
            fixture,
            seed,
            $"?view=all&kind=Maintenance&series={job.Maintenance!.SeriesId}"
        );
        ProjectPaneResponse otherSeries = await ReadPaneAsync(
            fixture,
            seed,
            "?view=all&kind=Maintenance&series=aaaaaaaa000040008000000000000009"
        );
        ProjectPaneResponse projects = await ReadPaneAsync(
            fixture,
            seed,
            "?view=all"
        );
        (int badList, HttpContext _) = await RunAsync(
            fixture,
            seed,
            new TriggerCall("ListProjects", LogbookCaller.Crew)
            {
                Query = "?kind=nope",
            }
        );
        (int badSearch, HttpContext _) = await RunAsync(
            fixture,
            seed,
            new TriggerCall("SearchLogbook", LogbookCaller.Crew)
            {
                Query = "?q=oil&kind=nope",
            }
        );
        (int badDashboard, HttpContext _) = await RunAsync(
            fixture,
            seed,
            new TriggerCall("GetLogbookDashboard", LogbookCaller.Crew)
            {
                Query = "?kind=nope",
            }
        );
        (int jobSearch, HttpContext _) = await RunAsync(
            fixture,
            seed,
            new TriggerCall("SearchLogbook", LogbookCaller.Crew)
            {
                Query = "?q=oil&kind=Maintenance",
            }
        );

        Assert.Equal(job.Id, Assert.Single(jobs.Items).Project.Id);
        Assert.Empty(otherSeries.Items);
        Assert.DoesNotContain(projects.Items, item =>
            item.Project.Id == job.Id
        );
        Assert.Equal(
            (400, 400, 400, 200),
            (badList, badSearch, badDashboard, jobSearch)
        );
    }

    private static async Task<ProjectPaneResponse> ReadPaneAsync(
        F fixture,
        LogbookSeed seed,
        string query
    )
    {
        PrincipalReader reader = new(
            Microsoft.Extensions.Options.Options.Create(
                new NashaOptions { Environment = NashaEnvironment.Prod }
            )
        );
        DefaultHttpContext context = Request(
            seed,
            new TriggerCall("ListProjects", LogbookCaller.Crew)
            {
                Query = query,
            }
        );
        IActionResult result = await new NashaFn.Apis.Http.ListProjects(
            reader,
            fixture.Api
        ).Run(context.Request, Vessels.Nasha, CancellationToken.None);
        return Assert
            .IsType<ProjectListResponse>(
                Assert.IsType<OkObjectResult>(result).Value
            )
            .Pane!;
    }

    private static async Task<
        IReadOnlyList<ProjectSectionResponse>
    > ReadListAsync(F fixture, LogbookSeed seed, string query)
    {
        PrincipalReader reader = new(
            Microsoft.Extensions.Options.Options.Create(
                new NashaOptions { Environment = NashaEnvironment.Prod }
            )
        );
        DefaultHttpContext context = Request(
            seed,
            new TriggerCall("ListProjects", LogbookCaller.Crew)
            {
                Query = query,
            }
        );
        IActionResult result = await new NashaFn.Apis.Http.ListProjects(
            reader,
            fixture.Api
        ).Run(context.Request, Vessels.Nasha, CancellationToken.None);
        return Assert
            .IsType<ProjectListResponse>(
                Assert.IsType<OkObjectResult>(result).Value
            )
            .Sections;
    }
}
