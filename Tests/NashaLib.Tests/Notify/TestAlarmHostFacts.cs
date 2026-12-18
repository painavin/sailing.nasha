/*
 * Module Name
 *
 *      TestAlarmHostFacts.cs
 *
 * Reference
 *
 *      docs/architecture/notify/alarm-delivery.md section 10
 *
 * Abstract
 *
 *      POST and GET /api/alerts/test on both hosts: Owner only, the role
 *      checked before the body is read, the body size capped, a send needs an
 *      explicit confirm, one test at a time (409), and no key, email, receipt
 *      or acknowledged_by in any answer.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NashaApi.Apis;
using NashaApi.Helpers;
using NashaFn.Apis.Http;
using NashaLib.Common;
using NashaLib.Notify;
using NashaLib.Settings;
using Xunit;

namespace NashaLib.Tests;

public sealed class TestAlarmHostFacts
{
    private const string Route = "/api/alerts/test";

    private const string Confirmed = "{\"confirm\":true}";

    private static string Big() =>
        $"{{\"confirm\":true,\"padding\":\"{new string('x', TestAlarmRoutes.MaxRequestBytes + 10)}\"}}";

    private static StringContent Json(string json) =>
        new(json, Encoding.UTF8, "application/json");

    private static async Task<WebApplication> StartAsync()
    {
        FakePushover pushover = new();
        FakeAlertRecipients recipients = FakeAlertRecipients.Two();
        FakeSettingsReader settings = new();
        Result<WebApplication> built = NashaWeb.Program.TryBuild(
            [
                "--Nasha:Environment=Local",
                "--Nasha:SiteRoot=/nonexistent-nasha-site",
            ],
            builder =>
            {
                builder.WebHost.UseTestServer();
                builder.Services.AddSingleton<IAlertRecipients>(recipients);
                builder.Services.AddSingleton<IPushoverClient>(pushover);
                builder.Services.AddSingleton<ISettingsReader>(settings);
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

    // ---- NashaWeb

    [Theory]
    [InlineData(null, HttpStatusCode.Unauthorized)]
    [InlineData("crew", HttpStatusCode.Forbidden)]
    [InlineData("lookout", HttpStatusCode.Forbidden)]
    [InlineData("editor", HttpStatusCode.Forbidden)]
    [InlineData("owner", HttpStatusCode.OK)]
    public async Task NashaWebOnlyTheOwnerSendsAndReadsTheTestAlarmBothNoStore(
        string? devUser,
        HttpStatusCode expected
    )
    {
        await using WebApplication app = await StartAsync();
        using HttpClient client = ClientFor(app, devUser);

        using HttpResponseMessage post = await client.PostAsync(
            Route,
            Json(Confirmed)
        );
        using HttpResponseMessage get = await client.GetAsync(Route);

        Assert.Equal(expected, post.StatusCode);
        Assert.Equal(expected, get.StatusCode);
        Assert.True(post.Headers.CacheControl?.NoStore);
        Assert.True(get.Headers.CacheControl?.NoStore);
    }

    [Fact]
    public async Task NashaWebTheRoleIsCheckedBeforeTheBodyAndASendNeedsAConfirmAndABoundedJsonBody()
    {
        await using WebApplication app = await StartAsync();
        using HttpClient owner = ClientFor(app, "owner");
        using HttpClient editor = ClientFor(app, "editor");

        using HttpResponseMessage editorBig = await editor.PostAsync(
            Route,
            Json(Big())
        );
        using HttpResponseMessage ownerBig = await owner.PostAsync(
            Route,
            Json(Big())
        );
        using HttpResponseMessage noConfirm = await owner.PostAsync(
            Route,
            Json("{\"confirm\":false}")
        );
        using HttpResponseMessage notJson = await owner.PostAsync(
            Route,
            new StringContent("send", Encoding.UTF8, "text/plain")
        );

        Assert.Equal(HttpStatusCode.Forbidden, editorBig.StatusCode);
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, ownerBig.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, noConfirm.StatusCode);
        Assert.Contains(
            "confirm",
            await noConfirm.Content.ReadAsStringAsync(),
            StringComparison.Ordinal
        );
        Assert.Equal(HttpStatusCode.UnsupportedMediaType, notJson.StatusCode);
    }

    [Fact]
    public async Task NashaWebASecondSendWhileOneRunsIs409AndNoAnswerHoldsAKeyAnEmailAReceiptOrAcknowledgedBy()
    {
        await using WebApplication app = await StartAsync();
        using HttpClient owner = ClientFor(app, "owner");

        using HttpResponseMessage first = await owner.PostAsync(
            Route,
            Json(Confirmed)
        );
        using HttpResponseMessage second = await owner.PostAsync(
            Route,
            Json(Confirmed)
        );
        using HttpResponseMessage get = await owner.GetAsync(Route);

        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, second.StatusCode);
        string everything =
            await first.Content.ReadAsStringAsync()
            + await second.Content.ReadAsStringAsync()
            + await get.Content.ReadAsStringAsync();
        Assert.Contains(
            "\"status\":\"running\"",
            everything,
            StringComparison.Ordinal
        );
        Assert.Contains("Navin", everything, StringComparison.Ordinal);
        AssertNoSecrets(everything);
    }

    // ---- NashaFn triggers

    private static (
        SendTestAlarm Send,
        GetTestAlarm Get,
        FakePushover Pushover
    ) FnTriggers()
    {
        FakePushover pushover = new();
        TestAlarmService service = new(
            FakeAlertRecipients.Two(),
            pushover,
            new InMemoryAlertMailer(),
            new FakeSettingsReader(),
            new InMemoryTestAlarmStore(),
            new InMemoryAuditLog(),
            TimeProvider.System,
            NullLogger<TestAlarmService>.Instance
        );
        TestAlarmApi api = new(service, new RoleGuard());
        PrincipalReader reader = new(
            Options.Create(
                new NashaOptions { Environment = NashaEnvironment.Local }
            )
        );
        return (
            new SendTestAlarm(reader, api),
            new GetTestAlarm(reader, api),
            pushover
        );
    }

    private static DefaultHttpContext Context(
        string method,
        Role? role,
        string? body = null,
        string contentType = "application/json"
    )
    {
        DefaultHttpContext context = new();
        if (role is { } held)
        {
            string id = ApiHarness.Key(ApiHarness.OwnerId).Value;
            context.Request.Headers[ClientPrincipalHeader.Name] =
                ClientPrincipalHeader.Encode(
                    SignInProviders.Entra,
                    id,
                    id,
                    [held]
                );
        }

        context.Request.Method = method;
        if (body is not null)
        {
            context.Request.ContentType = contentType;
            context.Request.Body = new MemoryStream(
                Encoding.UTF8.GetBytes(body)
            );
        }

        return context;
    }

    private static int? StatusOf(IActionResult result) =>
        (result as ObjectResult)?.StatusCode
        ?? (result as StatusCodeResult)?.StatusCode;

    public static TheoryData<Role?, int> FnCallers() =>
        new()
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
    public async Task NashaFnOnlyTheOwnerSendsAndReadsTheTestAlarmBothNoStore(
        Role? role,
        int expected
    )
    {
        (SendTestAlarm send, GetTestAlarm get, _) = FnTriggers();
        DefaultHttpContext post = Context("POST", role, Confirmed);
        DefaultHttpContext read = Context("GET", role);

        IActionResult posted = await send.Run(
            post.Request,
            CancellationToken.None
        );
        IActionResult got = await get.Run(read.Request, CancellationToken.None);

        Assert.Equal(expected, StatusOf(posted));
        Assert.Equal(expected, StatusOf(got));
        Assert.Equal("no-store", post.Response.Headers.CacheControl.ToString());
        Assert.Equal("no-store", read.Response.Headers.CacheControl.ToString());
    }

    [Fact]
    public async Task NashaFnTheRoleIsCheckedBeforeTheBodyAndASendNeedsAConfirmAndABoundedJsonBody()
    {
        (SendTestAlarm send, _, FakePushover pushover) = FnTriggers();

        IActionResult editorBig = await send.Run(
            Context("POST", Role.Editor, Big()).Request,
            CancellationToken.None
        );
        IActionResult ownerBig = await send.Run(
            Context("POST", Role.Owner, Big()).Request,
            CancellationToken.None
        );
        IActionResult noConfirm = await send.Run(
            Context("POST", Role.Owner, "{\"confirm\":false}").Request,
            CancellationToken.None
        );
        IActionResult notJson = await send.Run(
            Context("POST", Role.Owner, "send", "text/plain").Request,
            CancellationToken.None
        );

        Assert.Equal(403, StatusOf(editorBig));
        Assert.Equal(413, StatusOf(ownerBig));
        Assert.Equal(400, StatusOf(noConfirm));
        Assert.Equal(400, StatusOf(notJson));
        Assert.Empty(pushover.Calls);
    }

    [Fact]
    public async Task NashaFnASecondSendWhileOneRunsIs409AndTheAnswerHoldsNoSecret()
    {
        (SendTestAlarm send, GetTestAlarm get, _) = FnTriggers();

        IActionResult first = await send.Run(
            Context("POST", Role.Owner, Confirmed).Request,
            CancellationToken.None
        );
        IActionResult second = await send.Run(
            Context("POST", Role.Owner, Confirmed).Request,
            CancellationToken.None
        );
        IActionResult read = await get.Run(
            Context("GET", Role.Owner).Request,
            CancellationToken.None
        );

        Assert.Equal(200, StatusOf(first));
        Assert.Equal(409, StatusOf(second));
        AssertNoSecrets(
            System.Text.Json.JsonSerializer.Serialize(
                (first as ObjectResult)?.Value
            )
                + System.Text.Json.JsonSerializer.Serialize(
                    (read as ObjectResult)?.Value
                )
        );
    }

    private static void AssertNoSecrets(string text)
    {
        foreach (
            string secret in new[]
            {
                FakeKeys.Navin,
                FakeKeys.Shannon,
                FakeKeys.NavinEmail,
                FakeKeys.Token,
                "rAAAA",
                "acknowledged_by",
                "acknowledgedBy",
                "pushoverKey",
                "alertEmail",
            }
        )
        {
            Assert.DoesNotContain(
                secret,
                text,
                StringComparison.OrdinalIgnoreCase
            );
        }
    }
}
