/*
 * Module Name
 *
 *      LogbookApiMaintenanceMeterAudienceFacts.cs
 *
 * Reference
 *
 *      docs/architecture/logbook/maintenance.md section 4
 *      docs/architecture/readings/readings.md section 4
 *
 * Abstract
 *
 *      A job's meter follows the audience of its Readings series: a caller
 *      who may not read the series gets no reading and no meter id in the
 *      job list, dashboard, search and detail, and cannot name it on a save.
 *      Literal expectations for every audience against every caller.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NashaApi.Apis;
using NashaLib.Common;
using NashaLib.Logbook;
using NashaLib.Readings;
using Xunit;
using F = NashaLib.Tests.LogbookApiFixture;

namespace NashaLib.Tests;

public sealed class LogbookApiMaintenanceMeterAudienceFacts
{
    private const string Meter = "m-aaaaaaaa";

    private static CancellationToken None => CancellationToken.None;

    // Literal. Columns: Crew, Lookout, Editor, Owner; true when the caller
    // may read a series of that audience.
    private static bool[] Reads(SeriesAudience audience) =>
        audience switch
        {
            SeriesAudience.Public => [true, true, true, true],
            SeriesAudience.Crew => [true, true, true, true],
            SeriesAudience.Lookout => [false, true, true, true],
            SeriesAudience.Editor => [false, false, true, true],
            SeriesAudience.Owner => [false, false, false, true],
            _ => throw new ArgumentOutOfRangeException(nameof(audience)),
        };

    private static bool CanRead(
        SeriesAudience audience,
        LogbookCaller caller
    ) =>
        Reads(audience)[
            caller switch
            {
                LogbookCaller.Crew => 0,
                LogbookCaller.Lookout => 1,
                LogbookCaller.Editor => 2,
                LogbookCaller.Owner => 3,
                _ => throw new ArgumentOutOfRangeException(nameof(caller)),
            }
        ];

    public static TheoryData<SeriesAudience, LogbookCaller> Matrix()
    {
        TheoryData<SeriesAudience, LogbookCaller> data = new();
        LogbookCaller[] callers =
        [
            LogbookCaller.Crew,
            LogbookCaller.Lookout,
            LogbookCaller.Editor,
            LogbookCaller.Owner,
        ];
        foreach (SeriesAudience audience in Enum.GetValues<SeriesAudience>())
        {
            foreach (LogbookCaller caller in callers)
            {
                data.Add(audience, caller);
            }
        }

        return data;
    }

    // The job is overdue by its date, so the dashboard lists it.
    private static async Task<(F Fixture, Project Job)> SeedAsync(
        SeriesAudience audience,
        double reading = 4000,
        int dueInDays = -3
    )
    {
        F fixture = new();
        await fixture.ReadingsStore.CreateSeriesAsync(
            new ReadingSeries(
                Vessels.Nasha,
                Meter,
                "Generator hours",
                SeriesKind.Counter,
                "h",
                F.Now
            )
            {
                Audience = audience,
                Latest = new LatestReading(
                    reading,
                    F.Now.AddDays(-2),
                    ReadingSource.Manual,
                    null
                ),
            },
            None
        );
        Project job = new(
            LogbookIds.NewId(),
            Vessels.Nasha,
            "Generator engine oil",
            null,
            "Engines",
            ProjectPriority.Normal,
            ProjectStatus.Planned,
            null,
            null,
            null,
            F.Now.AddDays(dueInDays),
            null,
            F.Stamp(F.OwnerId, F.Now.AddDays(-10))
        )
        {
            Kind = ProjectKind.Maintenance,
            Maintenance = new MaintenanceInfo(LogbookIds.NewId())
            {
                MeterId = Meter,
                RepeatUsage = 250m,
                DueReading = 4370m,
            },
        };
        await fixture.Store.CreateProjectAsync(job, None);
        return (fixture, job);
    }

    private static void AssertSeen(
        bool mayRead,
        MaintenanceResponse? maintenance
    )
    {
        Assert.NotNull(maintenance);
        Assert.Equal(mayRead ? 4000m : null, maintenance.CurrentReading);
        Assert.Equal(mayRead ? Meter : null, maintenance.MeterId);
    }

    private static MaintenanceRequest MeterRequest() =>
        new()
        {
            MeterId = Meter,
            RepeatUsage = 250m,
            DueReading = 4370m,
        };

    [Theory]
    [MemberData(nameof(Matrix))]
    public async Task TheJobListShowsAMeterOnlyToACallerWhoMayReadItsSeries(
        SeriesAudience audience,
        LogbookCaller caller
    )
    {
        (F fixture, _) = await SeedAsync(audience);

        ProjectListResponse list = (
            await fixture.Api.ListProjectsAsync(
                F.As(caller),
                new ListProjectsQuery(Vessels.Nasha)
                {
                    View = ProjectView.All.ToString(),
                    Kind = "Maintenance",
                },
                None
            )
        ).Value;

        AssertSeen(
            CanRead(audience, caller),
            Assert.Single(list.Pane!.Items).Project.Maintenance
        );
    }

    [Theory]
    [MemberData(nameof(Matrix))]
    public async Task TheDashboardShowsAMeterOnlyToACallerWhoMayReadItsSeries(
        SeriesAudience audience,
        LogbookCaller caller
    )
    {
        (F fixture, _) = await SeedAsync(audience);

        DashboardResponse dashboard = (
            await fixture.Api.GetDashboardAsync(
                F.As(caller),
                Vessels.Nasha,
                "Maintenance",
                None
            )
        ).Value;

        DashboardPanelResponse overdue = dashboard.Panels.Single(panel =>
            panel.Panel == DashboardPanel.OverdueTasks
        );
        AssertSeen(
            CanRead(audience, caller),
            Assert.Single(overdue.Projects).Maintenance
        );
    }

    [Theory]
    [MemberData(nameof(Matrix))]
    public async Task SearchShowsAMeterOnlyToACallerWhoMayReadItsSeries(
        SeriesAudience audience,
        LogbookCaller caller
    )
    {
        (F fixture, _) = await SeedAsync(audience);

        LogbookSearchResponse found = (
            await fixture.Api.SearchAsync(
                F.As(caller),
                new SearchLogbookQuery(Vessels.Nasha, "generator")
                {
                    Kind = "Maintenance",
                },
                None
            )
        ).Value;

        AssertSeen(
            CanRead(audience, caller),
            Assert.Single(found.Results).Item.Project.Maintenance
        );
    }

    [Theory]
    [MemberData(nameof(Matrix))]
    public async Task TheDetailShowsAMeterOnlyToACallerWhoMayReadItsSeries(
        SeriesAudience audience,
        LogbookCaller caller
    )
    {
        (F fixture, Project job) = await SeedAsync(audience);

        ProjectDetailResponse detail = (
            await fixture.Api.GetProjectAsync(
                F.As(caller),
                new ProjectRef(Vessels.Nasha, job.Id),
                None
            )
        ).Value;

        AssertSeen(CanRead(audience, caller), detail.Project.Maintenance);
    }

    // Crew and Lookout may not write a job at all (403). An Editor or Owner
    // naming a series above their level gets the answer for one that does not
    // exist.
    [Theory]
    [MemberData(nameof(Matrix))]
    public async Task ASaveNamesOnlyASeriesTheCallerMayRead(
        SeriesAudience audience,
        LogbookCaller caller
    )
    {
        (F fixture, Project job) = await SeedAsync(audience);
        string etag = (
            await fixture.Store.GetProjectAsync(Vessels.Nasha, job.Id, None)
        )
            .Value
            .ETag;

        Result<ProjectResponse> saved = await fixture.Api.UpdateProjectAsync(
            F.As(caller),
            new UpdateProjectCommand(
                new ProjectRef(Vessels.Nasha, job.Id),
                F.ProjectRequest() with
                {
                    Title = "Generator engine oil",
                    Kind = ProjectKind.Maintenance,
                    Status = ProjectStatus.Planned,
                    StartDate = null,
                    Maintenance = MeterRequest(),
                },
                etag
            ),
            None
        );

        if (caller is LogbookCaller.Crew or LogbookCaller.Lookout)
        {
            Assert.Equal(ErrorKind.Forbidden, saved.Error!.Kind);
        }
        else if (CanRead(audience, caller))
        {
            Assert.True(saved.IsSuccess);
            Assert.Equal(Meter, saved.Value.Maintenance!.MeterId);
        }
        else
        {
            Assert.Equal(ErrorKind.Validation, saved.Error!.Kind);
            Assert.Contains(
                "maintenance.meterId",
                saved.Error.FieldErrors!.Keys
            );
        }
    }

    [Fact]
    public async Task AnEditorCannotCreateAJobOnASeriesAboveTheirLevel()
    {
        (F fixture, _) = await SeedAsync(SeriesAudience.Owner);

        Result<ProjectResponse> created = await fixture.Api.CreateProjectAsync(
            F.Editor,
            new CreateProjectCommand(
                Vessels.Nasha,
                F.ProjectRequest() with
                {
                    Kind = ProjectKind.Maintenance,
                    Status = ProjectStatus.Planned,
                    StartDate = null,
                    Maintenance = MeterRequest(),
                }
            ),
            None
        );

        Assert.Contains(
            "maintenance.meterId",
            created.Error!.FieldErrors!.Keys
        );
    }

    // 4400 is past the due reading 4370 and the date is a month off: the job
    // is overdue by its reading only for a caller who sees the reading.
    [Theory]
    [InlineData(LogbookCaller.Crew, false)]
    [InlineData(LogbookCaller.Editor, false)]
    [InlineData(LogbookCaller.Owner, true)]
    public async Task AnUnreadableMeterNeverMakesAJobOverdueByUsage(
        LogbookCaller caller,
        bool overdue
    )
    {
        (F fixture, Project job) = await SeedAsync(
            SeriesAudience.Owner,
            reading: 4400,
            dueInDays: 30
        );

        ProjectDetailResponse detail = (
            await fixture.Api.GetProjectAsync(
                F.As(caller),
                new ProjectRef(Vessels.Nasha, job.Id),
                None
            )
        ).Value;

        Assert.Equal(overdue, detail.Project.Maintenance!.Overdue);
    }
}
