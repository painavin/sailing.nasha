/*
 * Module Name
 *
 *      LogbookApiMaintenanceRoleFacts.cs
 *
 * Reference
 *
 *      docs/architecture/logbook/maintenance.md section 4
 *
 * Abstract
 *
 *      Who may read and write maintenance jobs: the kind parameter on the
 *      existing routes, and a job on the project routes, with literal
 *      expected statuses.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using NashaApi.Apis;
using NashaApi.Helpers;
using NashaLib.Common;
using NashaLib.Logbook;
using Xunit;
using F = NashaLib.Tests.LogbookApiFixture;

namespace NashaLib.Tests;

public enum JobCall
{
    ListJobs,
    SearchJobs,
    JobDashboard,
    CreateJob,
    GetJob,
    UpdateJob,
    DeleteJob,
}

public class LogbookApiMaintenanceRoleFacts
{
    private static readonly string[] _vessels =
    [
        Vessels.Nasha,
        Vessels.Sim,
        F.UnknownVessel,
    ];

    public static TheoryData<JobCall, LogbookCaller, string> EveryCall()
    {
        TheoryData<JobCall, LogbookCaller, string> data = new();
        foreach (JobCall call in Enum.GetValues<JobCall>())
        {
            foreach (LogbookCaller caller in Enum.GetValues<LogbookCaller>())
            {
                foreach (string vessel in _vessels)
                {
                    data.Add(call, caller, vessel);
                }
            }
        }

        return data;
    }

    private static bool IsWrite(JobCall call) =>
        call is JobCall.CreateJob or JobCall.UpdateJob or JobCall.DeleteJob;

    // Literal. Columns follow LogbookCaller: Anonymous, Guest (no role),
    // Lookout, Crew, Editor, Owner; the simulated vessel needs an Editor.
    private static int Expected(
        JobCall call,
        LogbookCaller caller,
        string vessel
    )
    {
        int[] row = (vessel, IsWrite(call)) switch
        {
            (Vessels.Nasha, false) => [401, 403, 200, 200, 200, 200],
            (Vessels.Nasha, true) => [401, 403, 403, 403, 200, 200],
            (Vessels.Sim, _) => [401, 403, 403, 403, 200, 200],
            _ => [404, 404, 404, 404, 404, 404],
        };
        int status = row[(int)caller];
        return status == 200 && call == JobCall.DeleteJob ? 204 : status;
    }

    private static Project NewJob(string vesselId) =>
        new(
            LogbookIds.NewId(),
            vesselId,
            "Port engine oil",
            null,
            "Engines",
            ProjectPriority.Normal,
            ProjectStatus.Planned,
            null,
            null,
            null,
            F.Now.AddDays(5),
            null,
            F.Stamp(F.OwnerId, F.Now.AddDays(-10))
        )
        {
            Kind = ProjectKind.Maintenance,
            Maintenance = new MaintenanceInfo(LogbookIds.NewId())
            {
                RepeatDays = 365,
            },
        };

    private static async Task<Result> CallAsync(
        F fixture,
        JobCall call,
        NashaPrincipal principal,
        string vessel
    )
    {
        string seedVessel = vessel == F.UnknownVessel ? Vessels.Nasha : vessel;
        Project job = NewJob(seedVessel);
        Versioned<Project> stored = (
            await fixture.Store.CreateProjectAsync(job, CancellationToken.None)
        ).Value;
        ProjectRef reference = new(vessel, job.Id);
        CancellationToken none = CancellationToken.None;
        ProjectRequest request = F.ProjectRequest() with
        {
            Kind = ProjectKind.Maintenance,
            Maintenance = new MaintenanceRequest { RepeatDays = 365 },
        };

        return call switch
        {
            JobCall.ListJobs => await fixture.Api.ListProjectsAsync(
                principal,
                new ListProjectsQuery(vessel) { Kind = "Maintenance" },
                none
            ),
            JobCall.SearchJobs => await fixture.Api.SearchAsync(
                principal,
                new SearchLogbookQuery(vessel, "engine")
                {
                    Kind = "Maintenance",
                },
                none
            ),
            JobCall.JobDashboard => await fixture.Api.GetDashboardAsync(
                principal,
                vessel,
                "Maintenance",
                none
            ),
            JobCall.CreateJob => await fixture.Api.CreateProjectAsync(
                principal,
                new CreateProjectCommand(vessel, request),
                none
            ),
            JobCall.GetJob => await fixture.Api.GetProjectAsync(
                principal,
                reference,
                none
            ),
            JobCall.UpdateJob => await fixture.Api.UpdateProjectAsync(
                principal,
                new UpdateProjectCommand(reference, request, stored.ETag),
                none
            ),
            JobCall.DeleteJob => await fixture.Api.DeleteProjectAsync(
                principal,
                new DeleteProjectCommand(reference, stored.ETag),
                none
            ),
            _ => throw new ArgumentOutOfRangeException(nameof(call)),
        };
    }

    [Theory]
    [MemberData(nameof(EveryCall))]
    public async Task EveryJobCallChecksTheVesselThenTheArea(
        JobCall call,
        LogbookCaller caller,
        string vessel
    )
    {
        F fixture = new();
        NashaPrincipal principal = F.As(caller);

        Result result = await CallAsync(fixture, call, principal, vessel);

        int status = result.IsSuccess
            ? (call == JobCall.DeleteJob ? 204 : StatusCodes.Status200OK)
            : ApiProblems.StatusCodeFor(
                result.Error,
                principal.IsAuthenticated
            );
        Assert.Equal(Expected(call, caller, vessel), status);
    }

    // A refused write leaves nothing behind: no new job, no audit entry.
    [Theory]
    [InlineData(LogbookCaller.Anonymous)]
    [InlineData(LogbookCaller.Guest)]
    [InlineData(LogbookCaller.Lookout)]
    [InlineData(LogbookCaller.Crew)]
    public async Task ARefusedCallerCreatingAJobStoresAndAuditsNothing(
        LogbookCaller caller
    )
    {
        F fixture = new();

        await CallAsync(
            fixture,
            JobCall.CreateJob,
            F.As(caller),
            Vessels.Nasha
        );

        // The call seeds its own job, so one is stored and none is added.
        Assert.Single(
            await fixture.Store.ListProjectsAsync(
                Vessels.Nasha,
                CancellationToken.None
            )
        );
        Assert.Empty(fixture.Audit.Entries);
    }
}
