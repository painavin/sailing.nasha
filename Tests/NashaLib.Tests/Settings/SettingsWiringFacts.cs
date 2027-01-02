/*
 * Module Name
 *
 *      SettingsWiringFacts.cs
 *
 * Abstract
 *
 *      Tests: settings wiring.
 *
 * Author
 *
 *      Navin Pai
 *
 */
// Each setting wired in the "wire the settings that have a feature behind them"
// change: its default reproduces what the code did before (literal numbers, not
// the constants), and a value saved through the settings service changes the
// consumer that reads it.
using System;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using NashaApi.Apis;
using NashaApi.Helpers;
using NashaLib.Common;
using NashaLib.Inventory;
using NashaLib.Logbook;
using NashaLib.Settings;
using NashaLib.Tracking;
using Xunit;
using F = NashaLib.Tests.LogbookApiFixture;

namespace NashaLib.Tests;

public sealed class SettingsWiringFacts
{
    private static CancellationToken None => CancellationToken.None;

    private static string Key(string section, string name) =>
        section + ":" + name;

    private static JsonArray Names(params string[] names) =>
        new([.. names.Select(name => (JsonNode?)JsonValue.Create(name))]);

    private static JsonArray Toggles(params (string Name, bool On)[] items) =>
        new([
            .. items.Select(item =>
                (JsonNode?)
                    new JsonObject { ["name"] = item.Name, ["on"] = item.On }
            ),
        ]);

    private static LogbookApi ApiOver(
        F fixture,
        SettingsProcess process,
        IMediaStore? media = null
    ) =>
        new(
            fixture.Store,
            media ?? fixture.Media,
            process.Monitor<MediaOptions>(),
            fixture.Audit,
            fixture.Directory,
            new RoleGuard(),
            process.Monitor<LogbookOptions>(),
            fixture.Clock,
            fixture.Limiter,
            fixture.Readings,
            fixture.Logger
        );

    private static async Task SeedProjectsAsync(
        F fixture,
        ProjectStatus status,
        int count
    )
    {
        for (int projectIdx = 0; projectIdx < count; projectIdx++)
        {
            Project project = new(
                LogbookIds.NewId(),
                Vessels.Nasha,
                $"{status} {projectIdx}",
                null,
                "Rigging",
                ProjectPriority.Normal,
                status,
                null,
                null,
                status == ProjectStatus.Complete
                    ? F.Now.AddDays(-projectIdx)
                    : null,
                null,
                null,
                F.Stamp(F.OwnerId, F.Now.AddDays(-projectIdx))
            );
            Assert.True(
                (
                    await fixture.Store.CreateProjectAsync(project, None)
                ).IsSuccess
            );
        }
    }

    private static ProjectSectionResponse Section(
        ProjectListResponse list,
        ProjectSection section
    ) => list.Sections.Single(item => item.Section == section);

    // ---- Defaults reproduce today's behaviour ----

    [Fact]
    public void EveryWiredDefaultIsWhatTheCodeDidBefore()
    {
        LogbookOptions logbook = new();
        Assert.Equal(
            [
                "Electrical",
                "Plumbing",
                "Rigging",
                "Engines",
                "Electronics",
                "Hull",
                "Interior",
                "Safety",
                "Housekeeping",
                "Exterior",
                "Appliance",
                "Tender",
                "Miscellaneous",
                "Livability",
            ],
            logbook.EffectiveCategories
        );
        Assert.Equal(
            ["owner", "editor", "crew"],
            logbook.EffectiveAssignableRoles
        );
        Assert.Equal(
            ("America/New_York", 10, 10, 200, 100, 5),
            (
                logbook.BoatTimeZone,
                logbook.PlannedPageSize,
                logbook.CompletedPageSize,
                logbook.OpenSectionLimit,
                logbook.MaxPageSize,
                logbook.LatestNotes
            )
        );
        MediaOptions media = new();
        Assert.Equal(
            (30, 3, 4 * 1024 * 1024, 24),
            (
                media.UploadUrlMinutes,
                media.ReadUrlMinutes,
                media.BlockSizeBytes,
                media.StalePendingHours
            )
        );
        Assert.Equal(
            (1_000_000L, 50L * 1024 * 1024),
            (media.Limits.MaxPhotoBytes, media.Limits.MaxDocumentBytes)
        );
        Assert.Equal(2048, media.PhotoLongEdgePx);
        PublicFilesOptions token = new();
        Assert.All(token.Containers.Values, entry =>
            Assert.Equal(
                (60, 15, 60),
                (
                    entry.TokenLifetimeMinutes,
                    entry.RenewalMarginMinutes,
                    entry.RateLimitPerMinute
                )
            )
        );
        Assert.Equal(
            ["basemap", "site"],
            token.Containers.Keys.Order(StringComparer.Ordinal)
        );
        Assert.Equal(5, token.ListingCacheMinutes);
        Assert.Equal(60, new SiteOptions().PublicRateLimitPerMinute);
        Assert.Equal(60, StatsApi.RateLimitPerMinute);
        Assert.Equal(60, PublicPassagesApi.RateLimitPerMinute);
        Assert.Equal(5, LogbookLimits.NotesOnProjectDetail);
    }

    [Fact]
    public async Task NothingStoredLeavesTheAppsettingsValueInForce()
    {
        using SettingsProcess process = new(
            appsettings: new System.Collections.Generic.Dictionary<
                string,
                string?
            >
            {
                [Key(LogbookOptions.SectionName, "PlannedPageSize")] = "12",
                [Key(MediaOptions.SectionName, "UploadUrlMinutes")] = "45",
            }
        );
        await process.Reader.RefreshAsync(None);

        Assert.Equal(12, process.Value<LogbookOptions>().PlannedPageSize);
        Assert.Equal(45, process.Value<MediaOptions>().UploadUrlMinutes);
    }

    // ---- Logbook ----

    [Fact]
    public async Task TheStoredMediaLimitsAreWhatTheSiteIsToldAndFollowASave()
    {
        F fixture = new();
        using SettingsProcess process = new();
        LogbookApi api = ApiOver(fixture, process);
        Assert.Equal(
            new MediaLimitsResponse(1_000_000, 50L * 1024 * 1024, 2048),
            (await api.GetSettingsAsync(F.Owner, Vessels.Nasha, None))
                .Value
                .Media
        );

        await process.SaveAsync(
            Key(MediaOptions.SectionName, "MaxPhotoBytes"),
            JsonValue.Create(2_000_000)!
        );
        await process.SaveAsync(
            Key(MediaOptions.SectionName, "MaxPdfMiB"),
            JsonValue.Create(100)!
        );
        await process.SaveAsync(
            Key(MediaOptions.SectionName, "PhotoLongEdgePx"),
            JsonValue.Create(3000)!
        );

        Assert.Equal(
            new MediaLimitsResponse(2_000_000, 100L * 1024 * 1024, 3000),
            (await api.GetSettingsAsync(F.Owner, Vessels.Nasha, None))
                .Value
                .Media
        );
    }

    [Fact]
    public async Task AStoredBoatTimeZoneIsWhatTheSiteIsTold()
    {
        F fixture = new();
        using SettingsProcess process = new();
        LogbookApi api = ApiOver(fixture, process);
        Assert.Equal(
            "America/New_York",
            (await api.GetSettingsAsync(F.Owner, Vessels.Nasha, None))
                .Value
                .BoatTimeZone
        );

        await process.SetBoatTimeZoneAsync("America/Los_Angeles");

        Assert.Equal(
            "America/Los_Angeles",
            (await api.GetSettingsAsync(F.Owner, Vessels.Nasha, None))
                .Value
                .BoatTimeZone
        );
    }

    [Fact]
    public async Task AStoredBoatTimeZoneIsOnlyTheSplittersFallbackAndChangesNoThreshold()
    {
        using SettingsProcess process = new();
        SplitRulesSource source = new(
            process.Monitor<SegmentOptions>(),
            process.Monitor<LogbookOptions>()
        );
        Assert.Equal("America/New_York", source.Current.BoatTimeZone);
        SegmentOptions before = source.Current.Segments;

        await process.SetBoatTimeZoneAsync("Pacific/Auckland");

        Assert.Equal("Pacific/Auckland", source.Current.BoatTimeZone);
        Assert.Equal(
            before.StayMinMinutes,
            source.Current.Segments.StayMinMinutes
        );
    }

    [Fact]
    public async Task ASaveOfTheBoatTimeZoneIsRefusedAsReadOnlyAndNothingIsStored()
    {
        using SettingsProcess process = new();

        Result saved = await process.TrySaveAsync(
            Key(LogbookOptions.SectionName, "BoatTimeZone"),
            JsonValue.Create("Pacific/Auckland")!
        );

        Assert.True(saved.IsFailure);
        Assert.Equal(
            "America/New_York",
            process.Value<LogbookOptions>().BoatTimeZone
        );
    }

    [Fact]
    public async Task EveryReaderOfTheBoatTimeZoneGetsTheStoredOneThroughTheSettingsReader()
    {
        F fixture = new();
        using SettingsProcess process = new();
        LogbookApi api = ApiOver(fixture, process);
        SplitRulesSource rules = new(
            process.Monitor<SegmentOptions>(),
            process.Monitor<LogbookOptions>()
        );

        await process.SetBoatTimeZoneAsync("Pacific/Auckland");

        Assert.Equal(
            "Pacific/Auckland",
            process.Value<LogbookOptions>().BoatTimeZone
        );
        Assert.Equal("Pacific/Auckland", rules.Current.BoatTimeZone);
        Assert.Equal(
            "Pacific/Auckland",
            (await api.GetSettingsAsync(F.Owner, Vessels.Nasha, None))
                .Value
                .BoatTimeZone
        );
        Assert.Equal(
            "Pacific/Auckland",
            process.Reader.Current.Get<string>(BoatTimeZoneDeriver.Key)
        );
    }

    [Fact]
    public async Task AStoredCategoryListReplacesTheConfiguredOne()
    {
        F fixture = new();
        using SettingsProcess process = new(
            appsettings: new System.Collections.Generic.Dictionary<
                string,
                string?
            >
            {
                [Key(LogbookOptions.SectionName, "Categories") + ":0"] =
                    "Config only",
            }
        );
        LogbookApi api = ApiOver(fixture, process);
        Assert.Equal(
            ["Config only"],
            (await api.GetSettingsAsync(F.Owner, Vessels.Nasha, None))
                .Value
                .Categories
        );

        await process.SaveAsync(
            Key(LogbookOptions.SectionName, "Categories"),
            Names("Sails", "Galley")
        );

        Assert.Equal(
            ["Sails", "Galley"],
            (await api.GetSettingsAsync(F.Owner, Vessels.Nasha, None))
                .Value
                .Categories
        );
    }

    [Fact]
    public async Task AnEmptyOrRepeatedCategoryListIsRefused()
    {
        using SettingsProcess process = new();

        Assert.True(
            (
                await process.TrySaveAsync(
                    Key(LogbookOptions.SectionName, "Categories"),
                    Names()
                )
            ).IsFailure
        );
        Assert.True(
            (
                await process.TrySaveAsync(
                    Key(LogbookOptions.SectionName, "Categories"),
                    Names("Sails", "sails")
                )
            ).IsFailure
        );
        Assert.Equal(
            LogbookOptions.DefaultCategories,
            process.Value<LogbookOptions>().EffectiveCategories
        );
    }

    [Fact]
    public async Task SwitchingARoleOffRemovesItsPeopleFromTheAssigneeList()
    {
        F fixture = new();
        using SettingsProcess process = new();
        LogbookApi api = ApiOver(fixture, process);
        Assert.Contains(
            "Alex Crew",
            (
                await api.GetSettingsAsync(F.Owner, Vessels.Nasha, None)
            ).Value.Assignees.Select(assignee => assignee.Name)
        );

        await process.SaveAsync(
            Key(LogbookOptions.SectionName, "AssignableRoles"),
            Toggles(("owner", true), ("editor", true), ("crew", false))
        );

        Assert.Equal(
            ["Navin", "Shannon"],
            (
                await api.GetSettingsAsync(F.Owner, Vessels.Nasha, None)
            ).Value.Assignees.Select(assignee => assignee.Name)
        );
    }

    [Fact]
    public async Task SwitchingEveryRoleOffIsRefusedNotTreatedAsTheDefaults()
    {
        using SettingsProcess process = new();

        Result saved = await process.TrySaveAsync(
            Key(LogbookOptions.SectionName, "AssignableRoles"),
            Toggles(("owner", false), ("editor", false), ("crew", false))
        );

        Assert.True(saved.IsFailure);
        Assert.Equal(
            ["owner", "editor", "crew"],
            process.Value<LogbookOptions>().EffectiveAssignableRoles
        );
    }

    [Fact]
    public async Task StoredPageSizesChangeWhatTheProjectListReturns()
    {
        F fixture = new();
        await SeedProjectsAsync(fixture, ProjectStatus.Planned, 15);
        await SeedProjectsAsync(fixture, ProjectStatus.Complete, 15);
        await SeedProjectsAsync(fixture, ProjectStatus.Active, 12);
        using SettingsProcess process = new();
        LogbookApi api = ApiOver(fixture, process);
        ProjectListResponse before = (
            await api.ListProjectsAsync(
                F.Crew,
                new ListProjectsQuery(Vessels.Nasha),
                None
            )
        ).Value;
        Assert.Equal(
            (10, 10, 12),
            (
                Section(before, ProjectSection.Planned).Items.Count,
                Section(before, ProjectSection.Completed).Items.Count,
                Section(before, ProjectSection.Active).Items.Count
            )
        );

        await process.SaveAsync(
            Key(LogbookOptions.SectionName, "PlannedPageSize"),
            JsonValue.Create(4)!
        );
        await process.SaveAsync(
            Key(LogbookOptions.SectionName, "CompletedPageSize"),
            JsonValue.Create(6)!
        );
        await process.SaveAsync(
            Key(LogbookOptions.SectionName, "OpenSectionLimit"),
            JsonValue.Create(10)!
        );
        ProjectListResponse after = (
            await api.ListProjectsAsync(
                F.Crew,
                new ListProjectsQuery(Vessels.Nasha),
                None
            )
        ).Value;

        Assert.Equal(
            (4, 6, 10),
            (
                Section(after, ProjectSection.Planned).Items.Count,
                Section(after, ProjectSection.Completed).Items.Count,
                Section(after, ProjectSection.Active).Items.Count
            )
        );
        Assert.NotNull(Section(after, ProjectSection.Active).NextCursor);
    }

    [Fact]
    public async Task AStoredLargestPageCutsALargerRequest()
    {
        F fixture = new();
        await SeedProjectsAsync(fixture, ProjectStatus.Planned, 30);
        using SettingsProcess process = new();
        LogbookApi api = ApiOver(fixture, process);
        ListProjectsQuery asked = new(Vessels.Nasha)
        {
            Section = "planned",
            Limit = "1000",
        };
        Assert.Equal(
            30,
            Section(
                (await api.ListProjectsAsync(F.Crew, asked, None)).Value,
                ProjectSection.Planned
            ).Items.Count
        );

        await process.SaveAsync(
            Key(LogbookOptions.SectionName, "MaxPageSize"),
            JsonValue.Create(12)!
        );

        Assert.Equal(
            12,
            Section(
                (await api.ListProjectsAsync(F.Crew, asked, None)).Value,
                ProjectSection.Planned
            ).Items.Count
        );
    }

    [Fact]
    public async Task ALowerLargestPageThanASectionSizeIsRefused()
    {
        using SettingsProcess process = new();

        Result saved = await process.TrySaveAsync(
            Key(LogbookOptions.SectionName, "MaxPageSize"),
            JsonValue.Create(10)!
        );
        Assert.True(saved.IsSuccess, saved.ToString());
        Assert.True(
            (
                await process.TrySaveAsync(
                    Key(LogbookOptions.SectionName, "PlannedPageSize"),
                    JsonValue.Create(11)!
                )
            ).IsFailure
        );
        Assert.True(
            (
                await process.TrySaveAsync(
                    Key(LogbookOptions.SectionName, "MaxPageSize"),
                    JsonValue.Create(9)!
                )
            ).IsFailure
        );
    }

    [Fact]
    public async Task AStoredLatestNotesCountChangesHowManyNotesAProjectDetailCarries()
    {
        F fixture = new();
        LogbookSeed seed = await fixture.SeedAsync();
        for (int noteIdx = 0; noteIdx < 8; noteIdx++)
        {
            ProjectNote note = new(
                LogbookIds.NewId(),
                Vessels.Nasha,
                seed.Project.Value.Id,
                $"Note {noteIdx}",
                F.Now.AddMinutes(noteIdx),
                [],
                Role.Editor,
                F.Stamp(F.OwnerId, F.Now.AddMinutes(noteIdx))
            );
            Assert.True(
                (await fixture.Store.CreateNoteAsync(note, None)).IsSuccess
            );
        }

        using SettingsProcess process = new();
        LogbookApi api = ApiOver(fixture, process);
        Assert.Equal(
            5,
            (await api.GetProjectAsync(F.Owner, seed.ProjectRef, None))
                .Value
                .LatestNotes
                .Count
        );

        await process.SaveAsync(
            Key(LogbookOptions.SectionName, "LatestNotes"),
            JsonValue.Create(7)!
        );

        Assert.Equal(
            7,
            (await api.GetProjectAsync(F.Owner, seed.ProjectRef, None))
                .Value
                .LatestNotes
                .Count
        );
    }

    // ---- Media ----

    [Fact]
    public async Task StoredLinkLifetimesChangeTheExpiryOfTheLinksTheStoreGrants()
    {
        using SettingsProcess process = new();
        FakeTimeProvider clock = new(
            new DateTimeOffset(2026, 12, 10, 12, 0, 0, TimeSpan.Zero)
        );
        InMemoryMediaStore store = new(clock, process.Monitor<MediaOptions>());
        string name = NoteMedia.BlobName(
            Vessels.Nasha,
            LogbookIds.NewId(),
            LogbookIds.NewId()
        );
        Assert.Equal(
            clock.GetUtcNow().AddMinutes(30),
            (await store.GrantUploadAsync(name, None)).ExpiresAt
        );
        Assert.Equal(
            clock.GetUtcNow().AddMinutes(3),
            (
                await store.GrantReadAsync(
                    new MediaReadRequest(name, "image/jpeg", "a.jpg"),
                    None
                )
            ).ExpiresAt
        );

        await process.SaveAsync(
            Key(MediaOptions.SectionName, "UploadUrlMinutes"),
            JsonValue.Create(50)!
        );
        await process.SaveAsync(
            Key(MediaOptions.SectionName, "ReadUrlMinutes"),
            JsonValue.Create(9)!
        );

        Assert.Equal(
            clock.GetUtcNow().AddMinutes(50),
            (await store.GrantUploadAsync(name, None)).ExpiresAt
        );
        Assert.Equal(
            clock.GetUtcNow().AddMinutes(9),
            (
                await store.GrantReadAsync(
                    new MediaReadRequest(name, "image/jpeg", "a.jpg"),
                    None
                )
            ).ExpiresAt
        );
    }

    [Fact]
    public async Task AStoredBlockSizeIsWhatTheUploadRequestTellsTheBrowser()
    {
        F fixture = new();
        LogbookSeed seed = await fixture.SeedAsync();
        using SettingsProcess process = new();
        LogbookApi api = ApiOver(fixture, process);
        UploadAttachmentRequest request = F.UploadRequest(900);
        Assert.Equal(
            4 * 1024 * 1024,
            (
                await api.RequestUploadAsync(
                    F.Editor,
                    new UploadAttachmentCommand(seed.NoteRef, request),
                    None
                )
            )
                .Value
                .Upload!
                .BlockSizeBytes
        );

        await process.SaveAsync(
            Key(MediaOptions.SectionName, "BlockSizeBytes"),
            JsonValue.Create(1024 * 1024)!
        );

        Assert.Equal(
            1024 * 1024,
            (
                await api.RequestUploadAsync(
                    F.Editor,
                    new UploadAttachmentCommand(
                        seed.NoteRef,
                        F.UploadRequest(900)
                    ),
                    None
                )
            )
                .Value
                .Upload!
                .BlockSizeBytes
        );
    }

    [Fact]
    public async Task StoredUploadLimitsChangeWhichNewFilesGetASlot()
    {
        F fixture = new();
        LogbookSeed seed = await fixture.SeedAsync();
        using SettingsProcess process = new();
        LogbookApi api = ApiOver(fixture, process);
        UploadAttachmentRequest photo = F.UploadRequest(1_500_000);
        UploadAttachmentRequest pdf = new(
            NoteAttachmentKind.Document,
            "manual.pdf",
            MediaFiles.PdfType,
            60L * 1024 * 1024,
            false
        );
        Assert.Equal(
            ErrorKind.Validation,
            (
                await api.RequestUploadAsync(
                    F.Editor,
                    new UploadAttachmentCommand(seed.NoteRef, photo),
                    None
                )
            )
                .Error
                ?.Kind
        );
        Assert.Equal(
            ErrorKind.Validation,
            (
                await api.RequestUploadAsync(
                    F.Editor,
                    new UploadAttachmentCommand(seed.NoteRef, pdf),
                    None
                )
            )
                .Error
                ?.Kind
        );

        await process.SaveAsync(
            Key(MediaOptions.SectionName, "MaxPhotoBytes"),
            JsonValue.Create(2_000_000)!
        );
        await process.SaveAsync(
            Key(MediaOptions.SectionName, "MaxPdfMiB"),
            JsonValue.Create(100)!
        );

        Assert.True(
            (
                await api.RequestUploadAsync(
                    F.Editor,
                    new UploadAttachmentCommand(seed.NoteRef, photo),
                    None
                )
            ).IsSuccess
        );
        Assert.True(
            (
                await api.RequestUploadAsync(
                    F.Editor,
                    new UploadAttachmentCommand(seed.NoteRef, pdf),
                    None
                )
            ).IsSuccess
        );
    }

    [Fact]
    public async Task AStoredStalePendingAgeChangesWhichUploadsTheCleanUpCommandFindsEvenInAFreshProcess()
    {
        F fixture = new();
        LogbookSeed seed = await fixture.SeedAsync();
        Versioned<ProjectNote> stored = (
            await fixture.Store.GetNoteAsync(
                Vessels.Nasha,
                seed.Project.Value.Id,
                seed.Note.Value.Id,
                None
            )
        ).Value;
        NoteAttachment stale = new(
            LogbookIds.NewId(),
            NoteAttachmentKind.Photo,
            "old.jpg",
            "image/jpeg",
            10,
            false,
            NoteAttachmentStatus.Pending
        )
        {
            RequestedAt = F.Now - TimeSpan.FromHours(30),
        };
        await fixture.Store.ReplaceNoteAsync(
            stored.Value with
            {
                Attachments = [.. stored.Value.Attachments, stale],
            },
            stored.ETag,
            None
        );

        using SettingsProcess owner = new();
        await owner.SaveAsync(
            Key(MediaOptions.SectionName, "StalePendingHours"),
            JsonValue.Create(48)!
        );
        using SettingsProcess fresh = new(owner.Store);
        FakeConsole console = new(isInputInteractive: false);
        CleanPendingCommand command = new(
            fixture.Store,
            new InMemoryInventoryStore(),
            fixture.Media,
            fixture.Audit,
            console,
            fixture.Clock,
            fresh.Monitor<MediaOptions>(),
            fresh.Reader
        );

        Assert.True(
            (await command.RunAsync(new CleanPendingOptions(), None)).IsSuccess
        );

        Assert.Contains(
            "older than 48 hours: 0 on 0 note",
            console.OutWriter.ToString(),
            StringComparison.Ordinal
        );
    }

    // ---- Basemap token ----

    // The per-container keys are read by ContainerReadToken through
    // IOptionsMonitor; PublicFilesFacts runs the service itself.
    [Fact]
    public async Task TheBasemapKeysReachTheTokenOptionsInAFreshProcess()
    {
        using SettingsProcess owner = new();
        await owner.SaveAsync(
            "Nasha:PublicFiles:Containers:basemap:TokenLifetimeMinutes",
            JsonValue.Create(120)!
        );
        await owner.SaveAsync(
            "Nasha:PublicFiles:Containers:basemap:RenewalMarginMinutes",
            JsonValue.Create(30)!
        );
        await owner.SaveAsync(
            "Nasha:PublicFiles:Containers:basemap:RateLimitPerMinute",
            JsonValue.Create(200)!
        );
        await owner.SaveAsync(
            "Nasha:PublicFiles:Containers:site:RateLimitPerMinute",
            JsonValue.Create(7)!
        );
        using SettingsProcess fresh = new(owner.Store);
        await fresh.Reader.RefreshAsync(None);

        PublicFilesOptions token = fresh.Value<PublicFilesOptions>();

        PublicContainerOptions basemap = token.Containers["basemap"];
        Assert.Equal(
            (120, 30, 200),
            (
                basemap.TokenLifetimeMinutes,
                basemap.RenewalMarginMinutes,
                basemap.RateLimitPerMinute
            )
        );

        // The other container keeps its defaults except the one saved value,
        // and nothing is added or lost.
        PublicContainerOptions site = token.Containers["site"];
        Assert.Equal(
            (60, 15, 7),
            (
                site.TokenLifetimeMinutes,
                site.RenewalMarginMinutes,
                site.RateLimitPerMinute
            )
        );
        Assert.Equal(
            ["basemap", "site"],
            token.Containers.Keys.Order(StringComparer.Ordinal)
        );
    }

    [Fact]
    public async Task ARenewalMarginAtOrAboveTheLifetimeIsRefused()
    {
        using SettingsProcess process = new();

        Assert.True(
            (
                await process.TrySaveAsync(
                    "Nasha:PublicFiles:Containers:basemap:RenewalMarginMinutes",
                    JsonValue.Create(60)!
                )
            ).IsFailure
        );
        Assert.True(
            (
                await process.TrySaveAsync(
                    "Nasha:PublicFiles:Containers:site:TokenLifetimeMinutes",
                    JsonValue.Create(10)!
                )
            ).IsFailure
        );
    }

    // ---- Public rate limit ----

    [Fact]
    public async Task AStoredPublicRateLimitChangesHowManyCallsAnAddressMakes()
    {
        using SettingsProcess process = new();
        FakeTimeProvider time = new(
            new DateTimeOffset(2026, 12, 10, 12, 0, 0, TimeSpan.Zero)
        );
        StatsApi api = new(
            new InMemoryLifetimeStatsStore(),
            new TestOptionsMonitor<NashaLib.Tracking.LifetimeStatsOptions>(
                new NashaLib.Tracking.LifetimeStatsOptions()
            ),
            process.Monitor<SiteOptions>(),
            time,
            TestRateLimiter.New()
        );
        await process.SaveAsync(
            "Nasha:Site:PublicRateLimitPerMinute",
            JsonValue.Create(10)!
        );

        for (int callIdx = 0; callIdx < 10; callIdx++)
        {
            Assert.True(
                (await api.GetLifetimeAsync("203.0.113.7", None)).IsSuccess
            );
        }

        Assert.Equal(
            ErrorKind.RateLimited,
            (await api.GetLifetimeAsync("203.0.113.7", None)).Error!.Kind
        );
    }

    [Fact]
    public async Task APublicRateLimitBelowTheFloorIsRefused()
    {
        using SettingsProcess process = new();

        Assert.True(
            (
                await process.TrySaveAsync(
                    "Nasha:Site:PublicRateLimitPerMinute",
                    JsonValue.Create(9)!
                )
            ).IsFailure
        );
        Assert.Equal(60, process.Value<SiteOptions>().PublicRateLimitPerMinute);
    }
}
