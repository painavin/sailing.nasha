/*
 * Module Name
 *
 *      BoatTimeZoneFacts.cs
 *
 * Reference
 *
 *      docs/architecture/common/time-and-dates.md section 1
 *      docs/architecture/common/time-and-dates.md section 3
 *
 * Abstract
 *
 *      The boat time zone follows the boat: one lookup per run from the last
 *      GPS fix it handled, written only when it changes, audited by field name.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Extensions.Time.Testing;
using NashaApi.Apis;
using NashaLib.Common;
using NashaLib.Settings;
using NashaLib.Tracking;
using Xunit;

namespace NashaLib.Tests;

public sealed class BoatTimeZoneFacts
{
    private static CancellationToken None => CancellationToken.None;

    // A made-up position: the lookup is faked, so only its answer matters.
    internal static GpsFix AnyGpsFix(
        bool valid = true,
        string vessel = Vessels.Nasha
    ) =>
        new(
            vessel,
            "test",
            GpsFixSourceKind.Push,
            "g1",
            new DateTimeOffset(2030, 1, 10, 12, 0, 0, TimeSpan.Zero),
            10.0,
            20.0,
            valid
        );

    private static string? StoredZone(InMemorySettingsStore store)
    {
        JsonObject? general = store
            .ReadAsync(Vessels.Nasha, SettingDocuments.IdOf("general"), None)
            .Result.Value;
        return
            general?["values"] is JsonObject values
            && values.TryGetPropertyValue(
                BoatTimeZoneDeriver.Key,
                out JsonNode? node
            )
            ? node?.GetValue<string>()
            : null;
    }

    private sealed class Rig
    {
        public Rig(
            string? answer = "America/Chicago",
            ISettingsStore? store = null
        )
        {
            Time = new FakeTimeProvider(
                new DateTimeOffset(2030, 1, 10, 12, 0, 0, TimeSpan.Zero)
            );
            Store = new InMemorySettingsStore();
            Reader = new SettingsReader(Store, Time);
            Answer = answer;
            Zones = new FakeZones((_, _) => Answer);
            Deriver = new BoatTimeZoneDeriver(
                store ?? Store,
                Reader,
                Zones,
                Audit,
                Time
            );
        }

        public string? Answer { get; set; }

        public FakeTimeProvider Time { get; }

        public InMemorySettingsStore Store { get; }

        public SettingsReader Reader { get; }

        public InMemoryAuditLog Audit { get; } = new();

        public FakeZones Zones { get; }

        public BoatTimeZoneDeriver Deriver { get; }

        public string Effective =>
            Reader
                .RefreshAsync(None)
                .Result.Get<string>(BoatTimeZoneDeriver.Key)!;
    }

    private sealed class FailingStore(InMemorySettingsStore inner)
        : ISettingsStore
    {
        public Task<Result<JsonObject?>> ReadAsync(
            string vesselId,
            string documentId,
            CancellationToken cancellationToken
        ) => inner.ReadAsync(vesselId, documentId, cancellationToken);

        public Task<Result> UpdateAsync(
            string vesselId,
            string documentId,
            Func<JsonObject, Result> mutate,
            CancellationToken cancellationToken
        ) =>
            Task.FromResult<Result>(
                Error.Conflict("The settings store is busy.")
            );
    }

    [Fact]
    public async Task APositionGivesTheZoneWhichIsStoredAndAuditedByTheFieldNameOnly()
    {
        Rig rig = new("Pacific/Auckland");

        Result<bool> derived = await rig.Deriver.DeriveAsync(
            Vessels.Nasha,
            AnyGpsFix(),
            None
        );

        Assert.True(derived.IsSuccess && derived.Value);
        Assert.Equal("Pacific/Auckland", rig.Effective);
        Assert.Equal(1, rig.Zones.Lookups);
        Assert.Equal(
            [AuditActions.SettingIntent, AuditActions.SettingUpdate],
            rig.Audit.Entries.Select(entry => entry.Action)
        );
        Assert.All(rig.Audit.Entries, entry =>
        {
            Assert.Equal(
                ("system", BoatTimeZoneDeriver.Key),
                (entry.Actor, entry.TargetId)
            );
            Assert.Equal(BoatTimeZoneDeriver.Key, entry.ChangedFields[0]);
            Assert.DoesNotContain(
                "Auckland",
                JsonSerializer.Serialize(entry),
                StringComparison.Ordinal
            );
            Assert.DoesNotContain(
                "10",
                string.Concat(entry.ChangedFields.Skip(1)),
                StringComparison.Ordinal
            );
        });
    }

    [Fact]
    public async Task TheSameZoneWritesNothingAndAChangedZoneWritesOnce()
    {
        Rig rig = new("America/Chicago");
        await rig.Deriver.DeriveAsync(Vessels.Nasha, AnyGpsFix(), None);
        int audited = rig.Audit.Entries.Count;

        Result<bool> same = await rig.Deriver.DeriveAsync(
            Vessels.Nasha,
            AnyGpsFix(),
            None
        );
        rig.Answer = "America/Denver";
        Result<bool> changed = await rig.Deriver.DeriveAsync(
            Vessels.Nasha,
            AnyGpsFix(),
            None
        );

        Assert.False(same.Value);
        Assert.Equal(audited, rig.Audit.Entries.Count - 2);
        Assert.True(changed.Value);
        Assert.Equal("America/Denver", rig.Effective);
    }

    [Fact]
    public async Task NoGpsFixAnInvalidOneOrTheSimulatedVesselKeepTheDefaultAndLookUpNothing()
    {
        Rig rig = new();

        Result<bool> none = await rig.Deriver.DeriveAsync(
            Vessels.Nasha,
            null,
            None
        );
        Result<bool> invalid = await rig.Deriver.DeriveAsync(
            Vessels.Nasha,
            AnyGpsFix(valid: false),
            None
        );
        Result<bool> simulated = await rig.Deriver.DeriveAsync(
            Vessels.Sim,
            AnyGpsFix(vessel: Vessels.Sim),
            None
        );

        Assert.All([none, invalid, simulated], result =>
            Assert.False(result.Value)
        );
        Assert.Equal(0, rig.Zones.Lookups);
        Assert.Equal(
            NashaLib.Logbook.LogbookOptions.DefaultBoatTimeZone,
            rig.Effective
        );
        Assert.Empty(rig.Audit.Entries);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("Etc/GMT+3")]
    public async Task ALookupThatCannotAnswerKeepsTheStoredZone(string? answer)
    {
        Rig rig = new("America/Chicago");
        await rig.Deriver.DeriveAsync(Vessels.Nasha, AnyGpsFix(), None);
        int audited = rig.Audit.Entries.Count;
        rig.Answer = answer;

        Result<bool> kept = await rig.Deriver.DeriveAsync(
            Vessels.Nasha,
            AnyGpsFix(),
            None
        );

        Assert.False(kept.Value);
        Assert.Equal("America/Chicago", rig.Effective);
        Assert.Equal(audited, rig.Audit.Entries.Count);
    }

    [Fact]
    public async Task AFailedWriteIsAuditedAsAbortedAndReportedNotSwallowed()
    {
        Rig rig = new("America/Chicago");
        BoatTimeZoneDeriver deriver = new(
            new FailingStore(rig.Store),
            rig.Reader,
            rig.Zones,
            rig.Audit,
            rig.Time
        );

        Result<bool> derived = await deriver.DeriveAsync(
            Vessels.Nasha,
            AnyGpsFix(),
            None
        );

        Assert.Equal(ErrorKind.Conflict, derived.Error!.Kind);
        Assert.Equal(
            [AuditActions.SettingIntent, AuditActions.SettingAborted],
            rig.Audit.Entries.Select(entry => entry.Action)
        );
        Assert.Null(StoredZone(rig.Store));
    }

    [Fact]
    public async Task ManyGpsFixesInOneRunCauseOneLookupAndOneWrite()
    {
        ProcessHarness harness = new();
        await harness.SeedAsync();

        ProcessRunSummary summary = (
            await harness.Runner.RunAsync(
                Vessels.Nasha,
                harness.Request(),
                None
            )
        ).Value;

        Assert.Equal(ProcessRunStatus.Done, summary.Status);
        Assert.Equal(1, harness.BoatZones.Lookups);
        Assert.Equal("America/Chicago", StoredZone(harness.SettingsStore));
        Assert.Equal(
            2,
            ((InMemoryAuditLog)harness.Audit).Entries.Count(entry =>
                entry.TargetId == BoatTimeZoneDeriver.Key
            )
        );
    }

    [Fact]
    public async Task ARunWithNothingNewDoesNoLookupAndWritesNothing()
    {
        ProcessHarness harness = new();
        await harness.SeedAsync();
        await harness.Runner.RunAsync(Vessels.Nasha, harness.Request(), None);
        harness.BoatZoneAnswer = "America/Denver";

        ProcessRunSummary again = (
            await harness.Runner.RunAsync(
                Vessels.Nasha,
                harness.Request(),
                None
            )
        ).Value;

        Assert.Equal(ProcessRunStatus.Done, again.Status);
        Assert.Equal(1, harness.BoatZones.Lookups);
        Assert.Equal("America/Chicago", StoredZone(harness.SettingsStore));
    }

    [Fact]
    public async Task AReprocessReDerivesTheZoneFromTheNewestGpsFixAndAnUnansweredOneKeepsIt()
    {
        ProcessHarness harness = new();
        await harness.SeedAsync();
        await harness.Runner.RunAsync(Vessels.Nasha, harness.Request(), None);
        ProcessRunRequest reprocess = new("owner-1", ProcessRunSource.Button)
        {
            Reprocess = true,
        };

        harness.BoatZoneAnswer = "America/Denver";
        await harness.Runner.RunAsync(Vessels.Nasha, reprocess, None);
        Assert.Equal("America/Denver", StoredZone(harness.SettingsStore));
        Assert.Equal(2, harness.BoatZones.Lookups);

        harness.BoatZoneAnswer = null;
        await harness.Runner.RunAsync(Vessels.Nasha, reprocess, None);
        Assert.Equal("America/Denver", StoredZone(harness.SettingsStore));
        Assert.Equal(3, harness.BoatZones.Lookups);
    }

    [Fact]
    public void TheCatalogRowIsReadOnlyAndSystemWrittenSoNoSaveOrImportCanSetIt()
    {
        Assert.True(
            SettingsCatalog.TryGet(
                BoatTimeZoneDeriver.Key,
                out SettingDefinition? row
            )
        );
        Assert.True(row.ReadOnly && row.SystemWritten && row.Wired);
        Assert.False(row.IsEditable);
    }

    // The zone says roughly where the boat is now, so no public type may carry
    // it; the public keeps UTC.
    [Fact]
    public void NoPublicAnswerTypeCarriesTheBoatTimeZone()
    {
        IEnumerable<Type> publicTypes = typeof(PublicPassageSet)
            .Assembly.GetTypes()
            .Concat(typeof(PublicPassagesApi).Assembly.GetTypes())
            .Where(type =>
                type.Name.StartsWith("Public", StringComparison.Ordinal)
            )
            .Append(typeof(LifetimeStatsResponse));

        Assert.NotEmpty(publicTypes);
        Assert.DoesNotContain(
            publicTypes.SelectMany(type => type.GetProperties()),
            property =>
                property.Name.Contains(
                    "TimeZone",
                    StringComparison.OrdinalIgnoreCase
                )
        );
        Assert.DoesNotContain(
            typeof(PublicSiteResponse).GetProperties(),
            property =>
                property.Name.Contains(
                    "Zone",
                    StringComparison.OrdinalIgnoreCase
                )
        );
    }

    [Fact]
    public void TheTimeZoneChoicesRouteIsGoneFromNashaFn()
    {
        IEnumerable<string> routes = typeof(NashaFn.Apis.Http.ListSettings)
            .Assembly.GetTypes()
            .SelectMany(type => type.GetMethods())
            .SelectMany(method => method.GetParameters())
            .SelectMany(parameter =>
                parameter.GetCustomAttributes<HttpTriggerAttribute>()
            )
            .Select(trigger => trigger.Route ?? string.Empty);

        Assert.DoesNotContain(routes, route =>
            route.Contains("time-zones", StringComparison.Ordinal)
        );
        Assert.DoesNotContain(
            typeof(NashaFn.Apis.Http.ListSettings).Assembly.GetTypes(),
            type => type.Name == "ListTimeZoneChoices"
        );
    }

    [Fact]
    public async Task TheTimeZoneChoicesRouteIsGoneFromNashaWeb()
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

        List<string> patterns =
        [
            .. ((IEndpointRouteBuilder)app)
                .DataSources.SelectMany(source => source.Endpoints)
                .OfType<RouteEndpoint>()
                .Select(endpoint =>
                    endpoint.RoutePattern.RawText ?? string.Empty
                ),
        ];

        Assert.NotEmpty(patterns);
        Assert.DoesNotContain(patterns, pattern =>
            pattern.Contains("time-zones", StringComparison.Ordinal)
        );
    }
}
