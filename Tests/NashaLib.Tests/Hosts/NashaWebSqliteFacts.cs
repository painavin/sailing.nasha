/*
 * Module Name
 *
 *      NashaWebSqliteFacts.cs
 *
 * Reference
 *
 *      docs/architecture/tech-stack.md section 8
 *
 * Abstract
 *
 *      NashaWeb in Local with Nasha:Storage:Provider=Sqlite shows the
 *      projects already in the same file, and dev sign-in records its users in that file's people list.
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
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using NashaLib.Common;
using NashaLib.Logbook;
using NashaLib.People;
using Xunit;

namespace NashaLib.Tests;

public sealed class NashaWebSqliteFacts : IDisposable
{
    private readonly TempSqliteFile _file = new();

    public void Dispose() => _file.Dispose();

    private async Task SeedAsync()
    {
        IConfigurationRoot configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(
                new Dictionary<string, string?>
                {
                    [NashaOptions.EnvironmentKey] = "Local",
                    [
                        $"{StorageOptions.SectionName}:{nameof(StorageOptions.Provider)}"
                    ] = "Sqlite",
                    [
                        $"{StorageOptions.SectionName}:{nameof(StorageOptions.SqlitePath)}"
                    ] = _file.DatabasePath,
                }
            )
            .Build();
        await using ServiceProvider services = new ServiceCollection()
            .AddSingleton<INashaConsole>(
                new FakeConsole(isInputInteractive: false)
            )
            .AddNashaLib(configuration)
            .AddNashaStorage(configuration)
            .AddNashaCommands()
            .BuildServiceProvider();

        ILogbookStore store = services.GetRequiredService<ILogbookStore>();
        DateTimeOffset now = DateTimeOffset.Parse("2025-11-18T12:00:00Z");
        AuditStamp stamp = new("seed", now, "seed", now);
        foreach (
            (string title, ProjectStatus status) in new[]
            {
                ("Replace the demo hatch", ProjectStatus.Active),
                ("Check the demo faucet", ProjectStatus.Planned),
            }
        )
        {
            Result<Versioned<Project>> created = await store.CreateProjectAsync(
                new Project(
                    LogbookIds.NewId(),
                    Vessels.Nasha,
                    title,
                    null,
                    "Rigging",
                    ProjectPriority.Normal,
                    status,
                    null,
                    null,
                    null,
                    null,
                    null,
                    stamp
                ),
                CancellationToken.None
            );
            Assert.True(created.IsSuccess, created.Error?.Message);
        }
    }

    [Fact]
    public async Task NashaWebListsTheSeededProjectsAndRecordsTheDevSignIn()
    {
        await SeedAsync();
        Result<WebApplication> built = NashaWeb.Program.TryBuild(
            [
                "--Nasha:Environment=Local",
                "--Nasha:SiteRoot=/nonexistent-nasha-site",
                "--Nasha:Storage:Provider=Sqlite",
                $"--Nasha:Storage:SqlitePath={_file.DatabasePath}",
            ],
            builder => builder.WebHost.UseTestServer()
        );
        Assert.True(built.IsSuccess, built.Error?.Message);
        await using WebApplication app = built.Value;
        await app.StartAsync();
        using HttpClient client = new(app.GetTestServer().CreateHandler())
        {
            BaseAddress = new Uri("http://localhost"),
        };

        using HttpResponseMessage login = await client.GetAsync(
            "/.auth/login/dev?user=owner&name=Pat"
        );
        string cookie = string.Join(
            "; ",
            login
                .Headers.GetValues("Set-Cookie")
                .Select(set => set.Split(';')[0])
                .Where(set => !set.EndsWith('='))
        );
        // The sign-in goes through the real roles function code, as the site's
        // does.
        using HttpResponseMessage me = await Send(client, "/.auth/me", cookie);
        using HttpResponseMessage projects = await Send(
            client,
            "/api/vessels/nasha/projects?view=All",
            cookie
        );

        Assert.Equal(HttpStatusCode.OK, projects.StatusCode);
        JsonElement body = JsonDocument
            .Parse(await projects.Content.ReadAsStringAsync())
            .RootElement.GetProperty("pane");
        Assert.Equal(2, body.GetProperty("total").GetInt32());
        Assert.Equal(
            ["Check the demo faucet", "Replace the demo hatch"],
            body.GetProperty("items")
                .EnumerateArray()
                .Select(item =>
                    item.GetProperty("project").GetProperty("title").GetString()
                )
                .Order(StringComparer.Ordinal)
        );
        PortalPerson person = Assert.Single(
            await app
                .Services.GetRequiredService<IPeopleDirectory>()
                .ListAsync(CancellationToken.None)
        );
        Assert.Equal("Pat", person.DisplayName);
    }

    [Fact]
    public async Task TheStatusMigrationRunsLocallyAgainstTheSqliteFile()
    {
        await SeedAsync();
        IConfigurationRoot configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(
                new Dictionary<string, string?>
                {
                    [NashaOptions.EnvironmentKey] = "Local",
                    [
                        $"{StorageOptions.SectionName}:{nameof(StorageOptions.Provider)}"
                    ] = "Sqlite",
                    [
                        $"{StorageOptions.SectionName}:{nameof(StorageOptions.SqlitePath)}"
                    ] = _file.DatabasePath,
                }
            )
            .Build();
        FakeConsole console = new(isInputInteractive: false);
        await using ServiceProvider services = new ServiceCollection()
            .AddSingleton<INashaConsole>(console)
            .AddNashaLib(configuration)
            .AddNashaStorage(configuration)
            .AddNashaCommands()
            .BuildServiceProvider();

        Result result = await services
            .GetRequiredService<MigrateStatusesCommand>()
            .RunAsync(
                new MigrateStatusesOptions { Apply = true },
                CancellationToken.None
            );

        Assert.True(result.IsSuccess, result.Error?.Message);
        Assert.Contains(
            "Already Active: 1",
            console.OutWriter.ToString(),
            StringComparison.Ordinal
        );
    }

    [Theory]
    [InlineData("Testing")]
    [InlineData("InProgress")]
    public async Task TheRetiredStatusNamesAreRefusedWith400ButActiveIsAccepted(
        string retired
    )
    {
        Result<WebApplication> built = NashaWeb.Program.TryBuild(
            [
                "--Nasha:Environment=Local",
                "--Nasha:SiteRoot=/nonexistent-nasha-site",
                "--Nasha:Storage:Provider=Sqlite",
                $"--Nasha:Storage:SqlitePath={_file.DatabasePath}",
            ],
            builder => builder.WebHost.UseTestServer()
        );
        Assert.True(built.IsSuccess, built.Error?.Message);
        await using WebApplication app = built.Value;
        await app.StartAsync();
        using HttpClient client = new(app.GetTestServer().CreateHandler())
        {
            BaseAddress = new Uri("http://localhost"),
        };
        using HttpResponseMessage login = await client.GetAsync(
            "/.auth/login/dev?user=owner&name=Pat"
        );
        string cookie = string.Join(
            "; ",
            login
                .Headers.GetValues("Set-Cookie")
                .Select(set => set.Split(';')[0])
                .Where(set => !set.EndsWith('='))
        );
        using HttpResponseMessage me = await Send(client, "/.auth/me", cookie);

        async Task<HttpStatusCode> PostAsync(string status)
        {
            HttpRequestMessage request = new(
                HttpMethod.Post,
                "/api/vessels/nasha/projects"
            )
            {
                Content = new StringContent(
                    $$"""{"title":"Mast check","description":null,"category":"Rigging","priority":"Normal","status":"{{status}}","blockedReason":null}""",
                    System.Text.Encoding.UTF8,
                    "application/json"
                ),
            };
            request.Headers.Add("Cookie", cookie);
            using HttpResponseMessage response = await client.SendAsync(
                request
            );
            return response.StatusCode;
        }

        Assert.Equal(HttpStatusCode.BadRequest, await PostAsync(retired));
        Assert.Equal(HttpStatusCode.OK, await PostAsync("Active"));
        using HttpResponseMessage oldView = await Send(
            client,
            $"/api/vessels/nasha/projects?view={retired}",
            cookie
        );
        using HttpResponseMessage activeView = await Send(
            client,
            "/api/vessels/nasha/projects?view=Active",
            cookie
        );
        Assert.Equal(HttpStatusCode.BadRequest, oldView.StatusCode);
        Assert.Equal(HttpStatusCode.OK, activeView.StatusCode);
    }

    private static Task<HttpResponseMessage> Send(
        HttpClient client,
        string path,
        string cookie
    )
    {
        HttpRequestMessage request = new(HttpMethod.Get, path);
        request.Headers.Add("Cookie", cookie);
        return client.SendAsync(request);
    }
}
