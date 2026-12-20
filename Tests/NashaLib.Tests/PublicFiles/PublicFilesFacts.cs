/*
 * Module Name
 *
 *      PublicFilesFacts.cs
 *
 * Reference
 *
 *      docs/architecture/site/public-files-api.md section 9
 *      docs/architecture/site/public-files.md section 10
 *
 * Abstract
 *
 *      The public files route: the allowlist, the read-only container SAS
 *      (cached and renewed on the injected clock), the folder rule and listing,
 *      the basemap profile, the per-container rate limit, the Local answers and
 *      the same route in NashaWeb and the NashaFn trigger. No Azure is reached:
 *      the key comes from a fake service client.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using System.Web;
using Azure;
using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NashaApi.Apis;
using NashaApi.Helpers;
using NashaFn.Apis.Http;
using NashaLib.Common;
using NashaLib.Mapping.Basemap;
using NashaLib.Mapping.GeoNames;
using NashaLib.Settings;
using Xunit;

namespace NashaLib.Tests;

public sealed class PublicFilesFacts
{
    private const string DefaultChosen = "maptiles-20261209.pmtiles";

    private const string Site = PublicFilesRoutes.SiteContainer;

    private const string Basemap = PublicFilesRoutes.BasemapContainer;

    private static readonly DateTimeOffset _start = new(
        2026,
        12,
        10,
        12,
        0,
        0,
        TimeSpan.Zero
    );

    private sealed class FakeService : BlobServiceClient
    {
        public FakeService()
            : base(new Uri("https://svnashatest.blob.core.windows.net/")) { }

        public List<string> Files { get; set; } = [DefaultChosen];

        public List<string> SiteFiles { get; set; } = [];

        public int Listings { get; set; }

        // Any single-blob client asked for: the code must never read a blob,
        // only list.
        public int BlobClientRequests { get; set; }

        public List<(
            DateTimeOffset? Starts,
            DateTimeOffset Expires
        )> KeyRequests { get; } = [];

        public override BlobContainerClient GetBlobContainerClient(
            string blobContainerName
        ) => new FakeContainer(this, blobContainerName);

        public override Task<
            Response<UserDelegationKey>
        > GetUserDelegationKeyAsync(
            DateTimeOffset? startsOn,
            DateTimeOffset expiresOn,
            CancellationToken cancellationToken = default
        )
        {
            KeyRequests.Add((startsOn, expiresOn));
            UserDelegationKey key = BlobsModelFactory.UserDelegationKey(
                "00000000-0000-0000-0000-000000000001",
                "00000000-0000-0000-0000-000000000002",
                startsOn ?? expiresOn,
                expiresOn,
                "b",
                "2024-11-04",
                Convert.ToBase64String(new byte[32])
            );
            return Task.FromResult(Response.FromValue(key, null!));
        }
    }

    private sealed class FakeContainer(FakeService owner, string name)
        : BlobContainerClient(
            new Uri($"https://svnashatest.blob.core.windows.net/{name}")
        )
    {
        public override BlobClient GetBlobClient(string blobName)
        {
            owner.BlobClientRequests++;
            throw new InvalidOperationException(
                $"No blob may be read: {blobName}"
            );
        }

        public override AsyncPageable<BlobItem> GetBlobsAsync(
            BlobTraits traits = BlobTraits.None,
            BlobStates states = BlobStates.None,
            string? prefix = null,
            CancellationToken cancellationToken = default
        )
        {
            owner.Listings++;
            List<string> files = name == Site ? owner.SiteFiles : owner.Files;
            return new Listing([
                .. files
                    .Where(file =>
                        prefix is null
                        || file.StartsWith(prefix, StringComparison.Ordinal)
                    )
                    .Select(file => BlobsModelFactory.BlobItem(file)),
            ]);
        }
    }

    private sealed class Listing(IReadOnlyList<BlobItem> items)
        : AsyncPageable<BlobItem>
    {
        public override async IAsyncEnumerable<Page<BlobItem>> AsPages(
            string? continuationToken = null,
            int? pageSizeHint = null
        )
        {
            await Task.CompletedTask;
            yield return Page<BlobItem>.FromValues(items, null, null!);
        }
    }

    private sealed class CapturingLogger<T> : ILogger<T>
    {
        public List<(LogLevel Level, Exception? Exception)> Entries { get; } =
        [];

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter
        ) => Entries.Add((logLevel, exception));
    }

    private sealed class MakeOptions
    {
        public NashaEnvironment Environment { get; init; } =
            NashaEnvironment.Prod;

        public PublicFilesOptions? Files { get; init; }

        public CapturingLogger<BasemapProfile>? Logger { get; init; }

        public IOptionsMonitor<PublicFilesOptions>? Monitor { get; init; }

        public ISettingsReader? Reader { get; init; }

        public string? Chosen { get; init; } = DefaultChosen;

        public string? ChosenGeoNames { get; init; }

        public string? ChosenSeamap { get; init; }

        public string? PlacesFile { get; init; }

        public string? SeamapDirectory { get; init; }
    }

    private static (
        PublicFilesApi Api,
        FakeService Service,
        FixedTimeProvider Clock
    ) Make(MakeOptions? given = null)
    {
        MakeOptions made = given ?? new MakeOptions();
        FakeService service = new();
        FixedTimeProvider clock = new(_start);
        ISettingsReader reader = made.Reader ?? MakeReader(clock, made);
        IOptionsMonitor<PublicFilesOptions> monitor = made.Monitor
            ?? new TestOptionsMonitor<PublicFilesOptions>(
                made.Files ?? new PublicFilesOptions()
            );
        Lazy<BlobServiceClient> lazy = new(service);
        ContainerReadTokens tokens = new(
            name => ContainerSource.ForBlob(lazy, name),
            monitor,
            clock
        );
        IOptions<PlacesOptions> places = Options.Create(
            new PlacesOptions
            {
                File = made.PlacesFile
                    ?? Path.Combine(
                        Path.GetTempPath(),
                        "nasha-no-geonames.pmtiles"
                    ),
            }
        );
        IOptions<BasemapOptions> basemap = Options.Create(
            new BasemapOptions
            {
                Directory = made.SeamapDirectory
                    ?? Path.Combine(Path.GetTempPath(), "nasha-no-seamap"),
            }
        );
        PublicFilesApi api = new(
            tokens,
            [
                new BasemapProfile(
                    reader,
                    monitor,
                    made.Logger ?? new CapturingLogger<BasemapProfile>()
                ),
            ],
            new LocalPublicFiles(monitor, places, basemap, clock),
            monitor,
            Options.Create(new NashaOptions { Environment = made.Environment }),
            clock,
            TestRateLimiter.New()
        );
        return (api, service, clock);
    }

    private static SettingsReader MakeReader(
        FixedTimeProvider clock,
        MakeOptions made
    )
    {
        InMemorySettingsStore store = new();
        Choose(store, made.Chosen, made.ChosenGeoNames, made.ChosenSeamap)
            .GetAwaiter()
            .GetResult();
        return new SettingsReader(store, clock);
    }

    internal static async Task Choose(
        ISettingsStore store,
        string? name,
        string? geoNames = null,
        string? seamap = null
    )
    {
        await store.UpdateAsync(
            Vessels.Nasha,
            SettingDocuments.IdOf("map"),
            body =>
            {
                body["values"] = new JsonObject
                {
                    [SettingKeys.BasemapTilesFile] = name,
                    [SettingKeys.PlacesGeoNamesFile] = geoNames,
                    [SettingKeys.BasemapSeamapFile] = seamap,
                };
                return Result.Success();
            },
            CancellationToken.None
        );
    }

    private static Task<Result<PublicFilesTokenResponse>> Ask(
        PublicFilesApi api,
        string? container = Basemap,
        string? folder = null,
        string? caller = "203.0.113.9"
    ) =>
        api.GetTokenAsync(
            new PublicFilesRequest(container, folder, caller),
            CancellationToken.None
        );

    private static NameValueCollection Query(string token) =>
        HttpUtility.ParseQueryString(token);

    // ---- The allowlist ----

    [Theory]
    [InlineData("media")]
    [InlineData("audit")]
    [InlineData("raw")]
    [InlineData("Basemap")]
    [InlineData("basemap/")]
    [InlineData(" basemap")]
    [InlineData("basemap\n")]
    [InlineData("\uFF42\uFF41\uFF53\uFF45\uFF4D\uFF41\uFF50")]
    [InlineData("basemap,media")]
    [InlineData("")]
    [InlineData(null)]
    public async Task AnyContainerOutsideTheAllowlistIsANotFoundAndNothingIsSignedOrListed(
        string? container
    )
    {
        (PublicFilesApi? api, FakeService? service, FixedTimeProvider _) =
            Make();

        Result<PublicFilesTokenResponse> result = await Ask(
            api,
            container,
            "our-story"
        );

        Assert.Equal(ErrorKind.NotFound, result.Error!.Kind);
        Assert.Empty(service.KeyRequests);
        Assert.Equal(0, service.Listings);
        Assert.Equal(0, service.BlobClientRequests);
    }

    [Fact]
    public async Task AnUnknownContainerIsRefusedEvenInLocal()
    {
        (PublicFilesApi? api, FakeService _, FixedTimeProvider _) = Make(
            new MakeOptions { Environment = NashaEnvironment.Local }
        );

        Assert.Equal(ErrorKind.NotFound, (await Ask(api, "media")).Error!.Kind);
    }

    [Fact]
    public async Task AnUnknownContainerCostsNoRateLimitSlot()
    {
        PublicFilesOptions files = new();
        files.Containers[Site].RateLimitPerMinute = 1;
        (PublicFilesApi? api, FakeService _, FixedTimeProvider _) = Make(
            new MakeOptions { Files = files }
        );

        for (int callIdx = 0; callIdx < 5; callIdx++)
        {
            Assert.Equal(
                ErrorKind.NotFound,
                (await Ask(api, "media", null, "10.0.0.1")).Error!.Kind
            );
        }

        Assert.True((await Ask(api, Site, null, "10.0.0.1")).IsSuccess);
        Assert.Equal(
            ErrorKind.RateLimited,
            (await Ask(api, Site, null, "10.0.0.1")).Error!.Kind
        );
    }

    // ---- The basemap profile ----

    [Fact]
    public async Task TheOwnersChosenFileIsAnsweredAndNoBlobIsRead()
    {
        (PublicFilesApi? api, FakeService? service, FixedTimeProvider _) =
            Make();
        service.Files =
        [
            "maptiles-20261209.pmtiles",
            "maptiles-20261210.pmtiles",
            "current.json",
        ];

        Result<PublicFilesTokenResponse> result = await Ask(api);

        Assert.Equal(
            "maptiles-20261209.pmtiles",
            result.Value.Selected[PublicFilesSelections.Tiles]
        );
        Assert.Equal([PublicFilesSelections.Tiles], result.Value.Selected.Keys);
        Assert.Empty(result.Value.Files);
        Assert.Equal(0, service.BlobClientRequests);
    }

    [Fact]
    public async Task TheChosenGeoNamesAndSeamapFilesAreAnsweredOnlyWhenListedAndNamedRight()
    {
        (PublicFilesApi? api, FakeService? service, FixedTimeProvider _) = Make(
            new MakeOptions
            {
                ChosenGeoNames = "geonames-20261214.pmtiles",
                ChosenSeamap = "seamap-20261201.pmtiles",
            }
        );
        service.Files =
        [
            DefaultChosen,
            "geonames-20261214.pmtiles",
            "seamap-20261201.pmtiles",
        ];
        IReadOnlyDictionary<string, string> both = (await Ask(api))
            .Value
            .Selected;
        Assert.Equal(
            "geonames-20261214.pmtiles",
            both[PublicFilesSelections.GeoNames]
        );
        Assert.Equal(
            "seamap-20261201.pmtiles",
            both[PublicFilesSelections.Seamap]
        );

        // Not in the container: left out, and the map still works.
        (PublicFilesApi? missing, FakeService _, FixedTimeProvider _) = Make(
            new MakeOptions
            {
                ChosenGeoNames = "geonames-20261214.pmtiles",
                ChosenSeamap = "seamap-20261201.pmtiles",
            }
        );
        IReadOnlyDictionary<string, string> only = (await Ask(missing))
            .Value
            .Selected;
        Assert.Equal([PublicFilesSelections.Tiles], only.Keys);

        // A misnamed choice is never listed.
        (PublicFilesApi? misnamed, FakeService? other, FixedTimeProvider _) =
            Make(
                new MakeOptions { ChosenGeoNames = "maptiles-20261209.pmtiles" }
            );
        Assert.DoesNotContain(
            PublicFilesSelections.GeoNames,
            (await Ask(misnamed)).Value.Selected.Keys
        );
        Assert.Equal(1, other.Listings);
    }

    [Fact]
    public async Task WithNoChoiceTheAnswerIsAPlainNotFoundAndNothingIsGuessedEvenWithOneFileInTheContainer()
    {
        (PublicFilesApi? api, FakeService? service, FixedTimeProvider _) = Make(
            new MakeOptions { Chosen = null }
        );
        service.Files = [DefaultChosen];

        Result<PublicFilesTokenResponse> result = await Ask(api);

        Assert.Equal(ErrorKind.NotFound, result.Error!.Kind);
        Assert.Equal("No basemap file is chosen.", result.Error.Message);
        Assert.Empty(service.KeyRequests);
        Assert.Equal(0, service.Listings);
    }

    [Fact]
    public async Task ThePlainWarningIsLoggedOncePerCacheLifetimeNotPerRequest()
    {
        CapturingLogger<BasemapProfile> logger = new();
        (PublicFilesApi? api, FakeService _, FixedTimeProvider? clock) = Make(
            new MakeOptions { Chosen = null, Logger = logger }
        );

        await Ask(api);
        await Ask(api);
        Assert.Single(logger.Entries, entry => entry.Level == LogLevel.Warning);

        clock.Now = _start.AddMinutes(5);
        await Ask(api);
        Assert.Equal(
            2,
            logger.Entries.Count(entry => entry.Level == LogLevel.Warning)
        );
    }

    [Fact]
    public async Task AChosenFileThatIsNotInTheContainerIsRefusedAndADeletionShowsAfterTheCacheLifetime()
    {
        (PublicFilesApi? api, FakeService? service, FixedTimeProvider? clock) =
            Make();
        Assert.True((await Ask(api)).IsSuccess);

        service.Files = [];
        Assert.True((await Ask(api)).IsSuccess);

        clock.Now = _start.AddMinutes(5);
        Result<PublicFilesTokenResponse> gone = await Ask(api);
        Assert.Equal(
            "The chosen basemap file is not in the container.",
            gone.Error!.Message
        );
    }

    [Fact]
    public async Task AFileChosenJustAfterItsUploadIsFoundByOneMoreListingAndAMissIsStillRefused()
    {
        const string Uploaded = "maptiles-20270101.pmtiles";
        (PublicFilesApi? api, FakeService? service, FixedTimeProvider? clock) =
            Make(new MakeOptions { Chosen = Uploaded });

        // Not uploaded yet: refused, and the fresh listing is not repeated.
        Result<PublicFilesTokenResponse> first = await Ask(api);
        Assert.Equal(ErrorKind.NotFound, first.Error!.Kind);
        Assert.Equal(1, service.Listings);
        Assert.Equal(ErrorKind.NotFound, (await Ask(api)).Error!.Kind);
        Assert.Equal(1, service.Listings);

        // Uploaded inside the cache time: one more listing finds it.
        service.Files = [DefaultChosen, Uploaded];
        clock.Now = _start.AddSeconds(30);
        Assert.True((await Ask(api)).IsSuccess);
        Assert.Equal(2, service.Listings);

        // Still absent after the second listing: refused (fails closed).
        service.Files = [DefaultChosen];
        (PublicFilesApi? other, FakeService? otherService, _) = Make(
            new MakeOptions { Chosen = Uploaded }
        );
        otherService.Files = [DefaultChosen];
        Assert.Equal(ErrorKind.NotFound, (await Ask(other)).Error!.Kind);
    }

    [Theory]
    [InlineData("current.json")]
    [InlineData("maptiles-2026.pmtiles")]
    [InlineData("../maptiles-20261209.pmtiles")]
    public async Task AStoredNameThatNoLongerMatchesThePatternIsRefusedWithoutAListing(
        string stored
    )
    {
        (PublicFilesApi? api, FakeService? service, FixedTimeProvider _) = Make(
            new MakeOptions { Chosen = stored }
        );

        Result<PublicFilesTokenResponse> result = await Ask(api);

        Assert.Equal(ErrorKind.NotFound, result.Error!.Kind);
        Assert.Equal(0, service.Listings);
    }

    [Fact]
    public async Task TheListingIsCachedAndAClockJumpBackwardsRelistsIt()
    {
        (PublicFilesApi? api, FakeService? service, FixedTimeProvider? clock) =
            Make();
        await Ask(api);
        await Ask(api);
        Assert.Equal(1, service.Listings);

        clock.Now = _start.AddMinutes(4);
        await Ask(api);
        Assert.Equal(1, service.Listings);

        clock.Now = _start.AddHours(-3);
        await Ask(api);
        Assert.Equal(2, service.Listings);
    }

    // ---- The token ----

    [Fact]
    public async Task TheTokenIsAReadOnlyContainerSasForTheAskedContainer()
    {
        (PublicFilesApi? api, FakeService? service, FixedTimeProvider _) =
            Make();

        PublicFilesTokenResponse basemap = (await Ask(api)).Value;
        PublicFilesTokenResponse site = (await Ask(api, Site)).Value;

        Assert.Equal(
            "https://svnashatest.blob.core.windows.net/basemap",
            basemap.BaseUrl
        );
        Assert.Equal(
            "https://svnashatest.blob.core.windows.net/site",
            site.BaseUrl
        );
        NameValueCollection query = Query(site.Token);
        Assert.Equal("c", query["sr"]);
        Assert.Equal("r", query["sp"]);
        Assert.Equal("https", query["spr"]);
        Assert.False(string.IsNullOrEmpty(query["sig"]));
        Assert.Equal(_start.AddHours(1), site.ExpiresAt);
        Assert.Equal(
            _start.AddMinutes(-5),
            DateTimeOffset.Parse(
                query["st"]!,
                null,
                System.Globalization.DateTimeStyles.AssumeUniversal
            )
        );
        Assert.Equal(
            _start.AddHours(1),
            DateTimeOffset.Parse(
                query["se"]!,
                null,
                System.Globalization.DateTimeStyles.AssumeUniversal
            )
        );
        Assert.Equal(2, service.KeyRequests.Count);
        Assert.Equal(
            (_start.AddMinutes(-5), _start.AddHours(1)),
            service.KeyRequests[1]
        );
    }

    [Fact]
    public async Task TheTokenNeverGrantsWriteListDeleteOrCreateAndCarriesNoOtherScope()
    {
        (PublicFilesApi? api, FakeService _, FixedTimeProvider _) = Make();

        string token = (await Ask(api, Site)).Value.Token;

        NameValueCollection query = Query(token);
        foreach (char forbidden in "wldacxtfmeoip")
        {
            Assert.DoesNotContain(forbidden, query["sp"]!);
        }

        Assert.Null(query["sip"]);
        Assert.Null(query["rscd"]);
        Assert.Null(query["rsct"]);
        Assert.Null(query["sdd"]);
        Assert.Null(query["si"]);
        Assert.DoesNotContain("svnashatest", token, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TheTokenIsReusedUntilLessThanTheMarginRemainsThenRenewed()
    {
        (PublicFilesApi? api, FakeService? service, FixedTimeProvider? clock) =
            Make();

        PublicFilesTokenResponse first = (await Ask(api, Site)).Value;
        clock.Now = _start.AddMinutes(44);
        PublicFilesTokenResponse reused = (await Ask(api, Site)).Value;
        clock.Now = _start.AddMinutes(45);
        PublicFilesTokenResponse onTheMargin = (await Ask(api, Site)).Value;
        clock.Now = _start.AddMinutes(46);
        PublicFilesTokenResponse renewed = (await Ask(api, Site)).Value;

        Assert.Equal(first.Token, reused.Token);
        Assert.Equal(first.Token, onTheMargin.Token);
        Assert.NotEqual(first.Token, renewed.Token);
        Assert.Equal(_start.AddMinutes(46).AddHours(1), renewed.ExpiresAt);
        Assert.Equal(2, service.KeyRequests.Count);
    }

    [Fact]
    public async Task TheTwoContainersKeepTheirOwnTokensAndLifetimes()
    {
        PublicFilesOptions files = new();
        files.Containers[Site].TokenLifetimeMinutes = 30;
        files.Containers[Site].RenewalMarginMinutes = 5;
        (PublicFilesApi? api, FakeService? service, FixedTimeProvider _) = Make(
            new MakeOptions { Files = files }
        );

        PublicFilesTokenResponse basemap = (await Ask(api)).Value;
        PublicFilesTokenResponse site = (await Ask(api, Site)).Value;
        await Ask(api);
        await Ask(api, Site);

        Assert.Equal(_start.AddMinutes(60), basemap.ExpiresAt);
        Assert.Equal(_start.AddMinutes(30), site.ExpiresAt);
        Assert.NotEqual(basemap.Token, site.Token);
        Assert.Equal(2, service.KeyRequests.Count);
    }

    [Fact]
    public async Task AClockJumpBackwardsKeepsTheCachedTokenAndAJumpPastExpiryRenews()
    {
        (PublicFilesApi? api, FakeService? service, FixedTimeProvider? clock) =
            Make();
        PublicFilesTokenResponse first = (await Ask(api)).Value;

        clock.Now = _start.AddHours(-3);
        PublicFilesTokenResponse back = (await Ask(api)).Value;
        clock.Now = _start.AddHours(5);
        PublicFilesTokenResponse late = (await Ask(api)).Value;

        Assert.Equal(first.Token, back.Token);
        Assert.NotEqual(first.Token, late.Token);
        Assert.Equal(2, service.KeyRequests.Count);
    }

    [Fact]
    public async Task ConcurrentCallsShareOneKeyRequest()
    {
        (PublicFilesApi? api, FakeService? service, FixedTimeProvider _) =
            Make();

        Result<PublicFilesTokenResponse>[] results = await Task.WhenAll(
            Enumerable
                .Range(0, 20)
                .Select(callIdx => Ask(api, Site, null, $"10.0.0.{callIdx}"))
        );

        Assert.All(results, result => Assert.True(result.IsSuccess));
        Assert.Single(service.KeyRequests);
    }

    // ---- Folders ----

    [Theory]
    [InlineData("our-story", true)]
    [InlineData("docs/2026", true)]
    [InlineData("a/b/c", true)]
    [InlineData("..", false)]
    [InlineData("our-story/..", false)]
    [InlineData("../media", false)]
    [InlineData("Our-Story", false)]
    [InlineData("/our-story", false)]
    [InlineData("our-story/", false)]
    [InlineData("our//story", false)]
    [InlineData("our story", false)]
    [InlineData("our_story", false)]
    [InlineData("our%2fstory", false)]
    [InlineData("a\\b", false)]
    [InlineData("our-story\n", false)]
    [InlineData("our-story ", false)]
    [InlineData("our-stor\u0443", false)]
    [InlineData("\uFF4Fur-story", false)]
    public async Task TheFolderRuleIsEnforced(string folder, bool valid)
    {
        (PublicFilesApi? api, FakeService service, FixedTimeProvider _) =
            Make();

        Result<PublicFilesTokenResponse> result = await Ask(api, Site, folder);

        Assert.Equal(valid, result.IsSuccess);
        if (!valid)
        {
            Assert.Equal(ErrorKind.Validation, result.Error!.Kind);
            Assert.Empty(service.KeyRequests);
            Assert.Equal(0, service.Listings);
        }
    }

    [Fact]
    public async Task AFolderOfTheLongestLengthPassesAndOneCharacterMoreIsRefused()
    {
        (PublicFilesApi? api, FakeService _, FixedTimeProvider _) = Make();

        Assert.True(
            (
                await Ask(
                    api,
                    Site,
                    new string('a', PublicFilesRoutes.MaxFolderLength)
                )
            ).IsSuccess
        );
        Assert.Equal(
            ErrorKind.Validation,
            (
                await Ask(
                    api,
                    Site,
                    new string('a', PublicFilesRoutes.MaxFolderLength + 1)
                )
            )
                .Error!
                .Kind
        );
    }

    [Fact]
    public async Task TheFolderAnswersItsDirectChildrenByNameRelativeToItSortedAndNothingElse()
    {
        (PublicFilesApi? api, FakeService? service, FixedTimeProvider _) =
            Make();
        service.SiteFiles =
        [
            "our-story/02-helm.jpg",
            "our-story/01-start.JPG",
            "our-story/sub/deep.jpg",
            "our-story-extra/x.jpg",
            "docs/guide.pdf",
            "our-story/anything.png",
        ];

        PublicFilesTokenResponse result = (
            await Ask(api, Site, "our-story")
        ).Value;

        Assert.Equal(
            ["01-start.JPG", "02-helm.jpg", "anything.png"],
            result.Files
        );
        Assert.Empty(result.Selected);
    }

    [Fact]
    public async Task AFolderThatDoesNotExistAnswers200WithNoFilesAndNoFolderListsNothing()
    {
        (PublicFilesApi? api, FakeService? service, FixedTimeProvider _) =
            Make();
        service.SiteFiles = ["our-story/a.jpg"];

        Assert.Empty((await Ask(api, Site, "nothing-here")).Value.Files);
        int listings = service.Listings;
        Assert.Empty((await Ask(api, Site)).Value.Files);
        Assert.Equal(listings, service.Listings);
    }

    [Fact]
    public async Task TheFolderListIsCachedForTheListingTimeAndAReplacedFileShowsAfterIt()
    {
        (PublicFilesApi? api, FakeService? service, FixedTimeProvider? clock) =
            Make();
        service.SiteFiles = ["our-story/a.jpg"];
        await Ask(api, Site, "our-story");
        service.SiteFiles = ["our-story/a.jpg", "our-story/b.jpg"];

        Assert.Equal(
            ["a.jpg"],
            (await Ask(api, Site, "our-story")).Value.Files
        );
        clock.Now = _start.AddMinutes(5);

        Assert.Equal(
            ["a.jpg", "b.jpg"],
            (await Ask(api, Site, "our-story")).Value.Files
        );
    }

    [Fact]
    public async Task MadeUpFoldersCannotGrowTheListingCachePastItsCap()
    {
        (PublicFilesApi? api, FakeService? service, FixedTimeProvider? clock) =
            Make();

        // Each folder is asked a second later, so "the first ones" are the
        // oldest and the eviction is not a tie.
        for (
            int folderIdx = 0;
            folderIdx < ContainerReadToken.MaxCachedListings * 2;
            folderIdx++
        )
        {
            clock.Now = _start.AddSeconds(folderIdx);
            await Ask(api, Site, $"made-up-{folderIdx}", $"10.0.0.{folderIdx}");
        }

        int listings = service.Listings;
        await Ask(
            api,
            Site,
            $"made-up-{ContainerReadToken.MaxCachedListings * 2 - 1}"
        );
        Assert.Equal(listings, service.Listings);

        // The first ones were evicted, so asking again lists again.
        await Ask(api, Site, "made-up-0");
        Assert.Equal(listings + 1, service.Listings);
    }

    // ---- Rate limit ----

    [Fact]
    public async Task OneCallerOverTheLimitIsRateLimitedAndOthersAreNotAndEachContainerHasItsOwnLimit()
    {
        PublicFilesOptions files = new();
        files.Containers[Site].RateLimitPerMinute = 3;
        (PublicFilesApi? api, FakeService _, FixedTimeProvider? clock) = Make(
            new MakeOptions { Files = files }
        );

        for (int callIdx = 0; callIdx < 3; callIdx++)
        {
            Assert.True((await Ask(api, Site, null, "10.0.0.1")).IsSuccess);
        }

        Assert.Equal(
            ErrorKind.RateLimited,
            (await Ask(api, Site, null, "10.0.0.1")).Error!.Kind
        );
        Assert.True((await Ask(api, Site, null, "10.0.0.2")).IsSuccess);
        Assert.True((await Ask(api, Basemap, null, "10.0.0.1")).IsSuccess);

        clock.Now = _start.AddMinutes(1);
        Assert.True((await Ask(api, Site, null, "10.0.0.1")).IsSuccess);
    }

    [Fact]
    public async Task CallersWithNoAddressShareOneBucketAndAFloodDoesNotRefuseTheNextVisitorOnAnotherContainer()
    {
        PublicFilesOptions files = new();
        files.Containers[Site].RateLimitPerMinute = 2;
        (PublicFilesApi? api, FakeService _, FixedTimeProvider _) = Make(
            new MakeOptions { Files = files }
        );

        await Ask(api, Site, null, null);
        await Ask(api, Site, null, null);

        Assert.Equal(
            ErrorKind.RateLimited,
            (await Ask(api, Site, null, null)).Error!.Kind
        );
        Assert.True((await Ask(api, Basemap, null, null)).IsSuccess);
    }

    [Fact]
    public void RateLimitedIsA429Problem()
    {
        Microsoft.AspNetCore.Mvc.ProblemDetails problem =
            ApiProblems.ToProblemDetails(
                Error.RateLimited("slow down"),
                signedIn: false
            );

        Assert.Equal(429, problem.Status);
        Assert.Equal("slow down", problem.Detail);
    }

    // ---- Options ----

    [Theory]
    [InlineData("basemap", 60, 15, 60, true)]
    [InlineData("Basemap", 60, 15, 60, false)]
    [InlineData("ab", 60, 15, 60, false)]
    [InlineData("site", 4, 1, 60, false)]
    [InlineData("site", 5, 1, 60, true)]
    [InlineData("site", 1440, 15, 60, true)]
    [InlineData("site", 1441, 15, 60, false)]
    [InlineData("site", 60, 60, 60, false)]
    [InlineData("site", 60, 0, 60, false)]
    [InlineData("site", 60, 59, 60, true)]
    [InlineData("site", 60, 15, 0, false)]
    public void OptionsAreValidatedAtStartup(
        string container,
        int lifetime,
        int margin,
        int perMinute,
        bool valid
    )
    {
        PublicFilesOptions options = new()
        {
            Containers = new()
            {
                [container] = new PublicContainerOptions
                {
                    TokenLifetimeMinutes = lifetime,
                    RenewalMarginMinutes = margin,
                    RateLimitPerMinute = perMinute,
                },
            },
        };

        Assert.Equal(
            valid,
            new PublicFilesOptionsValidator().Validate(null, options).Succeeded
        );
    }

    [Fact]
    public void AnEmptyAllowlistAndABadListingTimeAreRefusedAndTheDefaultsAreTheTwoContainers()
    {
        PublicFilesOptionsValidator validator = new();

        Assert.True(
            validator.Validate(null, new PublicFilesOptions()).Succeeded
        );
        Assert.Equal(
            [Basemap, Site],
            new PublicFilesOptions().Containers.Keys.Order(
                StringComparer.Ordinal
            )
        );
        Assert.False(
            validator
                .Validate(null, new PublicFilesOptions { Containers = [] })
                .Succeeded
        );
        Assert.False(
            validator
                .Validate(
                    null,
                    new PublicFilesOptions { ListingCacheMinutes = 0 }
                )
                .Succeeded
        );
        Assert.True(
            validator
                .Validate(
                    null,
                    new PublicFilesOptions { ListingCacheMinutes = 60 }
                )
                .Succeeded
        );
        Assert.False(
            validator
                .Validate(
                    null,
                    new PublicFilesOptions { ListingCacheMinutes = 61 }
                )
                .Succeeded
        );
    }

    [Fact]
    public async Task AStoredPerContainerSettingReachesTheServiceWithoutARestart()
    {
        using SettingsProcess process = new();
        await Choose(process.Store, DefaultChosen);
        (PublicFilesApi? api, FakeService? service, FixedTimeProvider? clock) =
            Make(
                new MakeOptions
                {
                    Monitor = process.Monitor<PublicFilesOptions>(),
                    Reader = process.Reader,
                }
            );
        Assert.Equal(
            _start.AddMinutes(60),
            (await Ask(api, Site)).Value.ExpiresAt
        );

        await process.SaveAsync(
            "Nasha:PublicFiles:Containers:site:RenewalMarginMinutes",
            JsonValue.Create(50)!
        );
        clock.Now = _start.AddMinutes(20);
        await Ask(api, Site);
        Assert.Equal(2, service.KeyRequests.Count);

        await process.SaveAsync(
            "Nasha:PublicFiles:Containers:site:RateLimitPerMinute",
            JsonValue.Create(5)!
        );
        for (int callIdx = 0; callIdx < 5; callIdx++)
        {
            Assert.True((await Ask(api, Site, null, "10.1.1.1")).IsSuccess);
        }

        Assert.Equal(
            ErrorKind.RateLimited,
            (await Ask(api, Site, null, "10.1.1.1")).Error!.Kind
        );
        Assert.True((await Ask(api, Basemap, null, "10.1.1.1")).IsSuccess);
    }

    // ---- Warm-up ----

    [Fact]
    public async Task WarmUpSignsEachContainerAndChecksTheChosenFileSoTheFirstCallIsACacheHit()
    {
        (PublicFilesApi? api, FakeService? service, FixedTimeProvider _) =
            Make();

        await api.WarmUpAsync(CancellationToken.None);
        Assert.Equal(2, service.KeyRequests.Count);
        int listings = service.Listings;

        Assert.True((await Ask(api)).IsSuccess);
        Assert.Equal(2, service.KeyRequests.Count);
        Assert.Equal(listings, service.Listings);
    }

    [Fact]
    public async Task WarmUpWithNoChoiceLogsOneWarningAndStillSignsTheSiteContainer()
    {
        CapturingLogger<BasemapProfile> logger = new();
        (PublicFilesApi? api, FakeService? service, FixedTimeProvider _) = Make(
            new MakeOptions { Chosen = null, Logger = logger }
        );

        await api.WarmUpAsync(CancellationToken.None);

        Assert.Single(logger.Entries, entry => entry.Level == LogLevel.Warning);
        Assert.Single(service.KeyRequests);
    }

    [Fact]
    public async Task WarmUpInLocalDoesNothing()
    {
        (PublicFilesApi? api, FakeService? service, FixedTimeProvider _) = Make(
            new MakeOptions { Environment = NashaEnvironment.Local }
        );

        await api.WarmUpAsync(CancellationToken.None);

        Assert.Empty(service.KeyRequests);
        Assert.Equal(0, service.Listings);
    }

    [Fact]
    public async Task TheWarmUpServiceRunsOnceAndDoesNotThrowWithNoChoice()
    {
        CapturingLogger<PublicFilesWarmUpService> logger = new();
        (PublicFilesApi? api, FakeService _, FixedTimeProvider _) = Make(
            new MakeOptions { Chosen = null }
        );
        using PublicFilesWarmUpService quiet = new(api, logger);

        await quiet.StartAsync(CancellationToken.None);
        await quiet.ExecuteTask!;

        Assert.Empty(logger.Entries);
    }

    // ---- Local ----

    [Fact]
    public async Task LocalTouchesNoBlobAndAnswersTheSameOriginBasemapFiles()
    {
        (PublicFilesApi? api, FakeService? service, FixedTimeProvider _) = Make(
            new MakeOptions { Environment = NashaEnvironment.Local }
        );

        PublicFilesTokenResponse result = (
            await Ask(api, Basemap, null, null)
        ).Value;

        Assert.Equal("/basemap", result.BaseUrl);
        Assert.Equal(string.Empty, result.Token);
        Assert.Equal(_start.AddMinutes(60), result.ExpiresAt);
        Assert.Equal(
            new Dictionary<string, string>
            {
                [PublicFilesSelections.Tiles] = LocalPublicFiles.TilesFile,
            },
            result.Selected
        );
        Assert.Empty(service.KeyRequests);
        Assert.Equal(0, service.Listings);
    }

    [Fact]
    public async Task LocalNamesTheGeoNamesAndSeamapFilesOnlyWhenTheyExist()
    {
        string directory = Path.Combine(
            Path.GetTempPath(),
            $"nasha-local-{Guid.NewGuid():N}"
        );
        Directory.CreateDirectory(directory);
        string geoNames = Path.Combine(directory, "geonames.pmtiles");
        await File.WriteAllBytesAsync(geoNames, [0]);
        await File.WriteAllBytesAsync(
            Path.Combine(directory, BasemapOptions.DefaultLocalSeamapFile),
            [0]
        );
        try
        {
            (PublicFilesApi? present, FakeService _, FixedTimeProvider _) =
                Make(
                    new MakeOptions
                    {
                        Environment = NashaEnvironment.Local,
                        PlacesFile = geoNames,
                        SeamapDirectory = directory,
                    }
                );
            IReadOnlyDictionary<string, string> selected = (
                await Ask(present, Basemap, null, null)
            )
                .Value
                .Selected;
            Assert.Equal(
                LocalPublicFiles.GeoNamesFile,
                selected[PublicFilesSelections.GeoNames]
            );
            Assert.Equal(
                LocalPublicFiles.SeamapFile,
                selected[PublicFilesSelections.Seamap]
            );
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }

        (PublicFilesApi? absent, FakeService _, FixedTimeProvider _) = Make(
            new MakeOptions
            {
                Environment = NashaEnvironment.Local,
                PlacesFile = geoNames,
            }
        );
        Assert.Equal(
            [PublicFilesSelections.Tiles],
            (await Ask(absent, Basemap, null, null)).Value.Selected.Keys
        );
    }

    [Fact]
    public async Task LocalListsTheSiteFolderFromDiskSortedAndAnEmptyOrMissingFolderIsEmpty()
    {
        string root = Path.Combine(
            Path.GetTempPath(),
            $"nasha-site-{Guid.NewGuid():N}"
        );
        Directory.CreateDirectory(Path.Combine(root, "our-story", "sub"));
        await File.WriteAllBytesAsync(
            Path.Combine(root, "our-story", "b.jpg"),
            [0]
        );
        await File.WriteAllBytesAsync(
            Path.Combine(root, "our-story", "a.png"),
            [0]
        );
        await File.WriteAllBytesAsync(
            Path.Combine(root, "our-story", "sub", "deep.jpg"),
            [0]
        );
        try
        {
            (PublicFilesApi? api, FakeService service, FixedTimeProvider _) =
                Make(
                    new MakeOptions
                    {
                        Environment = NashaEnvironment.Local,
                        Files = new PublicFilesOptions
                        {
                            SiteFilesDirectory = root,
                        },
                    }
                );

            PublicFilesTokenResponse result = (
                await Ask(api, Site, "our-story", null)
            ).Value;

            Assert.Equal("/site-files", result.BaseUrl);
            Assert.Equal(string.Empty, result.Token);
            Assert.Equal(["a.png", "b.jpg"], result.Files);
            Assert.Empty(result.Selected);
            Assert.Empty((await Ask(api, Site, "nothing", null)).Value.Files);
            Assert.Empty((await Ask(api, Site, null, null)).Value.Files);
            Assert.Empty(service.KeyRequests);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void TheLocalSiteFolderPathNeverEscapesTheRoot()
    {
        string root = Path.Combine(
            Path.GetTempPath(),
            $"nasha-site-{Guid.NewGuid():N}"
        );
        LocalPublicFiles local = new(
            new TestOptionsMonitor<PublicFilesOptions>(
                new PublicFilesOptions { SiteFilesDirectory = root }
            ),
            Options.Create(new PlacesOptions()),
            Options.Create(new BasemapOptions()),
            new FixedTimeProvider(_start)
        );

        Assert.Null(local.SiteFolderPath(string.Empty));
        Assert.Null(local.SiteFolderPath(".."));
        Assert.Null(local.SiteFolderPath("../other"));
        Assert.Null(local.SiteFolderPath("a/../../other"));
        Assert.Equal(
            Path.Combine(root, "our-story"),
            local.SiteFolderPath("our-story")
        );
    }

    // ---- Hosts ----

    [Theory]
    [InlineData("203.0.113.9", "203.0.113.9")]
    [InlineData("203.0.113.9:51234", "203.0.113.9")]
    [InlineData("2001:db8::1", "2001:db8::1")]
    [InlineData("[2001:db8::1]:443", "2001:db8::1")]
    [InlineData("not an address", null)]
    [InlineData("", null)]
    public void TheForwardedAddressIsNormalised(
        string value,
        string? expected
    ) => Assert.Equal(expected, ClientAddress.Normalise(value));

    [Fact]
    public void TheLastForwardedEntryIsTheCallerAndAJunkHeaderFallsBackToTheSocket()
    {
        DefaultHttpContext context = new();
        context.Request.Headers[ClientAddress.ForwardedFor] =
            "10.0.0.1, 203.0.113.9";
        Assert.Equal("203.0.113.9", ClientAddress.From(context.Request));

        DefaultHttpContext junk = new();
        junk.Request.Headers[ClientAddress.ForwardedFor] = "junk";
        junk.Connection.RemoteIpAddress = IPAddress.Parse("192.0.2.7");
        Assert.Equal("192.0.2.7", ClientAddress.From(junk.Request));
    }

    [Fact]
    public async Task NashaWebAnswersAnonymouslyWithNoStoreAndTheNewShapeAndRefusesOtherContainersAndTheOldRoute()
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

        using HttpResponseMessage response = await client.GetAsync(
            "/api/" + PublicFilesRoutes.Token + "?container=basemap"
        );
        JsonElement body =
            await response.Content.ReadFromJsonAsync<JsonElement>();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(response.Headers.CacheControl?.NoStore);
        Assert.Equal(
            ["baseUrl", "expiresAt", "files", "selected", "token"],
            body.EnumerateObject()
                .Select(property => property.Name)
                .Order(StringComparer.Ordinal)
        );
        Assert.Equal("/basemap", body.GetProperty("baseUrl").GetString());
        Assert.Equal(
            "tiles.pmtiles",
            body.GetProperty("selected").GetProperty("tiles").GetString()
        );

        using HttpResponseMessage site = await client.GetAsync(
            "/api/"
                + PublicFilesRoutes.Token
                + "?container=site&folder=no-such-folder"
        );
        JsonElement siteBody =
            await site.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(
            "/site-files",
            siteBody.GetProperty("baseUrl").GetString()
        );
        Assert.Equal(0, siteBody.GetProperty("files").GetArrayLength());

        Assert.Equal(
            HttpStatusCode.NotFound,
            (
                await client.GetAsync(
                    "/api/" + PublicFilesRoutes.Token + "?container=media"
                )
            ).StatusCode
        );
        Assert.Equal(
            HttpStatusCode.NotFound,
            (
                await client.GetAsync("/api/" + PublicFilesRoutes.Token)
            ).StatusCode
        );
        Assert.Equal(
            HttpStatusCode.NotFound,
            (
                await client.GetAsync(
                    "/api/"
                        + PublicFilesRoutes.Token
                        + "?container=media&container=basemap"
                )
            ).StatusCode
        );
        Assert.Equal(
            HttpStatusCode.NotFound,
            (
                await client.GetAsync(
                    "/api/"
                        + PublicFilesRoutes.Token
                        + "?container=basemap&container=basemap"
                )
            ).StatusCode
        );
        Assert.Equal(
            HttpStatusCode.BadRequest,
            (
                await client.GetAsync(
                    "/api/"
                        + PublicFilesRoutes.Token
                        + "?container=site&folder=our-story%0A"
                )
            ).StatusCode
        );
        Assert.Equal(
            HttpStatusCode.BadRequest,
            (
                await client.GetAsync(
                    "/api/"
                        + PublicFilesRoutes.Token
                        + "?container=site&folder=.."
                )
            ).StatusCode
        );
        Assert.Equal(
            HttpStatusCode.NotFound,
            (await client.GetAsync("/api/basemap/token")).StatusCode
        );
        Assert.Equal(
            HttpStatusCode.NotFound,
            (await client.GetAsync("/site-files/../secret.txt")).StatusCode
        );
        Assert.Equal(
            HttpStatusCode.NotFound,
            (
                await client.GetAsync("/site-files/our-story/not-there.jpg")
            ).StatusCode
        );
    }

    [Fact]
    public void TheTriggerIsAnonymousGetOnTheSameRouteAsNashaWeb()
    {
        MethodInfo run = typeof(GetPublicFilesToken).GetMethod(
            nameof(GetPublicFilesToken.Run)
        )!;
        HttpTriggerAttribute trigger = run.GetParameters()
            .Select(parameter =>
                parameter.GetCustomAttribute<HttpTriggerAttribute>()
            )
            .OfType<HttpTriggerAttribute>()
            .Single();

        Assert.Equal(PublicFilesRoutes.Token, trigger.Route);
        Assert.Equal(AuthorizationLevel.Anonymous, trigger.AuthLevel);
        Assert.Equal(["get"], trigger.Methods!);
        Assert.Equal(
            nameof(GetPublicFilesToken),
            run.GetCustomAttribute<FunctionAttribute>()!.Name
        );
    }

    [Fact]
    public async Task TheTriggerAnswers200ThenA429ProblemWhenTheCallerIsOverTheLimitAndA404ForAnotherContainer()
    {
        PublicFilesOptions files = new();
        files.Containers[Basemap].RateLimitPerMinute = 1;
        (PublicFilesApi? api, FakeService _, FixedTimeProvider _) = Make(
            new MakeOptions { Files = files }
        );
        GetPublicFilesToken trigger = new(api);

        (IActionResult Result, HttpContext Context) first =
            await RunTriggerAsync(trigger, "basemap");
        (IActionResult Result, HttpContext Context) second =
            await RunTriggerAsync(trigger, "basemap");
        (IActionResult Result, HttpContext Context) other =
            await RunTriggerAsync(trigger, "media");

        Assert.Equal(
            200,
            Assert.IsType<OkObjectResult>(first.Result).StatusCode
        );
        Assert.Equal(
            429,
            Assert.IsType<ObjectResult>(second.Result).StatusCode
        );
        Assert.Equal(404, Assert.IsType<ObjectResult>(other.Result).StatusCode);
        Assert.Equal(
            "no-store",
            first.Context.Response.Headers.CacheControl.ToString()
        );
    }

    private static async Task<(
        IActionResult Result,
        HttpContext Context
    )> RunTriggerAsync(GetPublicFilesToken trigger, string container)
    {
        DefaultHttpContext context = new();
        context.Request.Headers[ClientAddress.ForwardedFor] = "203.0.113.50";
        context.Request.QueryString = new QueryString(
            "?container=" + container
        );
        return (
            await trigger.Run(context.Request, CancellationToken.None),
            context
        );
    }
}
