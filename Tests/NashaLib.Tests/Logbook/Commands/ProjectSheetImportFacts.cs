/*
 * Module Name
 *
 *      ProjectSheetImportFacts.cs
 *
 * Reference
 *
 *      docs/architecture/logbook/logbook.md section 6
 *      docs/architecture/people/people.md section 1
 *
 * Abstract
 *
 *      The sheet importer's mapping and its verb: made-up CSV text only, never
 *      the real sheet.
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
using Microsoft.Extensions.Options;
using NashaLib.Common;
using NashaLib.Logbook;
using NashaLib.People;
using NashaLib.Settings;
using Xunit;

namespace NashaLib.Tests;

public class ProjectSheetImportFacts
{
    private const string Header = "Date,Task,Priority,Assigned,Status,Notes\n";

    private static readonly LogbookOptions _logbook = new();

    private static ProjectImportPlan Plan(string rows, string header = Header)
    {
        Result<ProjectImportPlan> plan = ProjectSheetImport.Plan(
            header + rows,
            new ProjectSheetImportOptions(_logbook)
        );
        Assert.True(plan.IsSuccess, plan.ToString());
        return plan.Value;
    }

    private static Project OnlyProject(string rows) =>
        Assert.Single(Plan(rows).Projects).Project;

    [Fact]
    public void ReadsQuotedFieldsWithEmbeddedNewlinesAndDoubledQuotesAfterABom()
    {
        ProjectImportPlan plan = Plan(
            "2025-Nov-18,Fix \"the\" hatch,P1,Navin,In progress,\"Line one\nline \"\"two\"\", with comma\"\n",
            "\uFEFF" + Header
        );

        PlannedProject planned = Assert.Single(plan.Projects);
        Assert.Equal("Fix \"the\" hatch", planned.Project.Title);
        ProjectNote note = Assert.Single(planned.Notes);
        Assert.EndsWith(
            "Line one\nline \"two\", with comma",
            note.Text,
            StringComparison.Ordinal
        );
        Assert.Equal(1, plan.RowCount);
    }

    [Fact]
    public void StatusComesFromTheLatestDateEvenWhenRowsAreOutOfOrder()
    {
        Project project = OnlyProject(
            "2025-Nov-24,Hatch,P1,Navin,Completed,done\n"
                + "2025-Nov-18,Hatch,P1,Navin,In progress,started\n"
        );

        Assert.Equal(ProjectStatus.Complete, project.Status);
        Assert.Equal(
            new DateTimeOffset(2025, 11, 18, 17, 0, 0, TimeSpan.Zero),
            project.Stamp.CreatedAt
        );
        Assert.Equal(
            new DateTimeOffset(2025, 11, 24, 17, 0, 0, TimeSpan.Zero),
            project.Stamp.UpdatedAt
        );
    }

    [Fact]
    public void ALaterRowInTheFileBreaksADateTie()
    {
        Project project = OnlyProject(
            "2025-Nov-18,Hatch,P1,Navin,Completed,a\n"
                + "2025-Nov-18,Hatch,P1,Navin,In progress,b\n"
        );

        Assert.Equal(ProjectStatus.Active, project.Status);
    }

    [Theory]
    [InlineData("Completed", ProjectStatus.Complete, null)]
    [InlineData("In progress", ProjectStatus.Active, null)]
    [InlineData("Scheduled", ProjectStatus.Planned, null)]
    [InlineData("Investigate", ProjectStatus.Planned, null)]
    [InlineData("Parts Ordered", ProjectStatus.Blocked, "Parts ordered")]
    [InlineData("Parts Available", ProjectStatus.Blocked, "Parts available")]
    [InlineData(
        "Looking for Parts",
        ProjectStatus.Blocked,
        "Looking for parts"
    )]
    public void MapsEverySheetStatus(
        string sheet,
        ProjectStatus status,
        string? reason
    )
    {
        Project project = OnlyProject(
            $"2025-Nov-18,Hatch,P2,Navin,{sheet},x\n"
        );

        Assert.Equal(status, project.Status);
        Assert.Equal(reason, project.BlockedReason);
        Assert.Equal(LogbookOptions.ImportedCategory, project.Category);
    }

    [Theory]
    [InlineData("P0", ProjectPriority.High)]
    [InlineData("P1", ProjectPriority.High)]
    [InlineData("P2", ProjectPriority.Normal)]
    [InlineData("P3", ProjectPriority.Normal)]
    [InlineData("P4", ProjectPriority.Low)]
    public void MapsEverySheetPriorityAndKeepsTheOriginalInTheFirstNote(
        string sheet,
        ProjectPriority priority
    )
    {
        PlannedProject planned = Assert.Single(
            Plan($"2025-Nov-18,Hatch,{sheet},Navin,Completed,body\n").Projects
        );

        Assert.Equal(priority, planned.Project.Priority);
        Assert.StartsWith(
            $"Priority in the sheet: {sheet}\n",
            planned.Notes[0].Text,
            StringComparison.Ordinal
        );
    }

    [Fact]
    public void FlagsUnknownStatusAndPriorityAndSkipsThoseProjects()
    {
        ProjectImportPlan plan = Plan(
            "2025-Nov-18,Odd status,P1,Navin,Maybe,x\n"
                + "2025-Nov-19,Odd priority,P9,Navin,Completed,x\n"
                + "2025-Nov-20,Fine,P1,Navin,Completed,x\n"
        );

        Assert.Equal("Fine", Assert.Single(plan.Projects).Project.Title);
        Assert.Equal([1, 2], plan.Flags.Select(flag => flag.RowNumber));
    }

    [Fact]
    public void FlagsABadDateAndLeavesTheWholeProjectOut()
    {
        ProjectImportPlan plan = Plan(
            "2025-Nov-18,Hatch,P1,Navin,Completed,x\n18/11/2025,Hatch,P1,Navin,Completed,y\n"
        );

        Assert.Empty(plan.Projects);
        Assert.Equal(2, Assert.Single(plan.Flags).RowNumber);
    }

    [Fact]
    public void AnEmptyNoteStillRecordsTheStatus()
    {
        PlannedProject planned = Assert.Single(
            Plan(
                "2025-Nov-18,Hatch,P1,Navin,Completed,\n2025-Nov-19,Hatch,P1,Navin,Completed,\n"
            ).Projects
        );

        Assert.EndsWith(
            "Status: Completed",
            planned.Notes[0].Text,
            StringComparison.Ordinal
        );
        Assert.Equal("Status: Completed", planned.Notes[1].Text);
    }

    // Renaming InProgress to Active changed no id; these are the ids the same
    // row produced before the rename.
    [Fact]
    public void TheRenameLeavesTheImportIdsAsTheyWere()
    {
        ProjectImportPlan plan = Plan(
            "2025-Nov-18,Hatch,P1,Navin,In progress,started\n"
        );

        string expected = new Guid(
            System
                .Security.Cryptography.SHA256.HashData(
                    System.Text.Encoding.UTF8.GetBytes(
                        "svnasha.import.projects.v1:project:nasha:HATCH"
                    )
                )
                .AsSpan(0, 16)
        ).ToString("N");
        Assert.Equal(expected, plan.Projects[0].Project.Id);
        Assert.Equal(ProjectStatus.Active, plan.Projects[0].Project.Status);
        Assert.Equal(
            expected,
            Plan("2025-Nov-18,Hatch,P1,Navin,Completed,started\n")
                .Projects[0]
                .Project.Id
        );
    }

    [Fact]
    public void ATaskDifferingInCaseOrTrailingSpaceIsOneProject()
    {
        ProjectImportPlan plan = Plan(
            "2025-Nov-18,Hatch,P1,Navin,Completed,a\n2025-Nov-19,hatch ,P1,Navin,Completed,b\n"
        );

        Assert.Equal(2, Assert.Single(plan.Projects).Notes.Count);
        Assert.Equal(
            ProjectSheetImport.ProjectIdFor(Vessels.Nasha, "HATCH"),
            plan.Projects[0].Project.Id
        );
    }

    [Theory]
    [InlineData("Water leak \\nfrom Mast")]
    [InlineData("water leak\\t from  mast")]
    [InlineData("Water  leak from Mast  ")]
    [InlineData("WATER LEAK FROM MAST")]
    public void NamesDifferingOnlyInWhitespaceOrCaseAreOneProject(
        string variant
    )
    {
        string rows =
            $"2025-Nov-18,Water leak from Mast,P1,Navin,Completed,a\n2025-Nov-19,\"{variant.Replace("\\n", "\n", StringComparison.Ordinal).Replace("\\t", "\t", StringComparison.Ordinal)}\",P1,Navin,Completed,b\n";

        PlannedProject planned = Assert.Single(Plan(rows).Projects);

        Assert.Equal("Water leak from Mast", planned.Project.Title);
        Assert.Equal(2, planned.Notes.Count);
        Assert.Equal(
            ProjectSheetImport.ProjectIdFor(
                Vessels.Nasha,
                "water leak from mast"
            ),
            planned.Project.Id
        );
    }

    [Fact]
    public void ANameWithAnEmbeddedNewlineIsShownOnOneLine()
    {
        Project project = OnlyProject(
            "2025-Nov-18,\"Water leak during squall \nfrom Mast\",P1,Navin,Completed,a\n"
        );

        Assert.Equal("Water leak during squall from Mast", project.Title);
    }

    [Fact]
    public void FirstNoteRecordsTheSheetAssignee()
    {
        PlannedProject planned = Assert.Single(
            Plan(
                "2025-Nov-18,Hatch,P1,Shannon,Completed,a\n2025-Nov-19,Hatch,P1,Shannon,Completed,b\n"
            ).Projects
        );

        Assert.Contains(
            "Assigned in the sheet: Shannon",
            planned.Notes[0].Text,
            StringComparison.Ordinal
        );
        Assert.DoesNotContain(
            "Assigned in the sheet",
            planned.Notes[1].Text,
            StringComparison.Ordinal
        );
    }

    [Fact]
    public void SheetDatesBecomeNoonBoatTimeInUtcAcrossDaylightSaving()
    {
        ProjectImportPlan plan = Plan(
            "2025-Jan-10,Winter,P1,Navin,Completed,a\n2025-Jul-10,Summer,P1,Navin,Completed,b\n"
        );

        // America/New_York: UTC-5 in January, UTC-4 in July.
        Assert.Equal(
            new DateTimeOffset(2025, 1, 10, 17, 0, 0, TimeSpan.Zero),
            plan.Projects[0].Notes[0].RecordedAt
        );
        Assert.Equal(
            new DateTimeOffset(2025, 7, 10, 16, 0, 0, TimeSpan.Zero),
            plan.Projects[1].Notes[0].RecordedAt
        );
    }

    [Fact]
    public void NotesSharingADateKeepFileOrderAndTheSameTimesOnARerun()
    {
        const string Rows =
            "2025-Nov-18,Hatch,P1,Navin,In progress,first\n2025-Nov-18,Hatch,P1,Navin,In progress,second\n2025-Nov-18,Hatch,P1,Navin,Completed,third\n";

        IReadOnlyList<ProjectNote> notes = Assert
            .Single(Plan(Rows).Projects)
            .Notes;
        IReadOnlyList<ProjectNote> again = Assert
            .Single(Plan(Rows).Projects)
            .Notes;

        Assert.EndsWith("first", notes[0].Text, StringComparison.Ordinal);
        Assert.Equal(
            ["first", "second", "third"],
            notes
                .OrderBy(note => note.RecordedAt)
                .Select(note => note.Text.Split('\n')[^1])
        );
        Assert.Equal(
            3,
            notes.Select(note => note.RecordedAt).Distinct().Count()
        );
        Assert.Equal(
            notes.Select(note => (note.Id, note.RecordedAt)),
            again.Select(note => (note.Id, note.RecordedAt))
        );
        Assert.Equal(
            new DateTimeOffset(2025, 11, 18, 17, 0, 0, TimeSpan.Zero),
            notes[0].RecordedAt
        );
    }

    [Fact]
    public void IdsAreStableAcrossRunsAndIdenticalRowsStayDistinct()
    {
        const string Rows =
            "2025-Nov-18,Hatch,P1,Navin,Completed,same\n2025-Nov-18,Hatch,P1,Navin,Completed,same\n";

        PlannedProject first = Assert.Single(Plan(Rows).Projects);
        PlannedProject second = Assert.Single(Plan(Rows).Projects);

        Assert.Equal(
            first.Notes.Select(note => note.Id),
            second.Notes.Select(note => note.Id)
        );
        Assert.Equal(2, first.Notes.Select(note => note.Id).Distinct().Count());
    }

    [Fact]
    public void RefusesASheetWithoutTheSixColumns()
    {
        Result<ProjectImportPlan> plan = ProjectSheetImport.Plan(
            "Date,Task\n2025-Nov-18,Hatch\n",
            new ProjectSheetImportOptions(_logbook)
        );

        Assert.True(plan.IsFailure);
        Assert.Equal(ErrorKind.Validation, plan.Error.Kind);
    }

    [Fact]
    public void ImportedNotesShowTheImportAuthor()
    {
        ProjectNote note = Assert.Single(
            Assert
                .Single(
                    Plan("2025-Nov-18,Hatch,P1,Navin,Completed,a\n").Projects
                )
                .Notes
        );

        Assert.Equal(
            "Import",
            LogbookRules.AuthorName(note, LogbookPeople.From([], _logbook))
        );
    }

    [Fact]
    public void ImportedIsAnAcceptedCategory()
    {
        Assert.Contains(
            LogbookOptions.ImportedCategory,
            LogbookOptions.DefaultCategories
        );
    }
}

public class ImportProjectsCommandFacts
{
    private const string Sheet =
        "Date,Task,Priority,Assigned,Status,Notes\n"
        + "2025-Nov-18,Hatch,P1,Navin,In progress,started\n"
        + "2025-Nov-24,Hatch,P1,Navin,Completed,done\n"
        + "2025-Nov-20,Faucet,P2,Shannon,Investigate,\n";

    private static readonly Guid _navinId = Guid.Parse(
        "11111111-1111-1111-1111-111111111111"
    );

    private static Fixture Create(params PortalPerson[] people) => new(people);

    [Fact]
    public async Task DryRunWritesNothingAndPrintsCounts()
    {
        Fixture fixture = Create();

        Result result = await fixture.RunAsync(
            Sheet,
            new ImportProjectsOptions("x.csv")
        );

        Assert.True(result.IsSuccess);
        Assert.Empty(
            await fixture.Store.ListProjectsAsync(
                Vessels.Nasha,
                CancellationToken.None
            )
        );
        Assert.Empty(fixture.Audit.Entries);
        string output = fixture.Console.OutWriter.ToString();
        Assert.Contains("  Projects  2", output, StringComparison.Ordinal);
        Assert.Contains("  Notes     3", output, StringComparison.Ordinal);
        Assert.Contains("  Complete  1", output, StringComparison.Ordinal);
        Assert.Contains("  Planned   1", output, StringComparison.Ordinal);
        Assert.Contains("No flagged rows.", output, StringComparison.Ordinal);
        Assert.Contains(
            "Dry run: nothing was written",
            output,
            StringComparison.Ordinal
        );
    }

    [Fact]
    public async Task ApplyWritesProjectsNotesAndOneAuditEntryEach()
    {
        Fixture fixture = Create();

        Result result = await fixture.RunAsync(
            Sheet,
            new ImportProjectsOptions("x.csv") { Apply = true }
        );

        Assert.True(result.IsSuccess);
        IReadOnlyList<Versioned<Project>> projects =
            await fixture.Store.ListProjectsAsync(
                Vessels.Nasha,
                CancellationToken.None
            );
        Assert.Equal(2, projects.Count);
        Assert.Equal(2, fixture.Audit.Entries.Count);
        Assert.All(fixture.Audit.Entries, entry =>
            Assert.Equal(ImportActor.Id, entry.Actor)
        );
        Project hatch = projects
            .Single(project => project.Value.Title == "Hatch")
            .Value;
        Result<IReadOnlyList<Versioned<ProjectNote>>> notes =
            await fixture.Store.ListNotesAsync(
                Vessels.Nasha,
                hatch.Id,
                CancellationToken.None
            );
        Assert.Equal(2, notes.Value.Count);
    }

    [Fact]
    public async Task ASecondApplyCreatesNothingMore()
    {
        Fixture fixture = Create();
        ImportProjectsOptions options = new("x.csv") { Apply = true };
        await fixture.RunAsync(Sheet, options);

        Result again = await fixture.RunAsync(Sheet, options);

        Assert.True(again.IsSuccess);
        Assert.Equal(
            2,
            (
                await fixture.Store.ListProjectsAsync(
                    Vessels.Nasha,
                    CancellationToken.None
                )
            ).Count
        );
        Assert.Equal(2, fixture.Audit.Entries.Count);
        Assert.Contains(
            "0 projects created, 2 already there, 0 notes created",
            fixture.Console.OutWriter.ToString(),
            StringComparison.Ordinal
        );
    }

    [Fact]
    public async Task FlaggedRowsBlockApplyUnlessSkipFlaggedIsGiven()
    {
        const string Flagged = Sheet + "2025-Nov-25,Odd,P1,Navin,Maybe,x\n";
        Fixture fixture = Create();

        Result blocked = await fixture.RunAsync(
            Flagged,
            new ImportProjectsOptions("x.csv") { Apply = true }
        );

        Assert.True(blocked.IsFailure);
        Assert.Empty(
            await fixture.Store.ListProjectsAsync(
                Vessels.Nasha,
                CancellationToken.None
            )
        );
        Assert.Contains(
            "Row 4: Odd: Unknown status",
            fixture.Console.OutWriter.ToString(),
            StringComparison.Ordinal
        );

        Result skipped = await fixture.RunAsync(
            Flagged,
            new ImportProjectsOptions("x.csv")
            {
                Apply = true,
                SkipFlagged = true,
            }
        );

        Assert.True(skipped.IsSuccess);
        Assert.Equal(
            2,
            (
                await fixture.Store.ListProjectsAsync(
                    Vessels.Nasha,
                    CancellationToken.None
                )
            ).Count
        );
    }

    [Fact]
    public async Task ReportsAssigneeMatchNoMatchAndAmbiguous()
    {
        Fixture fixture = Create(
            new PortalPerson(_navinId.ToString(), "Navin Pai", ["owner"]),
            new PortalPerson(
                Guid.NewGuid().ToString(),
                "Shannon Lee",
                ["editor"]
            ),
            new PortalPerson(
                Guid.NewGuid().ToString(),
                "shannon Roe",
                ["editor"]
            )
        );

        await fixture.RunAsync(Sheet, new ImportProjectsOptions("x.csv"));

        string output = fixture.Console.OutWriter.ToString();
        Assert.Contains("Navin (matched)", output, StringComparison.Ordinal);
        Assert.Contains(
            "Shannon (ambiguous)",
            output,
            StringComparison.Ordinal
        );

        Fixture none = Create();
        await none.RunAsync(Sheet, new ImportProjectsOptions("x.csv"));
        Assert.Contains(
            "Navin (no match)",
            none.Console.OutWriter.ToString(),
            StringComparison.Ordinal
        );
    }

    // --assign-owners backfills assignedTo on imported projects and touches
    // nothing else.
    private static ImportProjectsOptions Backfill(bool apply = false) =>
        new("x.csv") { AssignOwners = true, Apply = apply };

    private async Task<Fixture> ImportedAsync(params PortalPerson[] people)
    {
        Fixture fixture = Create(people);
        await fixture.RunAsync(
            Sheet,
            new ImportProjectsOptions("x.csv") { Apply = true }
        );
        fixture.Console.OutWriter.GetStringBuilder().Clear();
        return fixture;
    }

    // The two import entries already there; only what a backfill adds counts.
    private const int ImportEntries = 2;

    private static IEnumerable<AuditEntry> Added(Fixture fixture) =>
        fixture.Audit.Entries.Skip(ImportEntries);

    private static async Task<Project> ProjectAsync(
        Fixture fixture,
        string title
    ) =>
        (
            await fixture.Store.ListProjectsAsync(
                Vessels.Nasha,
                CancellationToken.None
            )
        )
            .Single(project => project.Value.Title == title)
            .Value;

    [Fact]
    public async Task AssignOwnersDryRunCountsWhatWouldChangeAndWhyTheRestWouldNot()
    {
        Fixture fixture = await ImportedAsync(
            new PortalPerson(_navinId.ToString(), "Navin Pai", ["owner"]),
            new PortalPerson(
                Guid.NewGuid().ToString(),
                "Shannon Lee",
                ["editor"]
            ),
            new PortalPerson(
                Guid.NewGuid().ToString(),
                "shannon Roe",
                ["editor"]
            )
        );

        Result result = await fixture.RunAsync(Sheet, Backfill());

        Assert.True(result.IsSuccess);
        string output = fixture.Console.OutWriter.ToString();
        Assert.Contains("Would assign", output, StringComparison.Ordinal);
        Assert.Contains(
            "'Shannon' on 1 project(s): ambiguous",
            output,
            StringComparison.Ordinal
        );
        Assert.Contains(
            "Dry run: nothing was written",
            output,
            StringComparison.Ordinal
        );
        Assert.Null((await ProjectAsync(fixture, "Hatch")).AssignedTo);
        Assert.Empty(Added(fixture));
    }

    [Fact]
    public async Task AssignOwnersApplyMatchesByFirstNameAndAuditsOnlyTheChange()
    {
        Guid shannonId = Guid.NewGuid();
        Fixture fixture = await ImportedAsync(
            new PortalPerson(_navinId.ToString(), "Navin Pai", ["owner"]),
            new PortalPerson(shannonId.ToString(), "Shannon Lee", ["editor"])
        );
        IReadOnlyList<Versioned<Project>> before =
            await fixture.Store.ListProjectsAsync(
                Vessels.Nasha,
                CancellationToken.None
            );
        int notesBefore = (
            await fixture.Store.ListNotesAsync(
                Vessels.Nasha,
                (await ProjectAsync(fixture, "Hatch")).Id,
                CancellationToken.None
            )
        )
            .Value
            .Count;

        Result result = await fixture.RunAsync(Sheet, Backfill(apply: true));

        Assert.True(result.IsSuccess);
        Project hatch = await ProjectAsync(fixture, "Hatch");
        Project faucet = await ProjectAsync(fixture, "Faucet");
        Assert.Equal(_navinId.ToString(), hatch.AssignedTo);
        Assert.Equal(shannonId.ToString(), faucet.AssignedTo);
        Assert.Equal(
            before.Single(project => project.Value.Title == "Hatch").Value with
            {
                AssignedTo = hatch.AssignedTo,
            },
            hatch
        );
        Assert.Equal(
            notesBefore,
            (
                await fixture.Store.ListNotesAsync(
                    Vessels.Nasha,
                    hatch.Id,
                    CancellationToken.None
                )
            )
                .Value
                .Count
        );
        Assert.Equal(2, Added(fixture).Count());
        Assert.All(Added(fixture), entry =>
        {
            Assert.Equal(ImportActor.Id, entry.Actor);
            Assert.Equal(["assignedTo"], entry.ChangedFields);
        });
    }

    [Fact]
    public async Task AssignOwnersLeavesUnmatchedProjectsAndNeverOverwritesAnOwner()
    {
        Fixture fixture = await ImportedAsync(
            new PortalPerson(_navinId.ToString(), "Navin Pai", ["owner"])
        );
        Versioned<Project> hatch = (
            await fixture.Store.ListProjectsAsync(
                Vessels.Nasha,
                CancellationToken.None
            )
        ).Single(project => project.Value.Title == "Hatch");
        string handSet = Guid.NewGuid().ToString();
        await fixture.Store.ReplaceProjectAsync(
            hatch.Value with
            {
                AssignedTo = handSet,
            },
            hatch.ETag,
            CancellationToken.None
        );

        await fixture.RunAsync(Sheet, Backfill(apply: true));

        Assert.Equal(
            handSet,
            (await ProjectAsync(fixture, "Hatch")).AssignedTo
        );
        Assert.Null((await ProjectAsync(fixture, "Faucet")).AssignedTo);
        Assert.Empty(Added(fixture));
        Assert.Contains(
            "'Shannon' on 1 project(s): no match",
            fixture.Console.OutWriter.ToString(),
            StringComparison.Ordinal
        );
    }

    [Fact]
    public async Task AssignOwnersAppliedTwiceChangesNothingTheSecondTime()
    {
        Fixture fixture = await ImportedAsync(
            new PortalPerson(_navinId.ToString(), "Navin Pai", ["owner"])
        );
        await fixture.RunAsync(Sheet, Backfill(apply: true));
        string firstEtag = (
            await fixture.Store.ListProjectsAsync(
                Vessels.Nasha,
                CancellationToken.None
            )
        )
            .Single(project => project.Value.Title == "Hatch")
            .ETag;
        int entriesBefore = fixture.Audit.Entries.Count;

        Result again = await fixture.RunAsync(Sheet, Backfill(apply: true));

        Assert.True(again.IsSuccess);
        Assert.Equal(entriesBefore, fixture.Audit.Entries.Count);
        Assert.Equal(
            firstEtag,
            (
                await fixture.Store.ListProjectsAsync(
                    Vessels.Nasha,
                    CancellationToken.None
                )
            )
                .Single(project => project.Value.Title == "Hatch")
                .ETag
        );
    }

    [Fact]
    public async Task AssignOwnersCreatesNothingWhenTheProjectsWereNeverImported()
    {
        Fixture fixture = Create(
            new PortalPerson(_navinId.ToString(), "Navin Pai", ["owner"])
        );

        Result result = await fixture.RunAsync(Sheet, Backfill(apply: true));

        Assert.True(result.IsSuccess);
        Assert.Empty(
            await fixture.Store.ListProjectsAsync(
                Vessels.Nasha,
                CancellationToken.None
            )
        );
        Assert.Empty(fixture.Audit.Entries);
        Assert.Contains(
            "Not imported yet",
            fixture.Console.OutWriter.ToString(),
            StringComparison.Ordinal
        );
    }

    [Theory]
    [InlineData("navin.pai", "Navin (matched)")]
    [InlineData("Navin Pai", "Navin (matched)")]
    [InlineData("navin_pai", "Navin (matched)")]
    [InlineData("shannon-p", "Shannon (matched)")]
    [InlineData("navin+boat", "Navin (matched)")]
    public async Task MatchesTheSheetNameToTheFirstTokenOfTheDisplayName(
        string displayName,
        string expected
    )
    {
        Fixture fixture = Create(
            new PortalPerson(Guid.NewGuid().ToString(), displayName, ["owner"])
        );

        await fixture.RunAsync(Sheet, new ImportProjectsOptions("x.csv"));

        Assert.Contains(
            expected,
            fixture.Console.OutWriter.ToString(),
            StringComparison.Ordinal
        );
    }

    [Fact]
    public async Task TwoPeopleWithTheSameFirstNameAreAmbiguousAndAPrefixIsNotAMatch()
    {
        Fixture fixture = Create(
            new PortalPerson(Guid.NewGuid().ToString(), "navin.pai", ["owner"]),
            new PortalPerson(
                Guid.NewGuid().ToString(),
                "Navin Other",
                ["editor"]
            ),
            new PortalPerson(
                Guid.NewGuid().ToString(),
                "shannonette",
                ["editor"]
            )
        );

        await fixture.RunAsync(Sheet, new ImportProjectsOptions("x.csv"));

        string output = fixture.Console.OutWriter.ToString();
        Assert.Contains("Navin (ambiguous)", output, StringComparison.Ordinal);
        Assert.Contains("Shannon (no match)", output, StringComparison.Ordinal);
    }

    private static string ManyRows(int count) =>
        "Date,Task,Priority,Assigned,Status,Notes\n"
        + string.Concat(
            Enumerable
                .Range(1, count)
                .Select(index =>
                    $"2025-Nov-18,Task {index},P1,Navin,Completed,body {index}\n"
                )
        );

    [Fact]
    public async Task TheTableListsEveryProjectOnOneLineWithoutNotesOrIds()
    {
        Fixture fixture = Create();

        await fixture.RunAsync(ManyRows(8), new ImportProjectsOptions("x.csv"));

        string output = fixture.Console.OutWriter.ToString();
        Assert.Contains(
            "Created     Status      Priority  Notes  Name",
            output,
            StringComparison.Ordinal
        );
        Assert.Contains(
            "2025-11-18  Complete    High          1  Task 8",
            output,
            StringComparison.Ordinal
        );
        Assert.Contains(
            "8 projects, 8 notes",
            output,
            StringComparison.Ordinal
        );
        Assert.DoesNotContain("body 1", output, StringComparison.Ordinal);
        Assert.DoesNotContain("Showing", output, StringComparison.Ordinal);
        Assert.DoesNotContain(
            ProjectSheetImport.ProjectIdFor(Vessels.Nasha, "Task 1"),
            output,
            StringComparison.Ordinal
        );
    }

    [Fact]
    public async Task TheTableShowsTheBoatsCalendarDayAndTruncatesLongNames()
    {
        Fixture fixture = Create();
        fixture.Console.Width = 60;
        string longName = new('x', 80);

        await fixture.RunAsync(
            $"Date,Task,Priority,Assigned,Status,Notes\n2025-Nov-18,{longName},P1,Navin,Completed,b\n",
            new ImportProjectsOptions("x.csv")
        );

        string line = fixture
            .Console.OutWriter.ToString()
            .Split('\n')
            .Single(text =>
                text.StartsWith("2025-11-18", StringComparison.Ordinal)
            );
        Assert.True(line.TrimEnd('\r').Length <= 60, line);
        Assert.EndsWith("\u2026", line.TrimEnd('\r'), StringComparison.Ordinal);
    }

    [Fact]
    public async Task AllPrintsEachProjectsNotesWrappedToTheWidthWithTheSheetLinesFirst()
    {
        Fixture fixture = Create();
        fixture.Console.Width = 40;

        await fixture.RunAsync(
            "Date,Task,Priority,Assigned,Status,Notes\n2025-Nov-18,Hatch,P1,Navin,Completed,one two three four five six seven eight nine ten eleven twelve\n",
            new ImportProjectsOptions("x.csv") { All = true }
        );

        List<string> lines = fixture
            .Console.OutWriter.ToString()
            .Split('\n')
            .Select(text => text.TrimEnd('\r'))
            .ToList();
        int noteIdx = lines.IndexOf("    2025-11-18");
        Assert.True(noteIdx > 0);
        Assert.Equal("    Priority in the sheet: P1", lines[noteIdx + 1]);
        Assert.Equal("    Assigned in the sheet: Navin", lines[noteIdx + 2]);
        Assert.All(
            lines.Where(text =>
                text.StartsWith("    ", StringComparison.Ordinal)
            ),
            text => Assert.True(text.Length <= 40, text)
        );
        Assert.Contains("    one two three four five six seven", lines);
    }

    [Fact]
    public async Task IdsAppearOnlyWhenAsked()
    {
        Fixture fixture = Create();
        Fixture withIds = Create();
        string projectId = ProjectSheetImport.ProjectIdFor(
            Vessels.Nasha,
            "Task 1"
        );

        await fixture.RunAsync(
            ManyRows(1),
            new ImportProjectsOptions("x.csv") { All = true }
        );
        await withIds.RunAsync(
            ManyRows(1),
            new ImportProjectsOptions("x.csv") { All = true, Ids = true }
        );

        Assert.DoesNotContain(
            projectId,
            fixture.Console.OutWriter.ToString(),
            StringComparison.Ordinal
        );
        Assert.Contains(
            projectId,
            withIds.Console.OutWriter.ToString(),
            StringComparison.Ordinal
        );
        ProjectNote note = Assert.Single(
            Assert
                .Single(
                    ProjectSheetImport
                        .Plan(
                            ManyRows(1),
                            new ProjectSheetImportOptions(new LogbookOptions())
                        )
                        .Value.Projects
                )
                .Notes
        );
        Assert.Contains(
            note.Id,
            withIds.Console.OutWriter.ToString(),
            StringComparison.Ordinal
        );
    }

    [Fact]
    public async Task FlaggedRowsHaveTheirOwnBlockWithRowTaskAndReason()
    {
        Fixture fixture = Create();

        await fixture.RunAsync(
            Sheet + "2025-Nov-25,Odd,P9,Navin,Completed,x\n",
            new ImportProjectsOptions("x.csv")
        );

        string output = fixture.Console.OutWriter.ToString();
        Assert.Contains(
            "Flagged rows\n",
            output.Replace("\r", string.Empty, StringComparison.Ordinal),
            StringComparison.Ordinal
        );
        Assert.Contains(
            "Row 4: Odd: Unknown priority 'P9'",
            output,
            StringComparison.Ordinal
        );
        Assert.DoesNotContain(
            "No flagged rows.",
            output,
            StringComparison.Ordinal
        );
    }

    [Fact]
    public async Task AMissingFileNamesTheExpandedPath()
    {
        Fixture fixture = Create();

        Result result = await fixture.Command.RunAsync(
            new ImportProjectsOptions("/nasha-test/$NASHA_NOT_SET/none.csv"),
            CancellationToken.None
        );

        Assert.Equal(ErrorKind.NotFound, result.Error?.Kind);
        Assert.Contains(
            "File not found: /nasha-test/$NASHA_NOT_SET/none.csv",
            result.Error!.Message,
            StringComparison.Ordinal
        );
    }

    [Fact]
    public async Task ASlowPeopleListTimesOutWithAPlainMessageAfterAProgressLine()
    {
        Fixture fixture = new([], new HangingPeople());

        Result result = await fixture.RunAsync(
            Sheet,
            new ImportProjectsOptions("x.csv")
            {
                AzureTimeout = TimeSpan.FromMilliseconds(50),
            }
        );

        Assert.True(result.IsFailure);
        Assert.Contains(
            "Timed out",
            result.Error.Message,
            StringComparison.Ordinal
        );
        Assert.Contains(
            "role assignments",
            result.Error.Message,
            StringComparison.Ordinal
        );
        Assert.Contains(
            "Reading the people list...",
            fixture.Console.OutWriter.ToString(),
            StringComparison.Ordinal
        );
        Assert.Empty(
            await fixture.Store.ListProjectsAsync(
                Vessels.Nasha,
                CancellationToken.None
            )
        );
    }

    private sealed class HangingPeople : IPeopleDirectory
    {
        public async Task<IReadOnlyList<PortalPerson>> ListAsync(
            CancellationToken cancellationToken
        )
        {
            await Task.Delay(Timeout.Infinite, cancellationToken);
            return [];
        }
    }

    private sealed class Fixture
    {
        public Fixture(
            PortalPerson[] people,
            IPeopleDirectory? slowDirectory = null
        )
        {
            InMemoryPeopleStore directory = new(TimeProvider.System);
            foreach (PortalPerson person in people)
            {
                directory
                    .RecordAsync(
                        new PersonSignIn(
                            person.ObjectId,
                            person.DisplayName,
                            null,
                            person.Roles
                        ),
                        CancellationToken.None
                    )
                    .GetAwaiter()
                    .GetResult();
            }

            Command = new ImportProjectsCommand(
                Store,
                Audit,
                slowDirectory ?? directory,
                new TestOptionsMonitor<LogbookOptions>(new LogbookOptions()),
                new SettingsReader(
                    new InMemorySettingsStore(),
                    TimeProvider.System
                ),
                Console,
                TimeProvider.System
            );
        }

        public InMemoryLogbookStore Store { get; } = new();

        public InMemoryAuditLog Audit { get; } = new();

        public FakeConsole Console { get; } = new(isInputInteractive: false);

        public ImportProjectsCommand Command { get; }

        public Task<Result> RunAsync(
            string csv,
            ImportProjectsOptions options
        ) => Command.RunTextAsync(csv, options, CancellationToken.None);
    }
}
