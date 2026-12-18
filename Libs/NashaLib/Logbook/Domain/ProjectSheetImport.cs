/*
 * Module Name
 *
 *      ProjectSheetImport.cs
 *
 * Reference
 *
 *      docs/architecture/common/time-and-dates.md section 1
 *
 * Abstract
 *
 *      The one-off import of the old projects spreadsheet (Date, Task,
 *      Priority, Assigned, Status, Notes): one project per distinct task, one
 *      note per row. Pure: text in, a plan and the flagged rows out; the verb
 *      does the writing. The mapping table is in
 *      docs/guides/import-projects.md.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using CsvHelper;
using CsvHelper.Configuration;
using NashaLib.Common;

namespace NashaLib.Logbook;

public sealed class ProjectSheetImportOptions(LogbookOptions logbook)
{
    public LogbookOptions Logbook { get; } =
        logbook ?? throw new ArgumentNullException(nameof(logbook));

    public string VesselId { get; set; } = Vessels.Nasha;
}

// RowNumber counts data rows from 1 (the header is not a row); 0 means the
// whole project.
public sealed record ImportFlag(
    int RowNumber,
    string Message,
    string Task = ""
);

public sealed record PlannedProject(
    Project Project,
    IReadOnlyList<ProjectNote> Notes,
    string SheetAssignee,
    int FirstRowNumber
);

public sealed record ProjectImportPlan(
    IReadOnlyList<PlannedProject> Projects,
    IReadOnlyList<ImportFlag> Flags,
    int RowCount
)
{
    public int NoteCount => Projects.Sum(planned => planned.Notes.Count);
}

public static partial class ProjectSheetImport
{
    public const string AssignedLinePrefix = "Assigned in the sheet: ";

    public const string PriorityLinePrefix = "Priority in the sheet: ";

    public const string StatusLinePrefix = "Status: ";

    private const string IdPrefix = "svnasha.import.projects.v1:";

    private const string DateFormat = "yyyy-MMM-dd";

    private static readonly string[] _columns =
    [
        "Date",
        "Task",
        "Priority",
        "Assigned",
        "Status",
        "Notes",
    ];

    // Sheet status (any case) to the project status and, for the blocked ones,
    // the reason shown on the project.
    private static readonly Dictionary<
        string,
        (ProjectStatus Status, string? Reason)
    > _statuses = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Completed"] = (ProjectStatus.Complete, null),
        ["In progress"] = (ProjectStatus.Active, null),
        ["Scheduled"] = (ProjectStatus.Planned, null),
        ["Investigate"] = (ProjectStatus.Planned, null),
        ["Parts Ordered"] = (ProjectStatus.Blocked, "Parts ordered"),
        ["Parts Available"] = (ProjectStatus.Blocked, "Parts available"),
        ["Looking for Parts"] = (ProjectStatus.Blocked, "Looking for parts"),
    };

    private static readonly Dictionary<string, ProjectPriority> _priorities =
        new(StringComparer.OrdinalIgnoreCase)
        {
            ["P0"] = ProjectPriority.High,
            ["P1"] = ProjectPriority.High,
            ["P2"] = ProjectPriority.Normal,
            ["P3"] = ProjectPriority.Normal,
            ["P4"] = ProjectPriority.Low,
        };

    // Failure only when the text isn't a sheet with the six columns; bad rows
    // are flags in the plan.
    public static Result<ProjectImportPlan> Plan(
        string csvText,
        ProjectSheetImportOptions options
    )
    {
        ArgumentNullException.ThrowIfNull(csvText);
        ArgumentNullException.ThrowIfNull(options);

        TimeZoneInfo zone = TimeZoneInfo.FindSystemTimeZoneById(
            options.Logbook.BoatTimeZone
        );
        Result<ReadSheet> read = ReadRows(csvText, zone);
        if (read.IsFailure)
        {
            return read.Error;
        }

        List<ImportFlag> flags = new(read.Value.Flags);
        List<PlannedProject> projects = new();
        IOrderedEnumerable<IGrouping<string, SheetRow>> groups = read
            .Value.Rows.Where(row =>
                !read.Value.SkippedTasks.Contains(NormalizeTask(row.Task))
            )
            .GroupBy(
                row => NormalizeTask(row.Task),
                StringComparer.OrdinalIgnoreCase
            )
            .OrderBy(group => group.Min(row => row.RowNumber));
        foreach (IGrouping<string, SheetRow>? group in groups)
        {
            // Date, then file order: a later row in the file wins a tie.
            List<SheetRow> rows = group
                .OrderBy(row => row.RecordedAt)
                .ThenBy(row => row.RowNumber)
                .ToList();
            PlannedProject? planned = PlanProject(
                group.Key,
                rows,
                options,
                flags
            );
            if (planned is not null)
            {
                projects.Add(planned);
            }
        }

        return new ProjectImportPlan(
            projects,
            [.. flags.OrderBy(flag => flag.RowNumber)],
            read.Value.RowCount
        );
    }

    // The project's id: the same task name always gives the same id, whatever
    // its case or spacing.
    public static string ProjectIdFor(string vesselId, string task) =>
        HashedId(
            $"project:{vesselId}:{NormalizeTask(task).ToUpperInvariant()}"
        );

    private static PlannedProject? PlanProject(
        string task,
        List<SheetRow> rows,
        ProjectSheetImportOptions options,
        List<ImportFlag> flags
    )
    {
        bool flagged = false;
        foreach (SheetRow row in rows)
        {
            if (!_statuses.ContainsKey(row.Status))
            {
                flags.Add(
                    new ImportFlag(
                        row.RowNumber,
                        $"Unknown status '{Clip(row.Status)}'; the project is skipped.",
                        row.Task
                    )
                );
                flagged = true;
            }

            if (!_priorities.ContainsKey(row.Priority))
            {
                flags.Add(
                    new ImportFlag(
                        row.RowNumber,
                        $"Unknown priority '{Clip(row.Priority)}'; the project is skipped.",
                        row.Task
                    )
                );
                flagged = true;
            }
        }

        if (flagged)
        {
            return null;
        }

        SheetRow first = rows[0];
        SheetRow latest = rows[^1];
        (ProjectStatus status, string? reason) = _statuses[latest.Status];
        string vesselId = options.VesselId;
        string projectId = ProjectIdFor(vesselId, task);
        Project project = new(
            projectId,
            vesselId,
            rows.Select(row => row.Task).First(),
            null,
            LogbookOptions.ImportedCategory,
            _priorities[latest.Priority],
            status,
            reason,
            null,
            null,
            null,
            null,
            new AuditStamp(
                ImportActor.Id,
                first.RecordedAt,
                ImportActor.Id,
                latest.RecordedAt
            )
        );

        List<ProjectNote> notes = new();
        Dictionary<string, int> seen = new(StringComparer.Ordinal);
        foreach (SheetRow row in rows)
        {
            // Identical rows (same date, status and text) are told apart by
            // their count, so a re-run gives the same ids.
            string content =
                $"{projectId}:{row.DateText}:{row.Status}:{row.Notes}";
            int occurrence = seen.GetValueOrDefault(content);
            seen[content] = occurrence + 1;
            string text = NoteText(
                row,
                isFirst: ReferenceEquals(row, first),
                latest.Assigned
            );

            // One second per earlier row on the same date keeps file order when
            // notes list by time.
            int sameDay = notes.Count(earlier =>
                earlier.RecordedAt.Date == row.RecordedAt.Date
            );
            DateTimeOffset recordedAt = row.RecordedAt.AddSeconds(sameDay);
            notes.Add(
                new ProjectNote(
                    HashedId($"note:{content}:{occurrence}"),
                    vesselId,
                    projectId,
                    text,
                    recordedAt,
                    [],
                    Role.Editor,
                    new AuditStamp(
                        ImportActor.Id,
                        recordedAt,
                        ImportActor.Id,
                        recordedAt
                    )
                )
            );
        }

        List<string> problems = Validate(project, notes, options.Logbook);
        if (problems.Count > 0)
        {
            flags.AddRange(
                problems.Select(problem => new ImportFlag(
                    first.RowNumber,
                    problem,
                    first.Task
                ))
            );
            return null;
        }

        return new PlannedProject(
            project,
            notes,
            latest.Assigned,
            first.RowNumber
        );
    }

    // The first note keeps what the sheet knew and the project can't hold: its
    // priority level and who it was assigned to.
    private static string NoteText(SheetRow row, bool isFirst, string assigned)
    {
        string body = string.IsNullOrWhiteSpace(row.Notes)
            ? StatusLinePrefix + row.Status
            : row.Notes.Trim();
        if (!isFirst)
        {
            return body;
        }

        StringBuilder header = new StringBuilder(PriorityLinePrefix).Append(
            row.Priority.ToUpperInvariant()
        );
        if (!string.IsNullOrWhiteSpace(assigned))
        {
            header.Append('\n').Append(AssignedLinePrefix).Append(assigned);
        }

        return header.Append("\n\n").Append(body).ToString();
    }

    // The same rules the API applies; messages name fields, never text.
    private static List<string> Validate(
        Project project,
        List<ProjectNote> notes,
        LogbookOptions logbook
    )
    {
        List<string> problems = new();
        AddProblems(
            problems,
            LogbookRules.ValidateProject(project, logbook),
            "project"
        );
        for (int noteIdx = 0; noteIdx < notes.Count; noteIdx++)
        {
            AddProblems(
                problems,
                LogbookRules.ValidateNote(notes[noteIdx]),
                $"note {noteIdx + 1}"
            );
        }

        if (notes.Count > LogbookLimits.MaxNotesPerProject)
        {
            problems.Add(
                $"project has {notes.Count} notes; at most {LogbookLimits.MaxNotesPerProject} are allowed"
            );
        }

        return problems;
    }

    private static void AddProblems(
        List<string> problems,
        Result result,
        string what
    )
    {
        if (result.IsFailure)
        {
            IEnumerable<string> fields = result.Error.FieldErrors?.Keys ?? [];
            problems.Add(
                $"{what} is invalid ({string.Join(", ", fields)}); the project is skipped."
            );
        }
    }

    private sealed record ReadSheet(
        List<SheetRow> Rows,
        List<ImportFlag> Flags,
        HashSet<string> SkippedTasks,
        int RowCount
    );

    private static Result<ReadSheet> ReadRows(string csvText, TimeZoneInfo zone)
    {
        CsvConfiguration config = new(CultureInfo.InvariantCulture)
        {
            HasHeaderRecord = true,
            PrepareHeaderForMatch = args => args.Header.Trim(),
            MissingFieldFound = null,
            BadDataFound = null,
        };

        // A byte order mark that survived decoding would stick to the first
        // header.
        using StringReader reader = new(csvText.TrimStart('\uFEFF'));
        using CsvReader csv = new(reader, config);
        List<SheetRow> rows = new();
        List<ImportFlag> flags = new();
        HashSet<string> skipped = new(StringComparer.OrdinalIgnoreCase);
        int rowCount = 0;
        try
        {
            if (
                !csv.Read()
                || !csv.ReadHeader()
                || _columns.Any(column =>
                    !(csv.HeaderRecord ?? []).Contains(column)
                )
            )
            {
                return Error.Validation(
                    $"The sheet needs the columns {string.Join(", ", _columns)}."
                );
            }

            while (csv.Read())
            {
                rowCount++;
                string task = NormalizeTask(
                    csv.GetField("Task") ?? string.Empty
                );
                string dateText = (csv.GetField("Date") ?? string.Empty).Trim();
                if (task.Length == 0)
                {
                    flags.Add(
                        new ImportFlag(
                            rowCount,
                            "The row has no task name; it is skipped."
                        )
                    );
                }
                else if (
                    !TryBoatNoon(dateText, zone, out DateTimeOffset recordedAt)
                )
                {
                    flags.Add(
                        new ImportFlag(
                            rowCount,
                            $"The date '{Clip(dateText)}' is not {DateFormat}; the row's project is skipped.",
                            task
                        )
                    );
                    // The project's history would have a hole in it, so the
                    // whole project is left out.
                    skipped.Add(NormalizeTask(task));
                }
                else
                {
                    rows.Add(
                        new SheetRow(
                            rowCount,
                            task,
                            dateText,
                            recordedAt,
                            (csv.GetField("Assigned") ?? string.Empty).Trim(),
                            (csv.GetField("Priority") ?? string.Empty).Trim(),
                            (csv.GetField("Status") ?? string.Empty).Trim(),
                            csv.GetField("Notes") ?? string.Empty
                        )
                    );
                }
            }
        }
        catch (CsvHelperException exception)
        {
            return Error.Validation(
                $"The sheet could not be read as CSV: {exception.GetType().Name}."
            );
        }

        return new ReadSheet(rows, flags, skipped, rowCount);
    }

    // A sheet date is a calendar day; it becomes noon on the boat, so no zone
    // moves it to another day.
    private static bool TryBoatNoon(
        string text,
        TimeZoneInfo zone,
        out DateTimeOffset utc
    )
    {
        utc = default;
        if (
            !DateTime.TryParseExact(
                text,
                DateFormat,
                CultureInfo.InvariantCulture,
                DateTimeStyles.None,
                out DateTime day
            )
        )
        {
            return false;
        }

        DateTime noon = DateTime.SpecifyKind(
            day.Date.AddHours(12),
            DateTimeKind.Unspecified
        );
        utc = new DateTimeOffset(
            TimeZoneInfo.ConvertTimeToUtc(noon, zone),
            TimeSpan.Zero
        );
        return true;
    }

    // The display name, grouping key and id input: runs of whitespace
    // (newlines, tabs) become one space. Never change after the first --apply.
    private static string NormalizeTask(string task) =>
        WhitespaceRun().Replace(task, " ").Trim();

    [GeneratedRegex(@"\s+")]
    private static partial Regex WhitespaceRun();

    private static string HashedId(string source) =>
        new Guid(
            SHA256
                .HashData(Encoding.UTF8.GetBytes(IdPrefix + source))
                .AsSpan(0, 16)
        ).ToString("N");

    // Flag text echoes a sheet value, so keep it short.
    private static string Clip(string text) =>
        text.Length <= 30 ? text : text[..30] + "...";

    private sealed record SheetRow(
        int RowNumber,
        string Task,
        string DateText,
        DateTimeOffset RecordedAt,
        string Assigned,
        string Priority,
        string Status,
        string Notes
    );
}
