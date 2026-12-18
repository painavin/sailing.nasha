/*
 * Module Name
 *
 *      ImportProjectsCommand.cs
 *
 * Reference
 *
 *      docs/architecture/people/people.md section 1
 *      docs/architecture/common/security.md section 1
 *      docs/architecture/common/time-and-dates.md section 1
 *
 * Abstract
 *
 *      "NashaApp import projects <file.csv>": the one-off import of the old
 *      projects sheet. A dry run unless --apply; writes through ILogbookStore
 *      and IAuditLog like the API, and is safe to run twice (ids come from the
 *      task and row).
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.CommandLine;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Options;
using NashaLib.Common;
using NashaLib.People;
using NashaLib.Settings;

namespace NashaLib.Logbook;

public sealed class ImportProjectsOptions(string file)
{
    public string File { get; } =
        file ?? throw new ArgumentNullException(nameof(file));

    public bool Apply { get; set; }

    public bool SkipFlagged { get; set; }

    // Instead of importing, set assignedTo on projects already imported that
    // have none; creates nothing else.
    public bool AssignOwners { get; set; }

    // Also print each project's notes under its table line.
    public bool All { get; set; }

    // Also print project and note ids.
    public bool Ids { get; set; }

    // Longest wait for the people list.
    public TimeSpan AzureTimeout { get; set; } = TimeSpan.FromSeconds(30);

    public string VesselId { get; set; } = Vessels.Nasha;
}

public sealed class ImportProjectsCommand(
    ILogbookStore store,
    IAuditLog auditLog,
    IPeopleDirectory people,
    IOptionsMonitor<LogbookOptions> logbookOptions,
    ISettingsReader settings,
    INashaConsole console,
    TimeProvider timeProvider
)
{
    public const string Name = "import";

    public const string VerbName = "projects";

    private const int MinWidth = 40;

    private const int MinNameWidth = 10;

    private const int MaxFlagTaskWidth = 40;

    // Project ids are 32 hex digits.
    private const int IdWidth = 32;

    // Created, status, priority and notes columns with their gaps.
    private const int FixedColumnsWidth = 10 + 2 + 10 + 2 + 8 + 2 + 5 + 2;

    private const string NoteIndent = "    ";

    public static Command Build(NashaCli cli)
    {
        ArgumentNullException.ThrowIfNull(cli);

        Argument<string> file = new("file")
        {
            Description =
                "The projects sheet as CSV (Date, Task, Priority, Assigned, Status, Notes).",
        };
        Option<bool> apply = new("--apply")
        {
            Description =
                "Write to the logbook. Without it nothing is written.",
        };
        Option<bool> skipFlagged = new("--skip-flagged")
        {
            Description =
                "With --apply, leave out flagged projects instead of refusing.",
        };
        Option<bool> all = new("--all")
        {
            Description = "Print each project's notes under its line.",
        };
        Option<bool> ids = new("--ids")
        {
            Description = "Also print the project and note ids.",
        };
        Option<bool> assignOwners = new("--assign-owners")
        {
            Description =
                "Backfill: set the owner of projects already imported and still unassigned, from the sheet's Assigned column. Imports nothing else.",
        };
        Option<string> vessel = new("--vessel")
        {
            Description = "The vessel id.",
            DefaultValueFactory = _ => Vessels.Nasha,
        };

        Command verb = new(
            VerbName,
            "Import the old projects sheet: a project per task, a note per row (dry run unless --apply)."
        )
        {
            file,
            apply,
            skipFlagged,
            all,
            ids,
            assignOwners,
            vessel,
        };
        cli.SetVerbAction<ImportProjectsCommand>(
            verb,
            (command, parseResult, cancellationToken) =>
                command.RunAsync(
                    new ImportProjectsOptions(
                        parseResult.GetRequiredValue(file)
                    )
                    {
                        Apply = parseResult.GetValue(apply),
                        SkipFlagged = parseResult.GetValue(skipFlagged),
                        All = parseResult.GetValue(all),
                        Ids = parseResult.GetValue(ids),
                        AssignOwners = parseResult.GetValue(assignOwners),
                        VesselId = parseResult.GetValue(vessel)
                            ?? Vessels.Nasha,
                    },
                    cancellationToken
                ),
            writes: parseResult => parseResult.GetValue(apply)
        );

        Command group = new(Name, "One-off imports.") { verb };
        return group;
    }

    public async Task<Result> RunAsync(
        ImportProjectsOptions options,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(options);

        if (!Vessels.IsKnown(options.VesselId))
        {
            return Error.NotFound("There is no such vessel.");
        }

        string path = CliPaths.Expand(options.File);
        if (!File.Exists(path))
        {
            return Error.NotFound($"File not found: {path}");
        }

        string text = await File.ReadAllTextAsync(path, cancellationToken);
        return await RunTextAsync(text, options, cancellationToken);
    }

    // The file's text in, so tests need no files.
    public async Task<Result> RunTextAsync(
        string csvText,
        ImportProjectsOptions options,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(csvText);
        ArgumentNullException.ThrowIfNull(options);

        await settings.RefreshAsync(cancellationToken);
        Result<ProjectImportPlan> plan = ProjectSheetImport.Plan(
            csvText,
            new ProjectSheetImportOptions(logbookOptions.CurrentValue)
            {
                VesselId = options.VesselId,
            }
        );
        if (plan.IsFailure)
        {
            return plan.Error;
        }

        Result<IReadOnlyList<PortalPerson>> directory = await ReadPeopleAsync(
            options.AzureTimeout,
            cancellationToken
        );
        if (directory.IsFailure)
        {
            return directory.Error;
        }

        if (options.AssignOwners)
        {
            return await BackfillOwnersAsync(
                plan.Value,
                directory.Value,
                options,
                cancellationToken
            );
        }

        IReadOnlyDictionary<string, string> matches = MatchAssignees(
            plan.Value,
            directory.Value
        );
        await ReportAsync(plan.Value, matches, options);
        if (!options.Apply)
        {
            await console.Out.WriteLineAsync(
                "Dry run: nothing was written. Add --apply to write."
            );
            return Result.Success();
        }

        if (plan.Value.Flags.Count > 0 && !options.SkipFlagged)
        {
            return Error.Validation(
                "Flagged rows (listed above) block --apply; fix the sheet or pass --skip-flagged to leave those projects out."
            );
        }

        return await WriteAsync(plan.Value, cancellationToken);
    }

    private async Task<Result<IReadOnlyList<PortalPerson>>> ReadPeopleAsync(
        TimeSpan limit,
        CancellationToken cancellationToken
    )
    {
        await console.Out.WriteLineAsync("Reading the people list...");
        using CancellationTokenSource timeout =
            CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(limit);
        try
        {
            IReadOnlyList<PortalPerson> list = await people.ListAsync(
                timeout.Token
            );
            await console.Out.WriteLineAsync("Done.");
            return Result.Success(list);
        }
        catch (OperationCanceledException)
            when (!cancellationToken.IsCancellationRequested)
        {
            return Error.Forbidden(
                $"Timed out after {limit.TotalSeconds:0} seconds reading the people list from Cosmos. Check that you ran 'az login', "
                    + "your role assignments on the Cosmos account, and the Nasha__Storage__CosmosEndpoint setting."
            );
        }
    }

    private async Task<Result> WriteAsync(
        ProjectImportPlan plan,
        CancellationToken cancellationToken
    )
    {
        int projectsCreated = 0,
            notesCreated = 0,
            projectsExisting = 0;
        foreach (PlannedProject planned in plan.Projects)
        {
            Project project = planned.Project;
            Result<Versioned<Project>> found = await store.GetProjectAsync(
                project.VesselId,
                project.Id,
                cancellationToken
            );
            bool projectIsNew =
                found.IsFailure && found.Error.Kind == ErrorKind.NotFound;
            if (found.IsFailure && !projectIsNew)
            {
                return found.Error;
            }

            if (projectIsNew)
            {
                Result<Versioned<Project>> created =
                    await store.CreateProjectAsync(project, cancellationToken);
                if (created.IsFailure)
                {
                    return created.Error;
                }

                projectsCreated++;
            }
            else
            {
                projectsExisting++;
            }

            int newNotes = 0;
            foreach (ProjectNote note in planned.Notes)
            {
                Result<Versioned<ProjectNote>> existing =
                    await store.GetNoteAsync(
                        note.VesselId,
                        note.ProjectId,
                        note.Id,
                        cancellationToken
                    );
                if (existing.IsSuccess)
                {
                    continue;
                }

                if (existing.Error.Kind != ErrorKind.NotFound)
                {
                    return existing.Error;
                }

                Result<Versioned<ProjectNote>> createdNote =
                    await store.CreateNoteAsync(note, cancellationToken);
                if (createdNote.IsFailure)
                {
                    return createdNote.Error;
                }

                newNotes++;
            }

            notesCreated += newNotes;

            // One entry per project touched; a failed append throws and stops
            // the import.
            if (projectIsNew || newNotes > 0)
            {
                await auditLog.AppendAsync(
                    new AuditEntry(
                        timeProvider.GetUtcNow(),
                        ImportActor.Id,
                        project.VesselId,
                        projectIsNew
                            ? AuditActions.ProjectCreate
                            : AuditActions.ProjectUpdate,
                        "project",
                        project.Id,
                        projectIsNew
                            ?
                            [
                                "title",
                                "category",
                                "priority",
                                "status",
                                "blockedReason",
                                "notes",
                            ]
                            : ["notes"]
                    ),
                    cancellationToken
                );
            }
        }

        await console.Out.WriteLineAsync(
            $"Applied: {projectsCreated} projects created, {projectsExisting} already there, {notesCreated} notes created."
        );
        return Result.Success();
    }

    // The summary line's matcher, and the one --assign-owners uses: a sheet
    // name's first name against the recorded people's.
    private static IReadOnlyDictionary<string, string> MatchAssignees(
        ProjectImportPlan plan,
        IReadOnlyList<PortalPerson> directory
    )
    {
        Dictionary<string, string> outcomes = new(
            StringComparer.OrdinalIgnoreCase
        );
        foreach (
            string? name in plan
                .Projects.Select(planned => planned.SheetAssignee)
                .Where(name => name.Length > 0)
                .Distinct(StringComparer.OrdinalIgnoreCase)
        )
        {
            outcomes[name] = Match(name, directory).Outcome;
        }

        return outcomes;
    }

    private static (string Outcome, string? ObjectId) Match(
        string name,
        IReadOnlyList<PortalPerson> directory
    )
    {
        List<string> matching = directory
            .Where(person =>
                person.LeftAt is null
                && FirstName(person.DisplayName)
                    .Equals(FirstName(name), StringComparison.OrdinalIgnoreCase)
            )
            .Select(person => person.ObjectId)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        return matching.Count switch
        {
            1 => ("matched", matching[0]),
            0 => ("no match", null),
            _ => ("ambiguous", null),
        };
    }

    private sealed record OwnerChange(
        Versioned<Project> Stored,
        string ObjectId,
        string SheetName
    );

    // people section 1. Only existing, unassigned projects change, and only
    // assignedTo: a hand-set owner is never overwritten, so a rerun finds
    // nothing left to do. The stamp is left as it was, so the backfill doesn't
    // reorder "recently updated".
    private async Task<Result> BackfillOwnersAsync(
        ProjectImportPlan plan,
        IReadOnlyList<PortalPerson> directory,
        ImportProjectsOptions options,
        CancellationToken cancellationToken
    )
    {
        List<OwnerChange> changes = new();
        int alreadyAssigned = 0,
            notImported = 0,
            noSheetName = 0;
        Dictionary<string, (string Reason, int Count)> unmatched = new(
            StringComparer.OrdinalIgnoreCase
        );
        foreach (PlannedProject planned in plan.Projects)
        {
            Result<Versioned<Project>> found = await store.GetProjectAsync(
                planned.Project.VesselId,
                planned.Project.Id,
                cancellationToken
            );
            if (found.IsFailure)
            {
                if (found.Error.Kind != ErrorKind.NotFound)
                {
                    return found.Error;
                }

                notImported++;
                continue;
            }

            if (!string.IsNullOrEmpty(found.Value.Value.AssignedTo))
            {
                alreadyAssigned++;
                continue;
            }

            if (planned.SheetAssignee.Length == 0)
            {
                noSheetName++;
                continue;
            }

            (string? outcome, string? objectId) = Match(
                planned.SheetAssignee,
                directory
            );
            if (objectId is null)
            {
                unmatched[planned.SheetAssignee] = (
                    outcome,
                    unmatched.GetValueOrDefault(planned.SheetAssignee).Count + 1
                );
                continue;
            }

            changes.Add(
                new OwnerChange(found.Value, objectId, planned.SheetAssignee)
            );
        }

        TextWriter output = console.Out;
        await output.WriteLineAsync(
            options.Apply ? "Owner backfill" : "Dry run: owner backfill"
        );
        await WriteCountsAsync([
            (options.Apply ? "Assigned" : "Would assign", changes.Count),
            ("Already have an owner", alreadyAssigned),
            ("Not imported yet", notImported),
            ("No name in the sheet", noSheetName),
            ("Unmatched", unmatched.Values.Sum(entry => entry.Count)),
        ]);
        foreach (
            (string? name, (string? reason, int count)) in unmatched.OrderBy(
                pair => pair.Key,
                StringComparer.OrdinalIgnoreCase
            )
        )
        {
            await output.WriteLineAsync(
                $"  Unmatched: '{name}' on {count} project(s): {reason} by first name among the recorded people."
            );
        }

        if (!options.Apply)
        {
            await output.WriteLineAsync(
                "Dry run: nothing was written. Add --apply to write."
            );
            return Result.Success();
        }

        foreach (OwnerChange change in changes)
        {
            Project updated = change.Stored.Value with
            {
                AssignedTo = change.ObjectId,
            };
            Result<Versioned<Project>> replaced =
                await store.ReplaceProjectAsync(
                    updated,
                    change.Stored.ETag,
                    cancellationToken
                );
            if (replaced.IsFailure)
            {
                return replaced.Error;
            }

            // One entry per project changed; a failed append throws and stops
            // the backfill.
            await auditLog.AppendAsync(
                new AuditEntry(
                    timeProvider.GetUtcNow(),
                    ImportActor.Id,
                    updated.VesselId,
                    AuditActions.ProjectUpdate,
                    "project",
                    updated.Id,
                    ["assignedTo"]
                ),
                cancellationToken
            );
        }

        await output.WriteLineAsync($"Applied: {changes.Count} owners set.");
        return Result.Success();
    }

    // A display name is a name claim ("Navin Pai") or an email's local part
    // ("navin.pai", PersonNames), so split on all of these.
    private static readonly char[] _nameSeparators = [' ', '.', '_', '-', '+'];

    private static string FirstName(string? displayName) =>
        (displayName ?? string.Empty)
            .Split(_nameSeparators, StringSplitOptions.RemoveEmptyEntries)
            .FirstOrDefault()
        ?? string.Empty;

    private async Task ReportAsync(
        ProjectImportPlan plan,
        IReadOnlyDictionary<string, string> assignees,
        ImportProjectsOptions options
    )
    {
        TextWriter output = console.Out;
        int width = Math.Max(console.Width, MinWidth);
        TimeZoneInfo zone = TimeZoneInfo.FindSystemTimeZoneById(
            logbookOptions.CurrentValue.BoatTimeZone
        );
        IReadOnlyList<PlannedProject> projects = plan.Projects;

        await output.WriteLineAsync(
            options.Apply ? "Import summary" : "Dry run summary"
        );
        await WriteCountsAsync([
            ("Rows", plan.RowCount),
            ("Projects", projects.Count),
            ("Notes", plan.NoteCount),
            ("Flagged", plan.Flags.Count),
        ]);
        await output.WriteLineAsync(string.Empty);
        await output.WriteLineAsync("By status");
        await WriteCountsAsync(
            Counts(
                projects.Select(planned => planned.Project.Status.ToString())
            )
        );
        await output.WriteLineAsync(string.Empty);
        await output.WriteLineAsync("By priority");
        await WriteCountsAsync(
            Counts(
                projects.Select(planned => planned.Project.Priority.ToString())
            )
        );
        await output.WriteLineAsync(string.Empty);
        await output.WriteLineAsync(
            "Assigned in the sheet: "
                + (
                    assignees.Count == 0
                        ? "none"
                        : string.Join(
                            ", ",
                            assignees.Select(pair =>
                                $"{pair.Key} ({pair.Value})"
                            )
                        )
                )
        );
        await output.WriteLineAsync(string.Empty);

        int idColumn = options.Ids ? IdWidth + 2 : 0;
        int nameWidth = Math.Max(
            MinNameWidth,
            width - FixedColumnsWidth - idColumn
        );
        await output.WriteLineAsync(
            $"{"Created", -10}  {"Status", -10}  {"Priority", -8}  {"Notes", 5}  "
                + (options.Ids ? $"{"Id", -IdWidth}  " : string.Empty)
                + "Name"
        );
        foreach (PlannedProject planned in projects)
        {
            Project project = planned.Project;
            await output.WriteLineAsync(
                $"{Day(project.Stamp.CreatedAt, zone)}  {project.Status, -10}  {project.Priority, -8}  {planned.Notes.Count, 5}  "
                    + (options.Ids ? $"{project.Id, -IdWidth}  " : string.Empty)
                    + Truncate(project.Title, nameWidth)
            );
            if (!options.All)
            {
                continue;
            }

            foreach (ProjectNote note in planned.Notes)
            {
                await output.WriteLineAsync(
                    $"{NoteIndent}{Day(note.RecordedAt, zone)}"
                        + (options.Ids ? $"  {note.Id}" : string.Empty)
                );
                foreach (
                    string line in Wrap(
                        note.Text,
                        Math.Max(width - NoteIndent.Length, MinNameWidth)
                    )
                )
                {
                    await output.WriteLineAsync(
                        line.Length == 0 ? string.Empty : NoteIndent + line
                    );
                }
            }

            await output.WriteLineAsync(string.Empty);
        }

        await output.WriteLineAsync(
            $"{projects.Count} projects, {plan.NoteCount} notes"
        );
        await output.WriteLineAsync(string.Empty);
        await output.WriteLineAsync("Flagged rows");
        if (plan.Flags.Count == 0)
        {
            await output.WriteLineAsync("No flagged rows.");
        }

        foreach (ImportFlag flag in plan.Flags)
        {
            string task =
                flag.Task.Length == 0
                    ? "(no task)"
                    : Truncate(flag.Task, MaxFlagTaskWidth);
            await output.WriteLineAsync(
                $"Row {flag.RowNumber}: {task}: {flag.Message}"
            );
        }

        await output.WriteLineAsync(string.Empty);
    }

    private async Task WriteCountsAsync(
        IReadOnlyList<(string Label, int Count)> counts
    )
    {
        int labelWidth =
            counts.Count == 0 ? 0 : counts.Max(count => count.Label.Length);
        int countWidth =
            counts.Count == 0
                ? 0
                : counts.Max(count =>
                    count.Count.ToString(CultureInfo.InvariantCulture).Length
                );
        foreach ((string? label, int count) in counts)
        {
            await console.Out.WriteLineAsync(
                $"  {label.PadRight(labelWidth)}  {count.ToString(CultureInfo.InvariantCulture).PadLeft(countWidth)}"
            );
        }
    }

    // The boat's calendar day, as the site shows it.
    private static string Day(DateTimeOffset instant, TimeZoneInfo zone) =>
        TimeZoneInfo
            .ConvertTime(instant, zone)
            .ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static string Truncate(string text, int width) =>
        text.Length <= width ? text : text[..(width - 1)] + "\u2026";

    // Word wrap that keeps the text's own line breaks and blank lines; a word
    // longer than a line is cut.
    public static IEnumerable<string> Wrap(string text, int width)
    {
        foreach (
            string paragraph in text.Replace(
                    "\r",
                    string.Empty,
                    StringComparison.Ordinal
                )
                .Split('\n')
        )
        {
            StringBuilder line = new();
            foreach (
                string word in paragraph.Split(
                    ' ',
                    StringSplitOptions.RemoveEmptyEntries
                )
            )
            {
                string rest = word;
                while (rest.Length > width)
                {
                    if (line.Length > 0)
                    {
                        yield return line.ToString();
                        line.Clear();
                    }

                    yield return rest[..width];
                    rest = rest[width..];
                }

                if (line.Length > 0 && line.Length + 1 + rest.Length > width)
                {
                    yield return line.ToString();
                    line.Clear();
                }

                line.Append(line.Length > 0 ? " " : string.Empty).Append(rest);
            }

            yield return line.ToString();
        }
    }

    private static List<(string Label, int Count)> Counts(
        IEnumerable<string> values
    ) =>
        [
            .. values
                .GroupBy(value => value)
                .OrderBy(group => group.Key, StringComparer.Ordinal)
                .Select(group => (group.Key, group.Count())),
        ];
}
