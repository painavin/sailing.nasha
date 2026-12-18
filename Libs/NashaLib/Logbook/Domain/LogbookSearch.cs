/*
 * Module Name
 *
 *      LogbookSearch.cs
 *
 * Reference
 *
 *      docs/architecture/logbook/logbook.md section 7
 *
 * Abstract
 *
 *      Search over projects, their tasks and their notes: the query rules and
 *      the match rule, with no I/O. Every word must appear somewhere in the
 *      project's combined text; Money fields are never read.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Serialization;
using NashaLib.Common;
using NashaLib.Settings;

namespace NashaLib.Logbook;

// Where a word was found. The ship's log (docs/features.md#ships-log) has no
// stored type yet; its source is one more value here and one more chunk in
// TextOf.
[JsonConverter(typeof(JsonStringEnumConverter<LogbookSearchSource>))]
public enum LogbookSearchSource
{
    Project = 0,
    Task = 1,
    Note = 2,
}

// What search reads of a note: its text, its attachments (for the link titles
// and the counts) and its cost (for the tally only, never matched).
public sealed record SearchNote(
    string Text,
    IReadOnlyList<NoteAttachment> Attachments,
    decimal? Cost
);

// A project with its tasks and notes: what the match rule reads.
public sealed record SearchableProject(
    Project Project,
    IReadOnlyList<ProjectTask> Tasks,
    IReadOnlyList<SearchNote> Notes
);

public sealed record LogbookSearchHit(
    string ProjectId,
    IReadOnlyList<LogbookSearchSource> MatchedIn
);

public static class LogbookSearch
{
    [FixedLimit(
        FixedLimitArea.Requests,
        "Longest logbook search text",
        "characters"
    )]
    public const int MaxQueryLength = 100;

    [FixedLimit(
        FixedLimitArea.Requests,
        "Most words in one logbook search",
        "words"
    )]
    public const int MaxWords = 8;

    // A sanity ceiling: the answer says `truncated` when more projects match.
    [FixedLimit(
        FixedLimitArea.Requests,
        "Most projects one logbook search returns",
        "projects"
    )]
    public const int MaxResults = 500;

    // Trimmed, lowercased and split on whitespace. Nothing of the text goes
    // into an error.
    public static Result<IReadOnlyList<string>> ParseWords(string? query)
    {
        string trimmed = query?.Trim() ?? string.Empty;
        if (trimmed.Length == 0)
        {
            return Error.Validation("q", "Type something to search for.");
        }

        if (trimmed.Length > MaxQueryLength)
        {
            return Error.Validation(
                "q",
                $"Search for at most {MaxQueryLength} characters."
            );
        }

        string[] words = trimmed
            .ToLowerInvariant()
            .Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        return words.Length > MaxWords
            ? Error.Validation("q", $"Search for at most {MaxWords} words.")
            : Result.Success<IReadOnlyList<string>>([
                .. words.Distinct(StringComparer.Ordinal),
            ]);
    }

    // Projects whose combined text holds every word (a word may be in a
    // different part), latest update first, the id breaking ties.
    public static IReadOnlyList<LogbookSearchHit> Match(
        IEnumerable<SearchableProject> projects,
        IReadOnlyList<string> words
    )
    {
        ArgumentNullException.ThrowIfNull(projects);
        ArgumentNullException.ThrowIfNull(words);

        List<(Project Project, LogbookSearchHit Hit)> matches = [];
        foreach (SearchableProject searchable in projects)
        {
            List<(LogbookSearchSource Source, string Text)> chunks = TextOf(
                searchable
            );
            HashSet<LogbookSearchSource> found = [];
            bool allFound = words.Count > 0;
            foreach (string word in words)
            {
                bool wordFound = false;
                foreach ((LogbookSearchSource source, string text) in chunks)
                {
                    if (text.Contains(word, StringComparison.Ordinal))
                    {
                        wordFound = true;
                        found.Add(source);
                    }
                }

                allFound &= wordFound;
            }

            if (allFound)
            {
                matches.Add(
                    (
                        searchable.Project,
                        new LogbookSearchHit(
                            searchable.Project.Id,
                            [.. found.Order()]
                        )
                    )
                );
            }
        }

        return
        [
            .. matches
                .OrderBy(
                    match => PositionOf(match.Project),
                    Comparer<ProjectPosition>.Create(ProjectSections.Compare)
                )
                .Select(match => match.Hit),
        ];
    }

    // Links and YouTube links only: a photo's or PDF's own text is never
    // searched.
    public static IEnumerable<string?> LinkTitles(
        IEnumerable<NoteAttachment>? attachments
    ) =>
        (attachments ?? [])
            .Where(attachment => NoteLinks.IsLink(attachment.Kind))
            .Select(attachment => attachment.Title);

    // The only place that decides what is searched: free text a reader sees,
    // lowercased. Never a budget, a cost, a person or a file.
    private static List<(LogbookSearchSource Source, string Text)> TextOf(
        SearchableProject searchable
    )
    {
        Project project = searchable.Project;
        List<(LogbookSearchSource Source, string Text)> chunks =
        [
            (
                LogbookSearchSource.Project,
                Lower(
                    project.Title,
                    project.Description,
                    project.BlockedReason,
                    project.Category
                )
            ),
        ];
        chunks.AddRange(
            searchable.Tasks.Select(task =>
                (LogbookSearchSource.Task, Lower(task.Name, task.Notes))
            )
        );
        chunks.AddRange(
            searchable.Notes.Select(note =>
                (
                    LogbookSearchSource.Note,
                    Lower([note.Text, .. LinkTitles(note.Attachments)])
                )
            )
        );
        return chunks;
    }

    // Fields are joined by a newline, which a word never holds, so a word can't
    // match across two fields.
    private static string Lower(params string?[] fields) =>
        string.Join('\n', fields.Where(field => !string.IsNullOrEmpty(field)))
            .ToLowerInvariant();

    private static ProjectPosition PositionOf(Project project) =>
        ProjectSections.PositionOf(
            new ProjectRow(
                project.Id,
                project.Status,
                project.Priority,
                project.Stamp.UpdatedAt,
                project.CompletedDate
            ),
            ProjectOrder.UpdatedDesc
        );
}
