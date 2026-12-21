/*
 * Module Name
 *
 *      LogbookHostFacts.cs
 *
 * Reference
 *
 *      docs/architecture/people/people.md section 5
 *      docs/architecture/logbook/logbook.md section 6
 *      docs/architecture/people/people.md section 1
 *      docs/architecture/common/security.md section 1
 *      docs/architecture/logbook/logbook.md section 3
 *
 * Abstract
 *
 *      The logbook routes through NashaWeb over HTTP: no-store on every answer,
 *      problem details, If-Match and 412, and a failed audit append reaching
 *      the caller as a 500, with the development sign-in for roles.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http.Metadata;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using NashaApi.Apis;
using NashaLib.Common;
using NashaLib.Logbook;
using NashaLib.People;
using Xunit;

namespace NashaLib.Tests;

public class LogbookHostFacts
{
    private const string Projects = "/api/vessels/nasha/projects";

    private static readonly JsonSerializerOptions _web = new(
        JsonSerializerDefaults.Web
    );

    // The development sign-in's sample users (DevSignIn.cs).
    private static readonly PortalPerson[] _devPeople =
    [
        new("00000000-0000-4000-8000-00000000d001", "Dev Owner", ["owner"]),
        new("00000000-0000-4000-8000-00000000d002", "Dev Editor", ["editor"]),
        new("00000000-0000-4000-8000-00000000d003", "Dev Crew", ["crew"]),
        new("00000000-0000-4000-8000-00000000d004", "Dev Lookout", ["lookout"]),
    ];

    private static async Task<WebApplication> StartAsync(
        IAuditLog? auditLog = null
    )
    {
        Result<WebApplication> built = NashaWeb.Program.TryBuild(
            [
                "--Nasha:Environment=Local",
                "--Nasha:SiteRoot=/nonexistent-nasha-site",
            ],
            builder =>
            {
                builder.WebHost.UseTestServer();
                builder.Services.AddSingleton<IPeopleDirectory>(
                    new FakePeopleDirectory(_devPeople)
                );
                if (auditLog is not null)
                {
                    builder.Services.AddSingleton(auditLog);
                }
            }
        );
        Assert.True(built.IsSuccess, built.Error?.Message);
        await built.Value.StartAsync();
        return built.Value;
    }

    private static HttpClient ClientFor(WebApplication app, string? devUser)
    {
        HttpClient client = new(app.GetTestServer().CreateHandler())
        {
            BaseAddress = new Uri("http://localhost"),
        };
        if (devUser is not null)
        {
            client.DefaultRequestHeaders.Add(
                "Cookie",
                $"nasha_dev_user={devUser}"
            );
        }

        return client;
    }

    private static ProjectRequest Request(
        string title = "Watermaker install"
    ) =>
        new(
            title,
            null,
            "Plumbing",
            ProjectPriority.Normal,
            ProjectStatus.Planned,
            null,
            null,
            null,
            null,
            null
        );

    private static async Task<ProjectResponse> CreateAsync(HttpClient client)
    {
        using HttpResponseMessage response = await client.PostAsJsonAsync(
            Projects,
            Request(),
            _web
        );
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (
            await response.Content.ReadFromJsonAsync<ProjectResponse>(_web)
        )!;
    }

    [Theory]
    [InlineData(null, HttpStatusCode.Unauthorized)]
    [InlineData("public", HttpStatusCode.Forbidden)]
    [InlineData("lookout", HttpStatusCode.OK)]
    [InlineData("crew", HttpStatusCode.OK)]
    [InlineData("editor", HttpStatusCode.OK)]
    public async Task EveryAnswerIsNoStoreAndRefusalsAreProblemDetails(
        string? devUser,
        HttpStatusCode expected
    )
    {
        await using WebApplication app = await StartAsync();
        using HttpClient client = ClientFor(app, devUser);

        using HttpResponseMessage response = await client.GetAsync(
            "/api/vessels/nasha/logbook/settings"
        );

        Assert.Equal(expected, response.StatusCode);
        Assert.True(
            response.Headers.CacheControl?.NoStore,
            "Cache-Control: no-store"
        );
        if (expected != HttpStatusCode.OK)
        {
            Assert.Equal(
                "application/problem+json",
                response.Content.Headers.ContentType?.MediaType
            );
        }
    }

    // NashaWeb passes the query string on, so load more works end to end.
    [Fact]
    public async Task TheProjectListPagesByQueryStringAndRefusesBadOnesAsProblemDetails()
    {
        await using WebApplication app = await StartAsync();
        using HttpClient editor = ClientFor(app, "editor");
        using HttpClient crew = ClientFor(app, "crew");
        foreach (int projectIdx in Enumerable.Range(0, 3))
        {
            using HttpResponseMessage created = await editor.PostAsJsonAsync(
                Projects,
                Request($"Project {projectIdx}"),
                _web
            );
            Assert.Equal(HttpStatusCode.OK, created.StatusCode);
        }

        ProjectListResponse all = (
            await crew.GetFromJsonAsync<ProjectListResponse>(Projects, _web)
        )!;
        ProjectSectionResponse first = (
            await crew.GetFromJsonAsync<ProjectListResponse>(
                $"{Projects}?section=planned&limit=2",
                _web
            )
        )!.Sections.Single();
        ProjectSectionResponse second = (
            await crew.GetFromJsonAsync<ProjectListResponse>(
                $"{Projects}?section=Planned&cursor={first.NextCursor}",
                _web
            )
        )!.Sections.Single();
        using HttpResponseMessage badSection = await crew.GetAsync(
            $"{Projects}?section=nope"
        );
        using HttpResponseMessage badCursor = await crew.GetAsync(
            $"{Projects}?section=planned&cursor=nope"
        );
        using HttpResponseMessage badLimit = await crew.GetAsync(
            $"{Projects}?section=planned&limit=0"
        );
        using HttpResponseMessage anonymous = await ClientFor(app, null)
            .GetAsync($"{Projects}?section=nope");

        Assert.Equal(5, all.Sections.Count);
        Assert.Equal(
            3,
            all.Sections.Single(section =>
                section.Section == ProjectSection.Planned
            ).Total
        );
        Assert.Equal((2, 3), (first.Items.Count, first.Total));
        Assert.Equal((1, null), (second.Items.Count, second.NextCursor));
        Assert.Empty(
            first
                .Items.Select(item => item.Project.Id)
                .Intersect(second.Items.Select(item => item.Project.Id))
        );
        foreach (
            HttpResponseMessage refused in new[]
            {
                badSection,
                badCursor,
                badLimit,
            }
        )
        {
            Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
            Assert.True(refused.Headers.CacheControl?.NoStore);
            Assert.Equal(
                "application/problem+json",
                refused.Content.Headers.ContentType?.MediaType
            );
        }

        Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
    }

    [Fact]
    public async Task NashaWebPassesKindAndSeriesOnAndRefusesABadKind()
    {
        await using WebApplication app = await StartAsync();
        using HttpClient editor = ClientFor(app, "editor");
        using HttpClient crew = ClientFor(app, "crew");
        using HttpResponseMessage createdResponse =
            await editor.PostAsJsonAsync(
                Projects,
                Request("Port engine oil") with
                {
                    Kind = ProjectKind.Maintenance,
                    Maintenance = new MaintenanceRequest { RepeatDays = 90 },
                },
                _web
            );
        ProjectResponse job = (
            await createdResponse.Content.ReadFromJsonAsync<ProjectResponse>(
                _web
            )
        )!;
        await CreateAsync(editor);

        ProjectPaneResponse jobs = (
            await crew.GetFromJsonAsync<ProjectListResponse>(
                $"{Projects}?view=all&kind=maintenance"
                    + $"&series={job.Maintenance!.SeriesId}",
                _web
            )
        )!.Pane!;
        ProjectPaneResponse projects = (
            await crew.GetFromJsonAsync<ProjectListResponse>(
                $"{Projects}?view=all",
                _web
            )
        )!.Pane!;
        using HttpResponseMessage badKind = await crew.GetAsync(
            $"{Projects}?kind=nope"
        );
        using HttpResponseMessage badDashboard = await crew.GetAsync(
            "/api/vessels/nasha/logbook/dashboard?kind=nope"
        );
        using HttpResponseMessage jobDashboard = await crew.GetAsync(
            "/api/vessels/nasha/logbook/dashboard?kind=Maintenance"
        );

        Assert.Equal(job.Id, Assert.Single(jobs.Items).Project.Id);
        Assert.Equal(1, projects.Total);
        Assert.DoesNotContain(projects.Items, item =>
            item.Project.Id == job.Id
        );
        Assert.Equal(HttpStatusCode.BadRequest, badKind.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, badDashboard.StatusCode);
        Assert.Equal(HttpStatusCode.OK, jobDashboard.StatusCode);
    }

    // NashaWeb passes `view` on, so the single pane's tiles and load more work
    // end to end.
    [Fact]
    public async Task TheProjectListPagesAViewByQueryStringAndRefusesBadOnesAsProblemDetails()
    {
        await using WebApplication app = await StartAsync();
        using HttpClient editor = ClientFor(app, "editor");
        using HttpClient crew = ClientFor(app, "crew");
        foreach (int projectIdx in Enumerable.Range(0, 3))
        {
            using HttpResponseMessage created = await editor.PostAsJsonAsync(
                Projects,
                Request($"Project {projectIdx}"),
                _web
            );
            Assert.Equal(HttpStatusCode.OK, created.StatusCode);
        }

        ProjectPaneResponse first = (
            await crew.GetFromJsonAsync<ProjectListResponse>(
                $"{Projects}?view=open&limit=2",
                _web
            )
        )!.Pane!;
        ProjectPaneResponse second = (
            await crew.GetFromJsonAsync<ProjectListResponse>(
                $"{Projects}?view=Open&cursor={first.NextCursor}",
                _web
            )
        )!.Pane!;
        using HttpResponseMessage badView = await crew.GetAsync(
            $"{Projects}?view=nope"
        );
        using HttpResponseMessage both = await crew.GetAsync(
            $"{Projects}?view=open&section=planned"
        );
        using HttpResponseMessage badCursor = await crew.GetAsync(
            $"{Projects}?view=open&cursor=nope"
        );
        using HttpResponseMessage anonymous = await ClientFor(app, null)
            .GetAsync($"{Projects}?view=open");

        Assert.Equal(
            (ProjectView.Open, 3, 2),
            (first.View, first.Total, first.Items.Count)
        );
        Assert.Equal((1, null), (second.Items.Count, second.NextCursor));
        Assert.Empty(
            first
                .Items.Select(item => item.Project.Id)
                .Intersect(second.Items.Select(item => item.Project.Id))
        );
        foreach (
            HttpResponseMessage refused in new[] { badView, both, badCursor }
        )
        {
            Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
            Assert.True(refused.Headers.CacheControl?.NoStore);
            Assert.Equal(
                "application/problem+json",
                refused.Content.Headers.ContentType?.MediaType
            );
        }

        Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
    }

    [Fact]
    public async Task CrewCanReadButNotWrite()
    {
        await using WebApplication app = await StartAsync();
        using HttpClient editor = ClientFor(app, "editor");
        using HttpClient crew = ClientFor(app, "crew");
        ProjectResponse created = await CreateAsync(editor);

        using HttpResponseMessage read = await crew.GetAsync(
            $"{Projects}/{created.Id}"
        );
        using HttpResponseMessage write = await crew.PostAsJsonAsync(
            Projects,
            Request(),
            _web
        );

        Assert.Equal(HttpStatusCode.OK, read.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, write.StatusCode);
    }

    // The owner travels through the host as a key; one nobody can be assigned
    // is a 400 on assignedTo.
    [Fact]
    public async Task AProjectOwnerThatCannotBeAssignedIsA400OnAssignedTo()
    {
        await using WebApplication app = await StartAsync();
        using HttpClient editor = ClientFor(app, "editor");

        using HttpResponseMessage refused = await editor.PostAsJsonAsync(
            Projects,
            Request() with
            {
                AssignedTo = "nobody",
            },
            _web
        );
        using HttpResponseMessage unassigned = await editor.PostAsJsonAsync(
            Projects,
            Request() with
            {
                AssignedTo = "",
            },
            _web
        );

        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        Assert.Contains(
            "assignedTo",
            await refused.Content.ReadAsStringAsync(),
            StringComparison.Ordinal
        );
        Assert.Equal(HttpStatusCode.OK, unassigned.StatusCode);
    }

    [Fact]
    public async Task AStaleIfMatchIsA412AndTheFreshOneWorks()
    {
        await using WebApplication app = await StartAsync();
        using HttpClient client = ClientFor(app, "editor");
        ProjectResponse created = await CreateAsync(client);

        using HttpRequestMessage stale = new(
            HttpMethod.Put,
            $"{Projects}/{created.Id}"
        )
        {
            Content = JsonContent.Create(Request("Renamed"), options: _web),
        };
        stale.Headers.TryAddWithoutValidation(
            LogbookRoutes.IfMatchHeader,
            "\"999\""
        );
        using HttpResponseMessage staleResponse = await client.SendAsync(stale);
        using HttpRequestMessage delete = new(
            HttpMethod.Delete,
            $"{Projects}/{created.Id}"
        );
        delete.Headers.TryAddWithoutValidation(
            LogbookRoutes.IfMatchHeader,
            created.Etag
        );
        using HttpResponseMessage deleteResponse = await client.SendAsync(
            delete
        );

        Assert.Equal(
            HttpStatusCode.PreconditionFailed,
            staleResponse.StatusCode
        );
        Assert.Equal(
            "application/problem+json",
            staleResponse.Content.Headers.ContentType?.MediaType
        );
        Assert.Equal(HttpStatusCode.NoContent, deleteResponse.StatusCode);
    }

    [Fact]
    public async Task AnUnknownVesselIsA404EvenSignedOut()
    {
        await using WebApplication app = await StartAsync();
        using HttpClient client = ClientFor(app, devUser: null);

        using HttpResponseMessage response = await client.GetAsync(
            "/api/vessels/atlantis/projects"
        );

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    // An edit that can't be audited never looks successful. The failure leaves
    // the pipeline unhandled, which Kestrel and Functions answer with a 500;
    // the test server rethrows it to the client instead.
    [Fact]
    public async Task AFailedAuditAppendFailsTheRequestUnhandled()
    {
        await using WebApplication app = await StartAsync(
            new ThrowingAuditLog()
        );
        using HttpClient client = ClientFor(app, "editor");

        InvalidOperationException failure =
            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                client.PostAsJsonAsync(Projects, Request(), _web)
            );

        Assert.Equal(
            "The audit container refused the append.",
            failure.Message
        );
    }

    // ---- logbook section 3: vessel, roles, then the request; and no-store on
    // every answer, binding failures included ----

    private static HttpRequestMessage Message(
        HttpMethod method,
        string path,
        string? json
    )
    {
        HttpRequestMessage message = new(method, path);
        if (json is not null)
        {
            message.Content = new StringContent(
                json,
                System.Text.Encoding.UTF8,
                "application/json"
            );
        }

        return message;
    }

    public sealed record OrderCase(
        string? DevUser,
        string Method,
        string? IfMatch,
        string Body,
        HttpStatusCode Expected
    );

    public static TheoryData<OrderCase> BadRequestsInOrder() =>
        new()
        {
            new OrderCase(
                null,
                "POST",
                null,
                "malformed",
                HttpStatusCode.Unauthorized
            ),
            new OrderCase(
                "crew",
                "POST",
                null,
                "malformed",
                HttpStatusCode.Forbidden
            ),
            new OrderCase(
                "editor",
                "POST",
                null,
                "malformed",
                HttpStatusCode.BadRequest
            ),
            new OrderCase(
                null,
                "POST",
                null,
                "text",
                HttpStatusCode.Unauthorized
            ),
            new OrderCase(
                "crew",
                "POST",
                null,
                "text",
                HttpStatusCode.Forbidden
            ),
            new OrderCase(
                "editor",
                "POST",
                null,
                "text",
                HttpStatusCode.UnsupportedMediaType
            ),
            new OrderCase(
                null,
                "PUT",
                null,
                "valid",
                HttpStatusCode.Unauthorized
            ),
            new OrderCase(
                "lookout",
                "PUT",
                null,
                "valid",
                HttpStatusCode.Forbidden
            ),
            new OrderCase(
                "crew",
                "PUT",
                null,
                "valid",
                HttpStatusCode.Forbidden
            ),
            new OrderCase(
                "editor",
                "PUT",
                null,
                "valid",
                HttpStatusCode.BadRequest
            ),
            new OrderCase(
                "crew",
                "DELETE",
                null,
                "none",
                HttpStatusCode.Forbidden
            ),
            new OrderCase(
                "editor",
                "DELETE",
                null,
                "none",
                HttpStatusCode.BadRequest
            ),
            new OrderCase(
                "crew",
                "PUT",
                "\"999\"",
                "valid",
                HttpStatusCode.Forbidden
            ),
            new OrderCase(
                "editor",
                "PUT",
                "\"999\"",
                "valid",
                HttpStatusCode.PreconditionFailed
            ),
        };

    [Theory]
    [MemberData(nameof(BadRequestsInOrder))]
    public async Task RolesAreCheckedBeforeTheRequestAndEveryAnswerIsNoStore(
        OrderCase order
    )
    {
        (
            string? devUser,
            string? method,
            string? ifMatch,
            string? body,
            HttpStatusCode expected
        ) = order;
        await using WebApplication app = await StartAsync();
        using HttpClient editor = ClientFor(app, "editor");
        ProjectResponse created = await CreateAsync(editor);
        using HttpClient client = ClientFor(app, devUser);
        string path = method == "POST" ? Projects : $"{Projects}/{created.Id}";
        string? content = body switch
        {
            "malformed" => "{\"title\": ",
            "text" => "Watermaker install",
            "valid" => JsonSerializer.Serialize(Request(), _web),
            _ => null,
        };
        using HttpRequestMessage message = Message(
            new HttpMethod(method),
            path,
            content
        );
        if (body == "text")
        {
            message.Content!.Headers.ContentType =
                new System.Net.Http.Headers.MediaTypeHeaderValue("text/plain");
        }

        if (ifMatch is not null)
        {
            message.Headers.TryAddWithoutValidation(
                LogbookRoutes.IfMatchHeader,
                ifMatch
            );
        }

        using HttpResponseMessage response = await client.SendAsync(message);

        Assert.Equal(expected, response.StatusCode);
        Assert.True(
            response.Headers.CacheControl?.NoStore,
            $"Cache-Control: no-store on {(int)response.StatusCode}"
        );
    }

    [Fact]
    public async Task AnUnknownVesselIsA404BeforeTheBodyIsRead()
    {
        await using WebApplication app = await StartAsync();
        using HttpClient client = ClientFor(app, devUser: null);

        using HttpRequestMessage message = Message(
            HttpMethod.Post,
            "/api/vessels/atlantis/projects",
            "{\"title\": "
        );
        using HttpResponseMessage response = await client.SendAsync(message);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.True(response.Headers.CacheControl?.NoStore);
    }

    // Kestrel enforces IRequestSizeLimitMetadata (a 413); the test server has
    // no size limit feature, so this checks the metadata.
    [Fact]
    public async Task EveryLogbookEndpointCarriesTheBodyCap()
    {
        await using WebApplication app = await StartAsync();

        List<RouteEndpoint> logbook = ((IEndpointRouteBuilder)app)
            .DataSources.SelectMany(source => source.Endpoints)
            .OfType<RouteEndpoint>()
            .Where(endpoint =>
                endpoint.RoutePattern.RawText?.Contains(
                    "/vessels/",
                    StringComparison.Ordinal
                ) == true
            )
            .Where(endpoint =>
                endpoint.RoutePattern.RawText?.EndsWith(
                    "/journal",
                    StringComparison.Ordinal
                ) != true
                && endpoint.RoutePattern.RawText?.Contains(
                    "/posts/",
                    StringComparison.Ordinal
                ) != true
                && endpoint.RoutePattern.RawText?.Contains(
                    "/readings/",
                    StringComparison.Ordinal
                ) != true
            )
            .ToList();

        Assert.Equal(20, logbook.Count);
        Assert.All(logbook, endpoint =>
            Assert.Equal(
                LogbookApi.MaxRequestBytes,
                endpoint
                    .Metadata.GetMetadata<IRequestSizeLimitMetadata>()
                    ?.MaxRequestBodySize
            )
        );
    }

    // The site reads one shape: RFC 9457 with an "errors" map of field names to
    // messages.
    [Fact]
    public async Task AValidationFailureCarriesTheErrorsMap()
    {
        await using WebApplication app = await StartAsync();
        using HttpClient client = ClientFor(app, "editor");

        using HttpResponseMessage response = await client.PostAsJsonAsync(
            Projects,
            Request(title: " ") with
            {
                Category = "Sails",
            },
            _web
        );

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(
            "application/problem+json",
            response.Content.Headers.ContentType?.MediaType
        );
        using JsonDocument body = JsonDocument.Parse(
            await response.Content.ReadAsStringAsync()
        );
        JsonElement errors = body.RootElement.GetProperty("errors");
        Assert.Equal(
            ["title", "category"],
            errors.EnumerateObject().Select(field => field.Name)
        );
        Assert.Equal(400, body.RootElement.GetProperty("status").GetInt32());
    }

    [Fact]
    public async Task AnUnmatchedApiRouteIsNoStoreToo()
    {
        await using WebApplication app = await StartAsync();
        using HttpClient client = ClientFor(app, devUser: null);

        using HttpResponseMessage response = await client.GetAsync(
            "/api/vessels/nasha/nothing-here"
        );

        Assert.True(response.Headers.CacheControl?.NoStore);
    }
}
