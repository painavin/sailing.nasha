/*
 * Module Name
 *
 *      OpenApiSnapshotFacts.cs
 *
 * Reference
 *
 *      docs/architecture/logbook/logbook.md section 1
 *
 * Abstract
 *
 *      The committed OpenAPI document (Webs/NashaSite/src/api/openapi.json)
 *      must match what NashaWeb publishes, so the site's generated TypeScript
 *      types never drift from the API. Set NASHA_UPDATE_OPENAPI=1 to rewrite
 *      the snapshot after a deliberate API change.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using NashaLib.Common;
using NashaWeb.Helpers;
using Xunit;

namespace NashaLib.Tests;

public class OpenApiSnapshotFacts
{
    private const string SnapshotPath =
        "../../Webs/NashaSite/src/api/openapi.json";

    private const string UpdateVariable = "NASHA_UPDATE_OPENAPI";

    private static readonly JsonSerializerOptions _indented = new()
    {
        WriteIndented = true,
        IndentSize = 2,
    };

    private static async Task<JsonNode> PublishedDocumentAsync()
    {
        Result<WebApplication> built = NashaWeb.Program.TryBuild(
            [
                "--Nasha:Environment=Local",
                "--Nasha:SiteRoot=/nonexistent-nasha-site",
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
        JsonObject document = JsonNode
            .Parse(await client.GetStringAsync("/openapi/v1.json"))!
            .AsObject();

        // The test server's address isn't part of the contract.
        document.Remove("servers");
        return document;
    }

    [Fact]
    public async Task CommittedDocumentMatchesWhatNashaWebPublishes()
    {
        JsonNode published = await PublishedDocumentAsync();
        string path = SiteFiles.ResolveSiteRoot(SnapshotPath);

        if (Environment.GetEnvironmentVariable(UpdateVariable) == "1")
        {
            await File.WriteAllTextAsync(
                path,
                published.ToJsonString(_indented).ReplaceLineEndings("\n")
                    + "\n"
            );
            return;
        }

        Assert.True(
            File.Exists(path),
            $"No OpenAPI snapshot at {path}. Run the tests once with {UpdateVariable}=1."
        );
        JsonNode? committed = JsonNode.Parse(await File.ReadAllTextAsync(path));
        Assert.True(
            JsonNode.DeepEquals(published, committed),
            $"The API changed but {SnapshotPath} wasn't updated. Run `{UpdateVariable}=1 dotnet test -m:1`, then `pnpm api:types` in Webs/NashaSite, and commit both."
        );
    }
}
