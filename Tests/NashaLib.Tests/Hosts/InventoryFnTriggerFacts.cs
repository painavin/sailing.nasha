/*
 * Module Name
 *
 *      InventoryFnTriggerFacts.cs
 *
 * Reference
 *
 *      docs/architecture/inventory/inventory.md section 5
 *
 * Abstract
 *
 *      The five inventory Functions triggers, called with DefaultHttpContext
 *      requests (no Functions host): each sets no-store, checks the role
 *      before reading the body, and turns a bad body into 400.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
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
using Xunit;

namespace NashaLib.Tests;

public class InventoryFnTriggerFacts
{
    private static readonly (
        string Name,
        bool EditOnly,
        string? Body,
        int Status
    )[] _triggers =
    [
        ("GetInventory", false, null, 200),
        ("CreateSpare", true, Json(InventoryFixture.CreateRequest()), 200),
        ("UpdateSpare", true, Json(InventoryFixture.UpdateRequest()), 200),
        ("DeleteSpare", true, null, 204),
        ("UseSpare", true, Json(new UseSpareRequest { Delta = -1 }), 200),
    ];

    public static TheoryData<string, string?, int> ValidCalls()
    {
        TheoryData<string, string?, int> data = [];
        foreach ((string name, _, string? body, int status) in _triggers)
        {
            data.Add(name, body, status);
        }

        return data;
    }

    public static TheoryData<string, string?> Calls()
    {
        TheoryData<string, string?> data = [];
        foreach ((string name, _, string? body, _) in _triggers)
        {
            data.Add(name, body);
        }

        return data;
    }

    public static TheoryData<string, bool, string?, int> Triggers()
    {
        TheoryData<string, bool, string?, int> data = [];
        foreach (
            (string name, bool editOnly, string? body, int status) in _triggers
        )
        {
            data.Add(name, editOnly, body, status);
        }

        return data;
    }

    private static string Json(object body) =>
        JsonSerializer.Serialize(
            body,
            new JsonSerializerOptions(JsonSerializerDefaults.Web)
        );

    [Fact]
    public void EveryInventoryTriggerIsListed()
    {
        string[] found = typeof(GetInventory)
            .Assembly.GetTypes()
            .Where(type =>
                type.GetMethod("Run")
                    ?.GetParameters()
                    .Select(parameter =>
                        parameter
                            .GetCustomAttribute<HttpTriggerAttribute>()
                            ?.Route
                    )
                    .Any(route =>
                        route?.Contains("/inventory", StringComparison.Ordinal)
                        == true
                    ) == true
            )
            .Select(type => type.Name)
            .Where(name =>
                !name.Contains("Attachment", StringComparison.Ordinal)
            )
            .Order(StringComparer.Ordinal)
            .ToArray();

        Assert.Equal(
            Triggers()
                .Select(row => (string)row[0])
                .Order(StringComparer.Ordinal),
            found
        );
    }

    [Theory]
    [MemberData(nameof(ValidCalls))]
    public async Task AnEditorsValidCallSucceedsAndIsNoStore(
        string name,
        string? body,
        int status
    )
    {
        InventoryFixture fixture = new();

        (int actual, HttpContext context) = await RunAsync(
            fixture,
            name,
            LogbookCaller.Editor,
            body
        );

        Assert.Equal(status, actual);
        Assert.Equal(
            PerUserResponse.CacheControl,
            context.Response.Headers.CacheControl.ToString()
        );
        Assert.Equal(
            name == "GetInventory" ? 0 : 1,
            fixture.Audit.Entries.Count
        );
    }

    [Theory]
    [MemberData(nameof(Calls))]
    public async Task AnAnonymousCallIsNotFoundAndNothingChanges(
        string name,
        string? body
    )
    {
        InventoryFixture fixture = new();

        (int actual, _) = await RunAsync(
            fixture,
            name,
            LogbookCaller.Anonymous,
            body
        );

        Assert.Equal(404, actual);
        Assert.Empty(fixture.Audit.Entries);
        Assert.Equal(1, fixture.Store.Get(InventoryFixture.SpareId).OnHand);
    }

    [Theory]
    [MemberData(nameof(Triggers))]
    public async Task CrewAndLookoutReadTheListAndWriteNothing(
        string name,
        bool editOnly,
        string? body,
        int status
    )
    {
        foreach (
            LogbookCaller caller in new[]
            {
                LogbookCaller.Crew,
                LogbookCaller.Lookout,
            }
        )
        {
            InventoryFixture fixture = new();

            (int actual, _) = await RunAsync(fixture, name, caller, body);

            Assert.Equal(editOnly ? 404 : status, actual);
            Assert.Empty(editOnly ? fixture.Audit.Entries : []);
            Assert.Equal(1, fixture.Store.Get(InventoryFixture.SpareId).OnHand);
        }
    }

    [Theory]
    [InlineData("CreateSpare")]
    [InlineData("UpdateSpare")]
    [InlineData("UseSpare")]
    public async Task ABrokenBodyIsA400(string name)
    {
        (int actual, _) = await RunAsync(
            new InventoryFixture(),
            name,
            LogbookCaller.Editor,
            "{ not json"
        );

        Assert.Equal(400, actual);
    }

    [Theory]
    [InlineData("CreateSpare")]
    [InlineData("UseSpare")]
    public async Task ABodyIsNotReadForACallerWhoMayNotUseTheRoute(string name)
    {
        // A Guest's body is never read: the answer is 404, not 400.
        (int actual, _) = await RunAsync(
            new InventoryFixture(),
            name,
            LogbookCaller.Guest,
            "{ not json"
        );

        Assert.Equal(404, actual);
    }

    private static async Task<(int Status, HttpContext Context)> RunAsync(
        InventoryFixture fixture,
        string name,
        LogbookCaller caller,
        string? body
    )
    {
        Type type = typeof(GetInventory).Assembly.GetType(
            $"NashaFn.Apis.Http.{name}",
            throwOnError: true
        )!;
        PrincipalReader reader = new(
            Microsoft.Extensions.Options.Options.Create(
                new NashaOptions { Environment = NashaEnvironment.Prod }
            )
        );
        object trigger = Activator.CreateInstance(type, reader, fixture.Api)!;
        DefaultHttpContext context = new();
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

        if (body is not null)
        {
            context.Request.ContentType = "application/json";
            context.Request.Body = new MemoryStream(
                Encoding.UTF8.GetBytes(body)
            );
        }

        object[] arguments = type.GetMethod("Run")!
            .GetParameters()
            .Select(parameter =>
                parameter.Name switch
                {
                    "request" => (object)context.Request,
                    "vesselId" => "nasha",
                    "spareId" => InventoryFixture.SpareId,
                    "cancellationToken" => CancellationToken.None,
                    _ => throw new InvalidOperationException(
                        $"{name} has an unexpected parameter {parameter.Name}."
                    ),
                }
            )
            .ToArray();
        IActionResult result = await (Task<IActionResult>)
            type.GetMethod("Run")!.Invoke(trigger, arguments)!;
        int status = Assert
            .IsAssignableFrom<IStatusCodeActionResult>(result)
            .StatusCode
            ?? 200;
        return (status, context);
    }
}
