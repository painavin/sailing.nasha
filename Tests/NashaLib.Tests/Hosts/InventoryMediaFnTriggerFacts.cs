/*
 * Module Name
 *
 *      InventoryMediaFnTriggerFacts.cs
 *
 * Reference
 *
 *      docs/architecture/inventory/inventory.md section 5
 *
 * Abstract
 *
 *      The five Function triggers for an item's files: listed, refused with a
 *      404 before any body is read, no-store, and the write routes without a
 *      body refuse a cross-site call.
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
using M = NashaLib.Tests.InventoryMediaFixture;

namespace NashaLib.Tests;

public class InventoryMediaFnTriggerFacts
{
    // Name, whether it writes, whether it carries a body, status for an
    // Editor.
    public static TheoryData<string, bool, bool, int> Triggers() =>
        new()
        {
            { "RequestSpareAttachmentUpload", true, true, 200 },
            { "RenewSpareAttachmentUpload", true, false, 200 },
            { "CompleteSpareAttachmentUpload", true, false, 200 },
            { "GetSpareAttachmentReadLink", false, false, 200 },
            { "UpdateSpareAttachment", true, true, 200 },
            { "DeleteSpareAttachment", true, false, 200 },
        };

    public static TheoryData<string, bool> Bodies() =>
        new()
        {
            { "RequestSpareAttachmentUpload", true },
            { "RenewSpareAttachmentUpload", false },
            { "CompleteSpareAttachmentUpload", false },
            { "GetSpareAttachmentReadLink", false },
            { "UpdateSpareAttachment", true },
            { "DeleteSpareAttachment", false },
        };

    [Fact]
    public void EveryFileTriggerIsListed()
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
                        route?.Contains(
                            "/attachments",
                            StringComparison.Ordinal
                        ) == true
                        && route.Contains(
                            "/inventory",
                            StringComparison.Ordinal
                        )
                    ) == true
            )
            .Select(type => type.Name)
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
    [MemberData(nameof(Triggers))]
    public async Task AnEditorIsAnsweredAndNoStore(
        string name,
        bool writes,
        bool hasBody,
        int status
    )
    {
        M fixture = new();
        await fixture.SeedAsync();

        (int actual, HttpContext context) = await RunAsync(
            fixture,
            name,
            LogbookCaller.Editor,
            hasBody
        );

        Assert.Equal(status, actual);
        Assert.Equal(
            PerUserResponse.CacheControl,
            context.Response.Headers.CacheControl.ToString()
        );
        // Completing a Ready file again changes nothing, so writes no entry.
        Assert.Equal(
            writes && name != "CompleteSpareAttachmentUpload",
            fixture.Audit.Entries.Count > 0
        );
    }

    [Theory]
    [MemberData(nameof(Bodies))]
    public async Task AnAnonymousCallIsNotFoundAndNothingChanges(
        string name,
        bool hasBody
    )
    {
        M fixture = new();
        await fixture.SeedAsync();

        (int actual, _) = await RunAsync(
            fixture,
            name,
            LogbookCaller.Anonymous,
            hasBody
        );

        Assert.Equal(404, actual);
        Assert.Empty(fixture.Audit.Entries);
        Assert.Equal(3, (await fixture.StoredAsync()).Attachments.Count);
    }

    [Theory]
    [MemberData(nameof(Triggers))]
    public async Task CrewAndLookoutReadAndWriteNothing(
        string name,
        bool writes,
        bool hasBody,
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
            M fixture = new();
            await fixture.SeedAsync();

            (int actual, _) = await RunAsync(fixture, name, caller, hasBody);

            Assert.Equal(writes ? 404 : status, actual);
            Assert.Empty(fixture.Audit.Entries);
            Assert.Equal(3, (await fixture.StoredAsync()).Attachments.Count);
        }
    }

    [Fact]
    public async Task ABrokenBodyIsA400ButNeverReadForAGuest()
    {
        M fixture = new();
        await fixture.SeedAsync();

        (int editor, _) = await RunAsync(
            fixture,
            "RequestSpareAttachmentUpload",
            LogbookCaller.Editor,
            hasBody: true,
            body: "{ not json"
        );
        (int guest, _) = await RunAsync(
            fixture,
            "RequestSpareAttachmentUpload",
            LogbookCaller.Guest,
            hasBody: true,
            body: "{ not json"
        );

        Assert.Equal(400, editor);
        Assert.Equal(404, guest);
    }

    [Theory]
    [InlineData("RenewSpareAttachmentUpload")]
    [InlineData("CompleteSpareAttachmentUpload")]
    public async Task ACrossSiteCallIsRefusedAndNothingChanges(string name)
    {
        M fixture = new();
        await fixture.SeedAsync();

        (int actual, _) = await RunAsync(
            fixture,
            name,
            LogbookCaller.Editor,
            hasBody: false,
            crossSite: true
        );

        Assert.Equal(403, actual);
        Assert.Empty(fixture.Audit.Entries);
    }

    private static async Task<(int Status, HttpContext Context)> RunAsync(
        M fixture,
        string name,
        LogbookCaller caller,
        bool hasBody,
        string? body = null,
        bool crossSite = false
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
        CrossSiteCheck check = new(
            new TestOptionsMonitor<SiteOptions>(new SiteOptions())
        );
        object[] constructorArguments = type.GetConstructors()[0]
            .GetParameters()
            .Select(parameter =>
                parameter.ParameterType switch
                {
                    Type t when t == typeof(PrincipalReader) => (object)reader,
                    Type t when t == typeof(CrossSiteCheck) => check,
                    Type t when t == typeof(InventoryApi) => fixture.Inventory,
                    Type t when t == typeof(InventoryMediaApi) => fixture.Api,
                    _ => throw new InvalidOperationException(
                        $"{name} takes an unexpected {parameter.ParameterType}."
                    ),
                }
            )
            .ToArray();
        object trigger = Activator.CreateInstance(type, constructorArguments)!;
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

        if (crossSite)
        {
            context.Request.Headers[CrossSiteCheck.FetchSite] = "cross-site";
        }

        if (hasBody)
        {
            context.Request.ContentType = "application/json";
            context.Request.Body = new MemoryStream(
                Encoding.UTF8.GetBytes(
                    body
                        ?? JsonSerializer.Serialize(
                            M.PhotoRequest(),
                            new JsonSerializerOptions(
                                JsonSerializerDefaults.Web
                            )
                        )
                )
            );
        }

        object[] arguments = type.GetMethod("Run")!
            .GetParameters()
            .Select(parameter =>
                parameter.Name switch
                {
                    "request" => (object)context.Request,
                    "vesselId" => "nasha",
                    "spareId" => M.SpareId,
                    "attachmentId" => name is "RenewSpareAttachmentUpload"
                        ? M.PendingId
                        : M.ReadyId,
                    "cancellationToken" => CancellationToken.None,
                    _ => throw new InvalidOperationException(
                        $"{name} has an unexpected parameter {parameter.Name}."
                    ),
                }
            )
            .ToArray();
        IActionResult result = await (Task<IActionResult>)
            type.GetMethod("Run")!.Invoke(trigger, arguments)!;
        int status = result switch
        {
            ObjectResult { StatusCode: { } code } => code,
            IStatusCodeActionResult { StatusCode: { } code } => code,
            _ => 200,
        };
        return (status, context);
    }
}
