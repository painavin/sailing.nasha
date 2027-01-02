/*
 * Module Name
 *
 *      MoneyFnTriggerFacts.cs
 *
 * Reference
 *
 *      docs/architecture/logbook/money-card.md section 4
 *
 * Abstract
 *
 *      The Money Functions trigger, called with a DefaultHttpContext (no
 *      Functions host): it is a GET on the one route, sets no-store, reads
 *      the query and answers 404 to every caller who is not an Editor or
 *      Owner.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Linq;
using System.Reflection;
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

namespace NashaLib.Tests;

public class MoneyFnTriggerFacts
{
    private static async Task<(int Status, HttpContext Context)> RunAsync(
        LogbookCaller caller,
        string query = "?area=Projects"
    )
    {
        InMemoryLogbookStore store = new();
        MoneyApi api = new(
            store,
            store,
            new FakeSpareStore(),
            new RoleGuard(),
            new TestOptionsMonitor<LogbookOptions>(new LogbookOptions()),
            new FixedTimeProvider(LogbookApiFixture.Now)
        );
        PrincipalReader reader = new(
            Microsoft.Extensions.Options.Options.Create(
                new NashaOptions { Environment = NashaEnvironment.Prod }
            )
        );
        DefaultHttpContext context = new();
        context.Request.QueryString = new QueryString(query);
        NashaPrincipal principal = LogbookApiFixture.As(caller);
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

        IActionResult result = await new GetMoney(reader, api).Run(
            context.Request,
            "nasha",
            CancellationToken.None
        );
        int status = Assert
            .IsAssignableFrom<IStatusCodeActionResult>(result)
            .StatusCode
            ?? 200;
        return (status, context);
    }

    [Fact]
    public void TheTriggerIsOneGetOnTheMoneyRoute()
    {
        HttpTriggerAttribute trigger = typeof(GetMoney)
            .GetMethod("Run")!
            .GetParameters()
            .Select(parameter =>
                parameter.GetCustomAttribute<HttpTriggerAttribute>()
            )
            .Single(attribute => attribute is not null)!;

        Assert.Equal(MoneyRoutes.Money, trigger.Route);
        Assert.Equal(["get"], trigger.Methods!);
    }

    [Theory]
    [InlineData(LogbookCaller.Editor)]
    [InlineData(LogbookCaller.Owner)]
    public async Task AnEditorOrOwnerGetsTheAnswerAsNoStore(
        LogbookCaller caller
    )
    {
        (int status, HttpContext context) = await RunAsync(caller);

        Assert.Equal(200, status);
        Assert.Equal(
            PerUserResponse.CacheControl,
            context.Response.Headers.CacheControl.ToString()
        );
    }

    [Theory]
    [InlineData(LogbookCaller.Anonymous)]
    [InlineData(LogbookCaller.Guest)]
    [InlineData(LogbookCaller.Lookout)]
    [InlineData(LogbookCaller.Crew)]
    public async Task EveryOtherCallerGets404(LogbookCaller caller)
    {
        (int status, HttpContext context) = await RunAsync(caller);

        Assert.Equal(404, status);
        Assert.Equal(
            PerUserResponse.CacheControl,
            context.Response.Headers.CacheControl.ToString()
        );
    }

    [Theory]
    [InlineData("?area=Projects&period=lately")]
    [InlineData("?area=Projects&group=kind")]
    [InlineData("")]
    public async Task ABadQueryIsA400(string query)
    {
        (int status, _) = await RunAsync(LogbookCaller.Editor, query);

        Assert.Equal(400, status);
    }
}
