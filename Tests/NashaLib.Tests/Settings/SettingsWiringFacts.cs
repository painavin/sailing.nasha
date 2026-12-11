// Each setting wired in the "wire the settings that have a feature behind them" change: its default reproduces what the code did before
// (literal numbers, not the constants), and a value saved through the settings service changes the consumer that reads it.
using System;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;

using Microsoft.Extensions.Time.Testing;

using NashaApi.Apis;
using NashaApi.Helpers;

using NashaLib.Common;
using NashaLib.Logbook;
using NashaLib.Settings;
using NashaLib.Tracking;

using Xunit;

using F = NashaLib.Tests.LogbookApiFixture;


namespace NashaLib.Tests;

public sealed class SettingsWiringFacts
{
    private static CancellationToken None => CancellationToken.None;

    private static string Key(string section, string name) => section + ":" + name;

    private static JsonArray Names(params string[] names) => new([.. names.Select(name => (JsonNode?)JsonValue.Create(name))]);

    private static JsonArray Toggles(params (string Name, bool On)[] items) =>
        new([.. items.Select(item => (JsonNode?)new JsonObject { ["name"] = item.Name, ["on"] = item.On })]);

    private static LogbookApi ApiOver(F fixture, SettingsProcess process, IMediaStore? media = null) =>
        new(fixture.Store, media ?? fixture.Media, process.Monitor<MediaOptions>(), fixture.Audit, fixture.Directory, new RoleGuard(), process.Monitor<LogbookOptions>(), fixture.Clock, fixture.Logger);

    private static async Task SeedProjectsAsync(F fixture, ProjectStatus status, int count)
    {
        for (var projectIdx = 0; projectIdx < count; projectIdx++)
        {
            var project = new Project(
                LogbookIds.NewId(), Vessels.Nasha, $"{status} {projectIdx}", null, "Rigging", ProjectPriority.Normal, status,
                null, null, status == ProjectStatus.Complete ? F.Now.AddDays(-projectIdx) : null, null, null, F.Stamp(F.OwnerId, F.Now.AddDays(-projectIdx)));
            Assert.True((await fixture.Store.CreateProjectAsync(project, None)).IsSuccess);
        }
    }

    private static ProjectSectionResponse Section(ProjectListResponse list, ProjectSection section) => list.Sections.Single(item => item.Section == section);

    // ---- Defaults reproduce today's behaviour ----

    [Fact]
    public void EveryWiredDefaultIsWhatTheCodeDidBefore()
    {
        var logbook = new LogbookOptions();
        Assert.Equal(["Electrical", "Plumbing", "Rigging", "Engines", "Electronics", "Hull", "Interior", "Safety", "Housekeeping", "Exterior", "Miscellaneous", "Imported"], logbook.EffectiveCategories);
        Assert.Equal(["owner", "editor", "crew"], logbook.EffectiveAssignableRoles);
        Assert.Equal(("America/New_York", 10, 10, 200, 100, 5), (logbook.BoatTimeZone, logbook.PlannedPageSize, logbook.CompletedPageSize, logbook.OpenSectionLimit, logbook.MaxPageSize, logbook.LatestNotes));
        var media = new MediaOptions();
        Assert.Equal((30, 3, 4 * 1024 * 1024, 24), (media.UploadUrlMinutes, media.ReadUrlMinutes, media.BlockSizeBytes, media.StalePendingHours));
        var token = new BasemapTokenOptions();
        Assert.Equal((60, 15, 60), (token.TokenLifetimeMinutes, token.RenewalMarginMinutes, token.RateLimitPerMinute));
        Assert.Equal(60, new SiteOptions().PublicRateLimitPerMinute);
        Assert.Equal(60, StatsApi.RateLimitPerMinute);
        Assert.Equal(60, PublicPassagesApi.RateLimitPerMinute);
        Assert.Equal(5, LogbookLimits.NotesOnProjectDetail);
    }

    [Fact]
    public async Task NothingStoredLeavesTheAppsettingsValueInForce()
    {
        using var process = new SettingsProcess(appsettings: new System.Collections.Generic.Dictionary<string, string?>
        {
            [Key(LogbookOptions.SectionName, "PlannedPageSize")] = "12",
            [Key(MediaOptions.SectionName, "UploadUrlMinutes")] = "45",
        });
        await process.Reader.RefreshAsync(None);

        Assert.Equal(12, process.Value<LogbookOptions>().PlannedPageSize);
        Assert.Equal(45, process.Value<MediaOptions>().UploadUrlMinutes);
    }

    // ---- Logbook ----

    [Fact]
    public async Task AStoredBoatTimeZoneIsWhatTheSiteIsTold()
    {
        var fixture = new F();
        using var process = new SettingsProcess();
        var api = ApiOver(fixture, process);
        Assert.Equal("America/New_York", (await api.GetSettingsAsync(F.Owner, Vessels.Nasha, None)).Value.BoatTimeZone);

        await process.SaveAsync(Key(LogbookOptions.SectionName, "BoatTimeZone"), JsonValue.Create("America/Los_Angeles")!);

        Assert.Equal("America/Los_Angeles", (await api.GetSettingsAsync(F.Owner, Vessels.Nasha, None)).Value.BoatTimeZone);
    }

    [Fact]
    public async Task AWindowsTimeZoneIdIsRefusedAndNothingIsStored()
    {
        using var process = new SettingsProcess();

        var saved = await process.TrySaveAsync(Key(LogbookOptions.SectionName, "BoatTimeZone"), JsonValue.Create("Eastern Standard Time")!);

        Assert.True(saved.IsFailure);
        Assert.Equal("America/New_York", process.Value<LogbookOptions>().BoatTimeZone);
    }

    [Fact]
    public async Task AStoredCategoryListReplacesTheConfiguredOneAndKeepsImported()
    {
        var fixture = new F();
        using var process = new SettingsProcess(appsettings: new System.Collections.Generic.Dictionary<string, string?> { [Key(LogbookOptions.SectionName, "Categories") + ":0"] = "Config only" });
        var api = ApiOver(fixture, process);
        Assert.Equal(["Config only", "Imported"], (await api.GetSettingsAsync(F.Owner, Vessels.Nasha, None)).Value.Categories);

        await process.SaveAsync(Key(LogbookOptions.SectionName, "Categories"), Names("Sails", "Galley"));

        Assert.Equal(["Sails", "Galley", "Imported"], (await api.GetSettingsAsync(F.Owner, Vessels.Nasha, None)).Value.Categories);
    }

    [Fact]
    public async Task AnEmptyOrRepeatedCategoryListIsRefused()
    {
        using var process = new SettingsProcess();

        Assert.True((await process.TrySaveAsync(Key(LogbookOptions.SectionName, "Categories"), Names())).IsFailure);
        Assert.True((await process.TrySaveAsync(Key(LogbookOptions.SectionName, "Categories"), Names("Sails", "sails"))).IsFailure);
        Assert.Equal(LogbookOptions.DefaultCategories, process.Value<LogbookOptions>().EffectiveCategories);
    }

    [Fact]
    public async Task SwitchingARoleOffRemovesItsPeopleFromTheAssigneeList()
    {
        var fixture = new F();
        using var process = new SettingsProcess();
        var api = ApiOver(fixture, process);
        Assert.Contains("Alex Crew", (await api.GetSettingsAsync(F.Owner, Vessels.Nasha, None)).Value.Assignees.Select(assignee => assignee.Name));

        await process.SaveAsync(Key(LogbookOptions.SectionName, "AssignableRoles"), Toggles(("owner", true), ("editor", true), ("crew", false)));

        Assert.Equal(["Navin", "Shannon"], (await api.GetSettingsAsync(F.Owner, Vessels.Nasha, None)).Value.Assignees.Select(assignee => assignee.Name));
    }

    [Fact]
    public async Task SwitchingEveryRoleOffIsRefusedNotTreatedAsTheDefaults()
    {
        using var process = new SettingsProcess();

        var saved = await process.TrySaveAsync(Key(LogbookOptions.SectionName, "AssignableRoles"), Toggles(("owner", false), ("editor", false), ("crew", false)));

        Assert.True(saved.IsFailure);
        Assert.Equal(["owner", "editor", "crew"], process.Value<LogbookOptions>().EffectiveAssignableRoles);
    }

    [Fact]
    public async Task StoredPageSizesChangeWhatTheProjectListReturns()
    {
        var fixture = new F();
        await SeedProjectsAsync(fixture, ProjectStatus.Planned, 15);
        await SeedProjectsAsync(fixture, ProjectStatus.Complete, 15);
        await SeedProjectsAsync(fixture, ProjectStatus.Active, 12);
        using var process = new SettingsProcess();
        var api = ApiOver(fixture, process);
        var before = (await api.ListProjectsAsync(F.Crew, new ListProjectsQuery(Vessels.Nasha), None)).Value;
        Assert.Equal((10, 10, 12), (Section(before, ProjectSection.Planned).Items.Count, Section(before, ProjectSection.Completed).Items.Count, Section(before, ProjectSection.Active).Items.Count));

        await process.SaveAsync(Key(LogbookOptions.SectionName, "PlannedPageSize"), JsonValue.Create(4)!);
        await process.SaveAsync(Key(LogbookOptions.SectionName, "CompletedPageSize"), JsonValue.Create(6)!);
        await process.SaveAsync(Key(LogbookOptions.SectionName, "OpenSectionLimit"), JsonValue.Create(10)!);
        var after = (await api.ListProjectsAsync(F.Crew, new ListProjectsQuery(Vessels.Nasha), None)).Value;

        Assert.Equal((4, 6, 10), (Section(after, ProjectSection.Planned).Items.Count, Section(after, ProjectSection.Completed).Items.Count, Section(after, ProjectSection.Active).Items.Count));
        Assert.NotNull(Section(after, ProjectSection.Active).NextCursor);
    }

    [Fact]
    public async Task AStoredLargestPageCutsALargerRequest()
    {
        var fixture = new F();
        await SeedProjectsAsync(fixture, ProjectStatus.Planned, 30);
        using var process = new SettingsProcess();
        var api = ApiOver(fixture, process);
        var asked = new ListProjectsQuery(Vessels.Nasha) { Section = "planned", Limit = "1000" };
        Assert.Equal(30, Section((await api.ListProjectsAsync(F.Crew, asked, None)).Value, ProjectSection.Planned).Items.Count);

        await process.SaveAsync(Key(LogbookOptions.SectionName, "MaxPageSize"), JsonValue.Create(12)!);

        Assert.Equal(12, Section((await api.ListProjectsAsync(F.Crew, asked, None)).Value, ProjectSection.Planned).Items.Count);
    }

    [Fact]
    public async Task ALowerLargestPageThanASectionSizeIsRefused()
    {
        using var process = new SettingsProcess();

        var saved = await process.TrySaveAsync(Key(LogbookOptions.SectionName, "MaxPageSize"), JsonValue.Create(10)!);
        Assert.True(saved.IsSuccess, saved.ToString());
        Assert.True((await process.TrySaveAsync(Key(LogbookOptions.SectionName, "PlannedPageSize"), JsonValue.Create(11)!)).IsFailure);
        Assert.True((await process.TrySaveAsync(Key(LogbookOptions.SectionName, "MaxPageSize"), JsonValue.Create(9)!)).IsFailure);
    }

    [Fact]
    public async Task AStoredLatestNotesCountChangesHowManyNotesAProjectDetailCarries()
    {
        var fixture = new F();
        var seed = await fixture.SeedAsync();
        for (var noteIdx = 0; noteIdx < 8; noteIdx++)
        {
            var note = new ProjectNote(LogbookIds.NewId(), Vessels.Nasha, seed.Project.Value.Id, $"Note {noteIdx}", F.Now.AddMinutes(noteIdx), [], Role.Editor, F.Stamp(F.OwnerId, F.Now.AddMinutes(noteIdx)));
            Assert.True((await fixture.Store.CreateNoteAsync(note, None)).IsSuccess);
        }

        using var process = new SettingsProcess();
        var api = ApiOver(fixture, process);
        Assert.Equal(5, (await api.GetProjectAsync(F.Owner, seed.ProjectRef, None)).Value.LatestNotes.Count);

        await process.SaveAsync(Key(LogbookOptions.SectionName, "LatestNotes"), JsonValue.Create(7)!);

        Assert.Equal(7, (await api.GetProjectAsync(F.Owner, seed.ProjectRef, None)).Value.LatestNotes.Count);
    }

    // ---- Media ----

    [Fact]
    public async Task StoredLinkLifetimesChangeTheExpiryOfTheLinksTheStoreGrants()
    {
        using var process = new SettingsProcess();
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 10, 12, 0, 0, TimeSpan.Zero));
        var store = new InMemoryMediaStore(clock, process.Monitor<MediaOptions>());
        var name = NoteMedia.BlobName(Vessels.Nasha, LogbookIds.NewId(), LogbookIds.NewId());
        Assert.Equal(clock.GetUtcNow().AddMinutes(30), (await store.GrantUploadAsync(name, None)).ExpiresAt);
        Assert.Equal(clock.GetUtcNow().AddMinutes(3), (await store.GrantReadAsync(new MediaReadRequest(name, "image/jpeg", "a.jpg"), None)).ExpiresAt);

        await process.SaveAsync(Key(MediaOptions.SectionName, "UploadUrlMinutes"), JsonValue.Create(50)!);
        await process.SaveAsync(Key(MediaOptions.SectionName, "ReadUrlMinutes"), JsonValue.Create(9)!);

        Assert.Equal(clock.GetUtcNow().AddMinutes(50), (await store.GrantUploadAsync(name, None)).ExpiresAt);
        Assert.Equal(clock.GetUtcNow().AddMinutes(9), (await store.GrantReadAsync(new MediaReadRequest(name, "image/jpeg", "a.jpg"), None)).ExpiresAt);
    }

    [Fact]
    public async Task AStoredBlockSizeIsWhatTheUploadRequestTellsTheBrowser()
    {
        var fixture = new F();
        var seed = await fixture.SeedAsync();
        using var process = new SettingsProcess();
        var api = ApiOver(fixture, process);
        var request = F.UploadRequest(900);
        Assert.Equal(4 * 1024 * 1024, (await api.RequestUploadAsync(F.Editor, new UploadAttachmentCommand(seed.NoteRef, request), None)).Value.Upload.BlockSizeBytes);

        await process.SaveAsync(Key(MediaOptions.SectionName, "BlockSizeBytes"), JsonValue.Create(1024 * 1024)!);

        Assert.Equal(1024 * 1024, (await api.RequestUploadAsync(F.Editor, new UploadAttachmentCommand(seed.NoteRef, F.UploadRequest(900)), None)).Value.Upload.BlockSizeBytes);
    }

    [Fact]
    public async Task AStoredStalePendingAgeChangesWhichUploadsTheCleanUpCommandFindsEvenInAFreshProcess()
    {
        var fixture = new F();
        var seed = await fixture.SeedAsync();
        var stored = (await fixture.Store.GetNoteAsync(Vessels.Nasha, seed.Project.Value.Id, seed.Note.Value.Id, None)).Value;
        var stale = new NoteAttachment(LogbookIds.NewId(), NoteAttachmentKind.Photo, "old.jpg", "image/jpeg", 10, false, NoteAttachmentStatus.Pending) { RequestedAt = F.Now - TimeSpan.FromHours(30) };
        await fixture.Store.ReplaceNoteAsync(stored.Value with { Attachments = [.. stored.Value.Attachments, stale] }, stored.ETag, None);

        using var owner = new SettingsProcess();
        await owner.SaveAsync(Key(MediaOptions.SectionName, "StalePendingHours"), JsonValue.Create(48)!);
        using var fresh = new SettingsProcess(owner.Store);
        var console = new FakeConsole(isInputInteractive: false);
        var command = new CleanPendingCommand(fixture.Store, fixture.Media, fixture.Audit, console, fixture.Clock, fresh.Monitor<MediaOptions>(), fresh.Reader);

        Assert.True((await command.RunAsync(new CleanPendingOptions(), None)).IsSuccess);

        Assert.Contains("older than 48 hours: 0 on 0 note", console.OutWriter.ToString(), StringComparison.Ordinal);
    }

    // ---- Basemap token ----

    // The three basemap keys are read by BasemapApi through IOptionsMonitor; BasemapApiFacts runs the API itself.
    [Fact]
    public async Task TheBasemapKeysReachTheTokenOptionsInAFreshProcess()
    {
        using var owner = new SettingsProcess();
        await owner.SaveAsync("Nasha:Basemap:TokenLifetimeMinutes", JsonValue.Create(120)!);
        await owner.SaveAsync("Nasha:Basemap:RenewalMarginMinutes", JsonValue.Create(30)!);
        await owner.SaveAsync("Nasha:Basemap:RateLimitPerMinute", JsonValue.Create(200)!);
        using var fresh = new SettingsProcess(owner.Store);
        await fresh.Reader.RefreshAsync(None);

        var token = fresh.Value<BasemapTokenOptions>();

        Assert.Equal((120, 30, 200), (token.TokenLifetimeMinutes, token.RenewalMarginMinutes, token.RateLimitPerMinute));
        Assert.Equal("basemap", token.ContainerName);
    }

    [Fact]
    public async Task ARenewalMarginAtOrAboveTheLifetimeIsRefused()
    {
        using var process = new SettingsProcess();

        Assert.True((await process.TrySaveAsync("Nasha:Basemap:RenewalMarginMinutes", JsonValue.Create(60)!)).IsFailure);
        Assert.True((await process.TrySaveAsync("Nasha:Basemap:TokenLifetimeMinutes", JsonValue.Create(10)!)).IsFailure);
    }

    // ---- Public rate limit ----

    [Fact]
    public async Task AStoredPublicRateLimitChangesHowManyCallsAnAddressMakes()
    {
        using var process = new SettingsProcess();
        var time = new FakeTimeProvider(new DateTimeOffset(2026, 12, 10, 12, 0, 0, TimeSpan.Zero));
        var api = new StatsApi(
            new InMemoryLifetimeStatsStore(),
            new TestOptionsMonitor<NashaLib.Tracking.LifetimeStatsOptions>(new NashaLib.Tracking.LifetimeStatsOptions()),
            new TestOptionsMonitor<NashaLib.Tracking.PublicTrackingOptions>(new NashaLib.Tracking.PublicTrackingOptions()),
            process.Monitor<SiteOptions>(),
            time,
            TestRateLimiter.New(),
            new Microsoft.Extensions.Logging.Testing.FakeLogger<StatsApi>());
        await process.SaveAsync("Nasha:Site:PublicRateLimitPerMinute", JsonValue.Create(10)!);

        for (var callIdx = 0; callIdx < 10; callIdx++)
        {
            Assert.True((await api.GetLifetimeAsync("203.0.113.7", None)).IsSuccess);
        }

        Assert.Equal(ErrorKind.RateLimited, (await api.GetLifetimeAsync("203.0.113.7", None)).Error!.Kind);
    }

    [Fact]
    public async Task APublicRateLimitBelowTheFloorIsRefused()
    {
        using var process = new SettingsProcess();

        Assert.True((await process.TrySaveAsync("Nasha:Site:PublicRateLimitPerMinute", JsonValue.Create(9)!)).IsFailure);
        Assert.Equal(60, process.Value<SiteOptions>().PublicRateLimitPerMinute);
    }
}
