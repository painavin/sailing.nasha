/*
 * Module Name
 *
 *      BasemapHostFacts.cs
 *
 * Abstract
 *
 *      /basemap through NashaWeb: Range (206), HEAD, validators, content types,
 *      the missing-file 404, option validation, and refusal of traversal and
 *      anything off the allow patterns. Uses fixture files in a temp folder,
 *      never the real basemap.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Options;
using NashaLib.Common;
using NashaLib.Mapping.Basemap;
using NashaLib.Mapping.GeoNames;
using NashaLib.Tracking;
using Xunit;

namespace NashaLib.Tests;

public sealed class BasemapHostFacts : IDisposable
{
    private readonly string _dir = Path.Combine(
        Path.GetTempPath(),
        "nasha-basemap-" + Guid.NewGuid().ToString("N")
    );

    private readonly byte[] _tiles = Enumerable
        .Range(0, 1000)
        .Select(byteIdx => (byte)(byteIdx % 251))
        .ToArray();

    public BasemapHostFacts()
    {
        Directory.CreateDirectory(
            Path.Combine(_dir, "fonts", "Noto Sans Regular")
        );
        Directory.CreateDirectory(Path.Combine(_dir, "sprites"));
        File.WriteAllBytes(Path.Combine(_dir, "test.pmtiles"), _tiles);
        File.WriteAllBytes(
            Path.Combine(_dir, "fonts", "Noto Sans Regular", "0-255.pbf"),
            [1, 2, 3]
        );
        File.WriteAllText(Path.Combine(_dir, "sprites", "light.json"), "{}");
        File.WriteAllBytes(
            Path.Combine(_dir, "sprites", "light@2x.png"),
            [137, 80, 78, 71]
        );
        File.WriteAllText(
            Path.Combine(Path.GetTempPath(), "nasha-basemap-secret.txt"),
            "secret"
        );
    }

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private async Task<(WebApplication App, HttpClient Client)> StartAsync(
        string? directory = null,
        string? places = null
    )
    {
        Result<WebApplication> built = NashaWeb.Program.TryBuild(
            [
                "--Nasha:Environment=Local",
                "--Nasha:SiteRoot=/nonexistent-nasha-site",
                $"--Nasha:Basemap:Directory={directory ?? _dir}",
                "--Nasha:Basemap:File=test.pmtiles",
                $"--Nasha:Places:File={places ?? Path.Combine(_dir, "places.pmtiles")}",
            ],
            builder => builder.WebHost.UseTestServer()
        );
        Assert.True(built.IsSuccess, built.Error?.Message);
        await built.Value.StartAsync();
        return (
            built.Value,
            new HttpClient(built.Value.GetTestServer().CreateHandler())
            {
                BaseAddress = new Uri("http://localhost"),
            }
        );
    }

    [Fact]
    public async Task Tiles_full_response_has_length_validators_and_accept_ranges()
    {
        (WebApplication? app, HttpClient? client) = await StartAsync();
        await using WebApplication _ = app;
        HttpResponseMessage response = await client.GetAsync(
            "/basemap/tiles.pmtiles"
        );

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(
            "application/octet-stream",
            response.Content.Headers.ContentType?.MediaType
        );
        Assert.Equal(1000, response.Content.Headers.ContentLength);
        Assert.Equal("bytes", response.Headers.AcceptRanges.Single());
        Assert.NotNull(response.Headers.ETag);
        Assert.NotNull(response.Content.Headers.LastModified);
        Assert.Contains("max-age", response.Headers.CacheControl?.ToString());
        Assert.Equal(_tiles, await response.Content.ReadAsByteArrayAsync());
    }

    // The Owner's analyzer map reads the GeoNames file by range from the same
    // prefix.
    [Fact]
    public async Task The_geonames_file_is_served_by_range_and_a_missing_one_is_a_plain_404()
    {
        File.WriteAllBytes(Path.Combine(_dir, "places.pmtiles"), _tiles);
        (WebApplication? app, HttpClient? client) = await StartAsync();
        await using WebApplication _ = app;
        HttpRequestMessage request = new(
            HttpMethod.Get,
            "/basemap/geonames.pmtiles"
        )
        {
            Headers = { Range = new RangeHeaderValue(10, 19) },
        };
        HttpResponseMessage response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.PartialContent, response.StatusCode);
        Assert.Equal(
            _tiles[10..20],
            await response.Content.ReadAsByteArrayAsync()
        );

        (WebApplication? other, HttpClient? otherClient) = await StartAsync(
            places: Path.Combine(_dir, "none.pmtiles")
        );
        await using WebApplication _2 = other;
        Assert.Equal(
            HttpStatusCode.NotFound,
            (await otherClient.GetAsync("/basemap/geonames.pmtiles")).StatusCode
        );
    }

    [Fact]
    public async Task The_seamap_file_is_served_by_range_and_a_missing_one_is_a_plain_404()
    {
        (WebApplication? app, HttpClient? client) = await StartAsync();
        await using WebApplication _ = app;
        Assert.Equal(
            HttpStatusCode.NotFound,
            (await client.GetAsync("/basemap/seamap.pmtiles")).StatusCode
        );

        File.WriteAllBytes(
            Path.Combine(_dir, BasemapOptions.DefaultLocalSeamapFile),
            _tiles
        );
        HttpRequestMessage request = new(
            HttpMethod.Get,
            "/basemap/seamap.pmtiles"
        )
        {
            Headers = { Range = new RangeHeaderValue(10, 19) },
        };
        HttpResponseMessage response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.PartialContent, response.StatusCode);
        Assert.Equal(
            _tiles[10..20],
            await response.Content.ReadAsByteArrayAsync()
        );
    }

    [Fact]
    public async Task Tiles_range_returns_206_with_content_range()
    {
        (WebApplication? app, HttpClient? client) = await StartAsync();
        await using WebApplication _ = app;
        HttpRequestMessage request = new(
            HttpMethod.Get,
            "/basemap/tiles.pmtiles"
        )
        {
            Headers = { Range = new RangeHeaderValue(10, 19) },
        };
        HttpResponseMessage response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.PartialContent, response.StatusCode);
        Assert.Equal(
            "bytes 10-19/1000",
            response.Content.Headers.ContentRange?.ToString()
        );
        Assert.Equal(10, response.Content.Headers.ContentLength);
        Assert.Equal(
            _tiles[10..20],
            await response.Content.ReadAsByteArrayAsync()
        );
    }

    [Fact]
    public async Task Tiles_range_past_the_end_is_416()
    {
        (WebApplication? app, HttpClient? client) = await StartAsync();
        await using WebApplication _ = app;
        HttpRequestMessage request = new(
            HttpMethod.Get,
            "/basemap/tiles.pmtiles"
        )
        {
            Headers = { Range = new RangeHeaderValue(5000, 6000) },
        };

        Assert.Equal(
            HttpStatusCode.RequestedRangeNotSatisfiable,
            (await client.SendAsync(request)).StatusCode
        );
    }

    [Fact]
    public async Task Tiles_head_has_headers_and_no_body()
    {
        (WebApplication? app, HttpClient? client) = await StartAsync();
        await using WebApplication _ = app;
        HttpResponseMessage response = await client.SendAsync(
            new HttpRequestMessage(HttpMethod.Head, "/basemap/tiles.pmtiles")
        );

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(1000, response.Content.Headers.ContentLength);
        Assert.Equal("bytes", response.Headers.AcceptRanges.Single());
        Assert.Empty(await response.Content.ReadAsByteArrayAsync());
    }

    [Fact]
    public async Task Tiles_if_none_match_with_the_etag_is_304()
    {
        (WebApplication? app, HttpClient? client) = await StartAsync();
        await using WebApplication _ = app;
        EntityTagHeaderValue etag = (
            await client.GetAsync("/basemap/tiles.pmtiles")
        )
            .Headers
            .ETag!;
        HttpRequestMessage request = new(
            HttpMethod.Get,
            "/basemap/tiles.pmtiles"
        )
        {
            Headers = { IfNoneMatch = { etag } },
        };

        Assert.Equal(
            HttpStatusCode.NotModified,
            (await client.SendAsync(request)).StatusCode
        );
    }

    [Fact]
    public async Task Missing_tiles_file_is_404_naming_where_it_looked_and_the_guide()
    {
        string empty = Path.Combine(_dir, "empty");
        Directory.CreateDirectory(empty);
        (WebApplication? app, HttpClient? client) = await StartAsync(empty);
        await using WebApplication _ = app;
        HttpResponseMessage response = await client.GetAsync(
            "/basemap/tiles.pmtiles"
        );
        string body = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Contains(empty, body);
        Assert.Contains(
            "docs/architecture/mapping/basemap-and-places.md",
            body
        );
    }

    [Theory]
    [InlineData(
        "/basemap/fonts/Noto%20Sans%20Regular/0-255.pbf",
        "application/x-protobuf"
    )]
    [InlineData("/basemap/sprites/light.json", "application/json")]
    [InlineData("/basemap/sprites/light@2x.png", "image/png")]
    public async Task Glyphs_and_sprites_have_their_content_types(
        string url,
        string contentType
    )
    {
        (WebApplication? app, HttpClient? client) = await StartAsync();
        await using WebApplication _ = app;
        HttpResponseMessage response = await client.GetAsync(url);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(
            contentType,
            response.Content.Headers.ContentType?.MediaType
        );
        Assert.Contains("max-age", response.Headers.CacheControl?.ToString());
    }

    [Theory]
    [InlineData("/basemap/fonts/..%2F..%2Ffonts/0-255.pbf")]
    [InlineData("/basemap/fonts/%2E%2E/0-255.pbf")]
    [InlineData("/basemap/fonts/Noto%20Sans%20Regular/..%2Ftest.pmtiles")]
    [InlineData("/basemap/fonts/Noto%20Sans%20Regular/0-255.txt")]
    [InlineData("/basemap/fonts/Noto%20Sans%20Regular/..")]
    [InlineData("/basemap/fonts/%2Fetc/0-255.pbf")]
    [InlineData("/basemap/fonts/Noto%5CSans/0-255.pbf")]
    [InlineData("/basemap/sprites/..%2Ftest.pmtiles")]
    [InlineData("/basemap/sprites/%2E%2E%2Ftest.pmtiles")]
    [InlineData("/basemap/sprites/..%5Ctest.pmtiles")]
    [InlineData("/basemap/sprites/light.svg")]
    [InlineData("/basemap/sprites/Light.json")]
    [InlineData("/basemap/sprites/%2Fetc%2Fpasswd")]
    [InlineData("/basemap/sprites/")]
    [InlineData("/basemap/fonts/")]
    [InlineData("/basemap/")]
    [InlineData("/basemap")]
    [InlineData("/basemap/test.pmtiles")]
    [InlineData("/basemap/tiles.pmtiles/extra")]
    public async Task Traversal_listings_and_off_pattern_names_are_never_served(
        string url
    )
    {
        (WebApplication? app, HttpClient? client) = await StartAsync();
        await using WebApplication _ = app;
        HttpResponseMessage response = await client.GetAsync(url);

        Assert.True(
            response.StatusCode
                is HttpStatusCode.NotFound
                    or HttpStatusCode.BadRequest,
            $"{url} gave {(int)response.StatusCode}"
        );
        Assert.DoesNotContain(
            "secret",
            await response.Content.ReadAsStringAsync()
        );
    }

    [Theory]
    [InlineData("", "x.pmtiles", false)]
    [InlineData(".nasha-data/basemap", "x.pmtiles", true)]
    [InlineData("/abs/dir", "../x.pmtiles", false)]
    [InlineData("/abs/dir", "sub/x.pmtiles", false)]
    [InlineData("/abs/dir", "x.txt", false)]
    [InlineData("/abs/dir", "", false)]
    public void Options_validate_at_startup(
        string directory,
        string file,
        bool valid
    )
    {
        ValidateOptionsResult result = new BasemapOptionsValidator().Validate(
            null,
            new BasemapOptions { Directory = directory, File = file }
        );

        Assert.Equal(valid, result.Succeeded);
    }

    [Fact]
    public void Options_default_to_the_data_folder_in_the_repository_and_expand_the_tilde()
    {
        BasemapOptions options = new();
        string repoRoot = NashaDataFolder.FindRepositoryRoot()!;

        Assert.Equal("bvi-fll.pmtiles", options.File);
        Assert.Equal(
            Path.Combine(repoRoot, ".nasha-data", "basemap"),
            options.ResolvedDirectory
        );
        Assert.Equal(
            Path.Combine(
                repoRoot,
                ".nasha-data",
                "geonames",
                "allCountries.pmtiles"
            ),
            new PlacesOptions().ResolvedFile
        );
        Assert.Equal(
            Path.Combine(
                Environment.GetFolderPath(
                    Environment.SpecialFolder.UserProfile
                ),
                "maps"
            ),
            new BasemapOptions { Directory = "~/maps" }.ResolvedDirectory
        );
        Assert.Equal(
            "/abs/dir",
            new BasemapOptions { Directory = "/abs/dir" }.ResolvedDirectory
        );
    }

    [Fact]
    public void Resolver_rejects_a_font_stack_that_climbs_out()
    {
        BasemapFiles files = new(
            Options.Create(new BasemapOptions { Directory = _dir }),
            Options.Create(new PlacesOptions())
        );

        Assert.True(files.Glyphs("..", "0-255.pbf").IsFailure);
        Assert.True(files.Glyphs("a/b", "0-255.pbf").IsFailure);
        Assert.True(files.Sprite("../x.json").IsFailure);
        Assert.True(files.Sprite(null).IsFailure);
        Assert.True(files.Glyphs("Noto Sans Regular", "0-255.pbf").IsSuccess);
    }
}
