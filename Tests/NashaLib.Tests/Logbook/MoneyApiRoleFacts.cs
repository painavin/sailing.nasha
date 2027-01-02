/*
 * Module Name
 *
 *      MoneyApiRoleFacts.cs
 *
 * Reference
 *
 *      docs/architecture/logbook/money-card.md section 3
 *      docs/architecture/logbook/money-card.md section 4
 *
 * Abstract
 *
 *      Who may read the Money card (Editor and Owner; every other caller
 *      gets a 404, never a 403), and what it counts: Cancelled projects and
 *      jobs are left out, a job's series is named by its newest job, and a
 *      Spare carries no money.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NashaApi.Apis;
using NashaApi.Helpers;
using NashaLib.Common;
using NashaLib.Inventory;
using NashaLib.Logbook;
using Xunit;

namespace NashaLib.Tests;

public class MoneyApiRoleFacts
{
    private static readonly DateTimeOffset _now = LogbookApiFixture.Now;

    private static AuditStamp Stamp(int daysAgo) =>
        new("someone", _now.AddDays(-daysAgo), "someone", _now);

    private static Project Project(
        string id,
        ProjectStatus status = ProjectStatus.Active,
        string category = "Plumbing",
        string? seriesId = null,
        string? title = null,
        int createdDaysAgo = 10
    ) =>
        new(
            id,
            Vessels.Nasha,
            title ?? $"Project {id}",
            null,
            category,
            ProjectPriority.Normal,
            status,
            null,
            null,
            null,
            null,
            null,
            Stamp(createdDaysAgo)
        )
        {
            Kind = seriesId is null
                ? ProjectKind.Project
                : ProjectKind.Maintenance,
            Maintenance = seriesId is null
                ? null
                : new MaintenanceInfo(seriesId) { RepeatDays = 365 },
        };

    private static ProjectNote Note(
        Project project,
        decimal? cost,
        int daysAgo
    ) =>
        new(
            LogbookIds.NewId(),
            Vessels.Nasha,
            project.Id,
            "Paid",
            _now.AddDays(-daysAgo),
            [],
            Role.Editor,
            Stamp(daysAgo)
        )
        {
            Cost = cost,
        };

    private static async Task<(
        MoneyApi Api,
        InMemoryLogbookStore Store
    )> MakeAsync(FakeSpareStore? spares = null)
    {
        InMemoryLogbookStore store = new();
        Project plumbing = Project("p-plumbing");
        Project cancelled = Project("p-cancelled", ProjectStatus.Cancelled);
        Project oldOil = Project(
            "j-old",
            seriesId: "s-oil",
            title: "Oil change 2025",
            createdDaysAgo: 300
        );
        Project newOil = Project(
            "j-new",
            seriesId: "s-oil",
            title: "Port engine oil",
            createdDaysAgo: 5
        );
        Project skipped = Project(
            "j-skipped",
            ProjectStatus.Cancelled,
            seriesId: "s-zinc"
        );
        foreach (
            Project project in new[]
            {
                plumbing,
                cancelled,
                oldOil,
                newOil,
                skipped,
            }
        )
        {
            await store.CreateProjectAsync(project, CancellationToken.None);
        }

        foreach (
            (Project project, decimal cost) in new[]
            {
                (plumbing, 100m),
                (cancelled, 900m),
                (oldOil, 20m),
                (newOil, 30m),
                (skipped, 50m),
            }
        )
        {
            await store.CreateNoteAsync(
                Note(project, cost, 3),
                CancellationToken.None
            );
        }

        MoneyApi api = new(
            store,
            store,
            spares ?? new FakeSpareStore(),
            new RoleGuard(),
            new TestOptionsMonitor<LogbookOptions>(new LogbookOptions()),
            new FixedTimeProvider(_now)
        );
        return (api, store);
    }

    private static Task<Result<MoneyResponse>> GetAsync(
        MoneyApi api,
        NashaPrincipal principal,
        string? area = "Projects",
        string? period = null,
        string? group = null,
        string vesselId = "nasha"
    ) =>
        api.GetAsync(
            principal,
            vesselId,
            new MoneyQuery
            {
                Area = area,
                Period = period,
                Group = group,
            },
            CancellationToken.None
        );

    [Theory]
    [InlineData(LogbookCaller.Anonymous, false)]
    [InlineData(LogbookCaller.Guest, false)]
    [InlineData(LogbookCaller.Lookout, false)]
    [InlineData(LogbookCaller.Crew, false)]
    [InlineData(LogbookCaller.Editor, true)]
    [InlineData(LogbookCaller.Owner, true)]
    public async Task OnlyEditorAndOwnerReadTheCardAndEveryoneElseGets404(
        LogbookCaller caller,
        bool allowed
    )
    {
        (MoneyApi api, _) = await MakeAsync();

        foreach (
            string area in new[] { "Projects", "Maintenance", "Inventory" }
        )
        {
            Result<MoneyResponse> result = await GetAsync(
                api,
                LogbookApiFixture.As(caller),
                area
            );

            Assert.Equal(allowed, result.IsSuccess);
            if (!allowed)
            {
                Assert.Equal(ErrorKind.NotFound, result.Error!.Kind);
            }
        }
    }

    [Fact]
    public async Task ARefusedCallerIsToldNotFoundEvenForABadQueryOrVessel()
    {
        (MoneyApi api, _) = await MakeAsync();

        foreach (
            LogbookCaller caller in new[]
            {
                LogbookCaller.Anonymous,
                LogbookCaller.Crew,
            }
        )
        {
            Result<MoneyResponse> result = await GetAsync(
                api,
                LogbookApiFixture.As(caller),
                area: "nope",
                period: "nope",
                group: "nope"
            );

            Assert.Equal(ErrorKind.NotFound, result.Error!.Kind);
        }

        Result<MoneyResponse> unknown = await GetAsync(
            api,
            LogbookApiFixture.Editor,
            vesselId: "nowhere"
        );
        Assert.Equal(ErrorKind.NotFound, unknown.Error!.Kind);
    }

    [Theory]
    [InlineData(null, null, null, "area")]
    [InlineData("Boat", null, null, "area")]
    [InlineData("Projects", "lately", null, "period")]
    [InlineData("Projects", null, "weekly", "group")]
    [InlineData("Projects", null, "series", "group")]
    [InlineData("Maintenance", null, "kind", "group")]
    [InlineData("Inventory", null, "series", "group")]
    public async Task ABadParameterIsA400NamingIt(
        string? area,
        string? period,
        string? group,
        string field
    )
    {
        (MoneyApi api, _) = await MakeAsync();

        Result<MoneyResponse> result = await GetAsync(
            api,
            LogbookApiFixture.Editor,
            area,
            period,
            group
        );

        Assert.Equal(ErrorKind.Validation, result.Error!.Kind);
        Assert.Contains(field, result.Error.FieldErrors!.Keys);
    }

    [Fact]
    public async Task ProjectsCountTheNotesOfProjectsThatAreNotCancelled()
    {
        (MoneyApi api, _) = await MakeAsync();

        MoneyResponse response = (
            await GetAsync(api, LogbookApiFixture.Owner)
        ).Value;

        Assert.Equal(MoneyArea.Projects, response.Area);
        Assert.Equal("last-12-months", response.Period);
        Assert.Equal(MoneyGroup.Total, response.Group);
        Assert.Equal(100m, response.Spent);
        Assert.Equal([2026], response.Years);
    }

    [Fact]
    public async Task ANoteCountsOnItsSpentOnDayElseOnItsRecordedDay()
    {
        (MoneyApi api, InMemoryLogbookStore store) = await MakeAsync();
        Project project = Project("p-late");
        await store.CreateProjectAsync(project, CancellationToken.None);
        DateTimeOffset lastMarch = new(2025, 3, 10, 12, 0, 0, TimeSpan.Zero);
        await store.CreateNoteAsync(
            Note(project, 40m, 2) with
            {
                SpentOn = lastMarch,
            },
            CancellationToken.None
        );
        await store.CreateNoteAsync(
            Note(project, 5m, 2),
            CancellationToken.None
        );

        MoneyResponse last12 = (
            await GetAsync(api, LogbookApiFixture.Owner, group: "month")
        ).Value;
        MoneyResponse all = (
            await GetAsync(
                api,
                LogbookApiFixture.Owner,
                period: "all",
                group: "year"
            )
        ).Value;

        Assert.Equal(105m, last12.Spent);
        Assert.Equal([2025, 2026], all.Years);
        Assert.Equal(
            [("year:2025", 40m), ("year:2026", 105m)],
            all.Rows.Select(row => (row.Key, row.Spent))
        );
    }

    [Fact]
    public async Task MaintenanceSkipsCancelledJobsAndNamesASeriesByItsNewestJob()
    {
        (MoneyApi api, _) = await MakeAsync();

        MoneyResponse response = (
            await GetAsync(
                api,
                LogbookApiFixture.Editor,
                "Maintenance",
                group: "series"
            )
        ).Value;

        Assert.Equal(50m, response.Spent);
        MoneyRowResponse row = Assert.Single(response.Rows);
        Assert.Equal("series:s-oil", row.Key);
        Assert.Equal("Port engine oil", row.Label);
        Assert.Equal(2, row.Count);
    }

    [Fact]
    public async Task ACategoryIsTheProjectsAndAJobInNoSeriesIsNotInASeriesRow()
    {
        (MoneyApi api, InMemoryLogbookStore store) = await MakeAsync();
        Project loose = Project("j-loose", category: "Rigging");
        await store.CreateProjectAsync(
            loose with
            {
                Kind = ProjectKind.Maintenance,
            },
            CancellationToken.None
        );
        await store.CreateNoteAsync(Note(loose, 7m, 2), CancellationToken.None);

        MoneyResponse byCategory = (
            await GetAsync(
                api,
                LogbookApiFixture.Editor,
                "Maintenance",
                group: "category"
            )
        ).Value;
        MoneyResponse bySeries = (
            await GetAsync(
                api,
                LogbookApiFixture.Editor,
                "Maintenance",
                group: "series"
            )
        ).Value;

        Assert.Equal(
            ["category:Plumbing", "category:Rigging"],
            byCategory.Rows.Select(row => row.Key)
        );
        Assert.Equal(
            ["series:s-oil", "series:none"],
            bySeries.Rows.Select(row => row.Key)
        );
    }

    [Fact]
    public async Task InventoryCountsToolsAndEquipmentByPurchaseDateAndNeverSpares()
    {
        FakeSpareStore spares = new();
        DateTimeOffset at = _now.AddDays(-30);
        await spares.CreateAsync(
            Spare("t-1", SpareKind.Tool, 40m, at),
            CancellationToken.None
        );
        await spares.CreateAsync(
            Spare("e-1", SpareKind.Equipment, 900m, at),
            CancellationToken.None
        );
        await spares.CreateAsync(
            Spare("t-2", SpareKind.Tool, 5m, null),
            CancellationToken.None
        );
        await spares.CreateAsync(
            Spare("s-1", SpareKind.Spare, 77m, at),
            CancellationToken.None
        );
        await spares.CreateAsync(
            Spare("t-3", SpareKind.Tool, null, at),
            CancellationToken.None
        );
        (MoneyApi api, _) = await MakeAsync(spares);

        MoneyResponse dated = (
            await GetAsync(
                api,
                LogbookApiFixture.Editor,
                "Inventory",
                group: "kind"
            )
        ).Value;
        MoneyResponse all = (
            await GetAsync(api, LogbookApiFixture.Editor, "Inventory", "all")
        ).Value;

        Assert.Equal(
            [("kind:Tool", 40m), ("kind:Equipment", 900m)],
            dated.Rows.Select(row => (row.Key, row.Spent))
        );
        Assert.Equal(945m, all.Spent);
    }

    private static Spare Spare(
        string id,
        SpareKind kind,
        decimal? paid,
        DateTimeOffset? purchasedAt
    ) =>
        new(id, Vessels.Nasha, id, "Tools", 1, 0, Stamp(1))
        {
            Kind = kind,
            Paid = paid,
            PurchasedAt = purchasedAt,
        };
}
