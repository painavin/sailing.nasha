/*
 * Module Name
 *
 *      LogbookStoreContract.NoteCosts.cs
 *
 * Reference
 *
 *      docs/architecture/logbook/money-card.md section 10
 *
 * Abstract
 *
 *      What every INoteCostSource keeps: the dated costs of the notes of one
 *      kind of project, for one vessel, and nothing else.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using NashaLib.Logbook;
using Xunit;

namespace NashaLib.Tests;

public abstract partial class LogbookStoreContract
{
    private INoteCostSource Costs => (INoteCostSource)Store;

    [StoreFact]
    public async Task NoteCostsListOnlyNotesWithACostOfTheKindAndTheVessel()
    {
        Project project = (await AddAsync(ProjectStatus.Active)).Value;
        Project job = NewJob();
        await Store.CreateProjectAsync(job, None);
        Project elsewhere = (
            await AddAsync(ProjectStatus.Active, vesselId: Simulated)
        ).Value;
        await Store.CreateNoteAsync(
            NewNote(project, Day(3), "n-cost") with
            {
                Cost = 12.5m,
            },
            None
        );
        await Store.CreateNoteAsync(NewNote(project, Day(4), "n-none"), None);
        await Store.CreateNoteAsync(
            NewNote(project, Day(5), "n-zero") with
            {
                Cost = 0m,
            },
            None
        );
        await Store.CreateNoteAsync(
            NewNote(job, Day(6), "n-job") with
            {
                Cost = 7m,
            },
            None
        );
        await Store.CreateNoteAsync(
            NewNote(elsewhere, Day(7), "n-sim") with
            {
                Cost = 99m,
            },
            None
        );

        IReadOnlyList<NoteCost> projects = await Costs.ListNoteCostsAsync(
            Real,
            ProjectKind.Project,
            None
        );
        IReadOnlyList<NoteCost> jobs = await Costs.ListNoteCostsAsync(
            Real,
            ProjectKind.Maintenance,
            None
        );

        Assert.Equal(
            [
                new NoteCost(project.Id, Day(3), 12.5m),
                new NoteCost(project.Id, Day(5), 0m),
            ],
            projects.OrderBy(cost => cost.RecordedAt)
        );
        Assert.Equal([new NoteCost(job.Id, Day(6), 7m)], jobs);
    }

    [StoreFact]
    public async Task NoteCostsCarryTheSpentOnDayWhenTheNoteHasOne()
    {
        Project project = (await AddAsync(ProjectStatus.Active)).Value;
        await Store.CreateNoteAsync(
            NewNote(project, Day(9), "n-late") with
            {
                Cost = 40m,
                SpentOn = Day(2),
            },
            None
        );
        await Store.CreateNoteAsync(
            NewNote(project, Day(10), "n-plain") with
            {
                Cost = 5m,
            },
            None
        );

        IReadOnlyList<NoteCost> costs = await Costs.ListNoteCostsAsync(
            Real,
            ProjectKind.Project,
            None
        );

        Assert.Equal(
            [
                new NoteCost(project.Id, Day(9), 40m) { SpentOn = Day(2) },
                new NoteCost(project.Id, Day(10), 5m),
            ],
            costs.OrderBy(cost => cost.RecordedAt)
        );
    }

    [StoreFact]
    public async Task NoteCostsForgetANoteWhenItsProjectIsDeleted()
    {
        Versioned<Project> project = await AddAsync(ProjectStatus.Active);
        await Store.CreateNoteAsync(
            NewNote(project.Value, Day(3), "n-cost") with
            {
                Cost = 5m,
            },
            None
        );

        await Store.DeleteProjectAsync(
            Real,
            project.Value.Id,
            project.ETag,
            None
        );

        Assert.Empty(
            await Costs.ListNoteCostsAsync(Real, ProjectKind.Project, None)
        );
    }
}
