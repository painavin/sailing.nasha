/*
 * Module Name
 *
 *      ILogbookStore.cs
 *
 * Reference
 *
 *      docs/architecture/logbook/logbook.md section 1
 *      docs/architecture/boat/vessels.md section 1
 *      docs/architecture/logbook/logbook.md section 5
 *      docs/architecture/logbook/photos-and-attachments.md section 1
 *      docs/architecture/logbook/logbook.md section 6
 *      docs/architecture/logbook/logbook.md section 7
 *
 * Abstract
 *
 *      Storage for projects, tasks and project notes, per vessel. Writes are
 *      optimistic: replace and delete take the ETag the caller read, and a
 *      mismatch is a Conflict, so two people editing never overwrite.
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
using NashaLib.Common;

namespace NashaLib.Logbook;

// ETag is opaque to callers: Cosmos's _etag in Azure, a counter in memory.
public sealed record Versioned<T>(T Value, string ETag);

// The job as written and the job created from it, in one write.
public sealed record ProjectWithNext(
    Versioned<Project> Project,
    Versioned<Project> Next
);

// A page of projects: Total counts every project matching the filter, Next is
// where the following page starts (null on the last page).
public sealed record ProjectPage(
    IReadOnlyList<Versioned<Project>> Items,
    int Total,
    ProjectPosition? Next
);

// Limit 0 asks only for the count. After is where the previous page ended.
public sealed record ProjectPageRequest(
    ProjectFilter Filter,
    ProjectOrder Order,
    int Limit
)
{
    public ProjectPosition? After { get; init; }
}

// What a project list item shows of a project's notes. The Money counts are
// receipts and invoices, which Crew don't see. Cost is the sum of the notes'
// costs, null when no note has one; it is Money-area data.
public sealed record NoteTally(
    int Notes,
    int Photos,
    int Documents,
    int MoneyPhotos,
    int MoneyDocuments
)
{
    public static NoteTally None { get; } = new(0, 0, 0, 0, 0);

    public decimal? Cost { get; init; }

    public static NoteTally Of(
        int notes,
        IEnumerable<NoteAttachment> attachments,
        IEnumerable<decimal?>? costs = null
    )
    {
        ArgumentNullException.ThrowIfNull(attachments);

        // A Pending upload isn't a photo or a document yet; links aren't
        // counted either.
        List<NoteAttachment> all = attachments
            .Where(attachment =>
                attachment.Status == NoteAttachmentStatus.Ready
            )
            .ToList();
        return new NoteTally(
            notes,
            all.Count(attachment =>
                attachment.Kind == NoteAttachmentKind.Photo
                && !attachment.IsMoney
            ),
            all.Count(attachment =>
                attachment.Kind == NoteAttachmentKind.Document
                && !attachment.IsMoney
            ),
            all.Count(attachment =>
                attachment.Kind == NoteAttachmentKind.Photo
                && attachment.IsMoney
            ),
            all.Count(attachment =>
                attachment.Kind == NoteAttachmentKind.Document
                && attachment.IsMoney
            )
        )
        {
            Cost = SumOf(costs),
        };
    }

    public static decimal? SumOf(IEnumerable<decimal?>? costs)
    {
        List<decimal> present = costs?.OfType<decimal>().ToList() ?? [];
        return present.Count == 0 ? null : present.Sum();
    }
}

// Live projects, with their tasks and notes keyed by project id (a project with
// none has no key).
public sealed record LogbookSearchData(
    IReadOnlyList<Versioned<Project>> Projects,
    IReadOnlyDictionary<string, IReadOnlyList<Versioned<ProjectTask>>> Tasks,
    IReadOnlyDictionary<string, IReadOnlyList<SearchNote>> Notes
)
{
    // What the match rule reads: no etags, and no Money beyond the notes'
    // costs, which the rule never looks at.
    public IReadOnlyList<SearchableProject> ToSearchable() =>
        [
            .. Projects.Select(project => new SearchableProject(
                project.Value,
                Tasks.TryGetValue(
                    project.Value.Id,
                    out IReadOnlyList<Versioned<ProjectTask>>? tasks
                )
                    ? [.. tasks.Select(task => task.Value)]
                    : [],
                Notes.TryGetValue(
                    project.Value.Id,
                    out IReadOnlyList<SearchNote>? notes
                )
                    ? notes
                    : []
            )),
        ];
}

public interface ILogbookStore
{
    // Every project of every kind, by id. Used by tests and the one-off
    // import; the pages use the filtered, paged and counted reads below, which
    // see only the kind the filter names (Project by default).
    Task<IReadOnlyList<Versioned<Project>>> ListProjectsAsync(
        string vesselId,
        CancellationToken cancellationToken
    );

    // Every project matching the filter, by id; a bound on the filter is the
    // caller's to keep (the dashboard asks only for open ones).
    Task<IReadOnlyList<Versioned<Project>>> ListProjectsAsync(
        string vesselId,
        ProjectFilter filter,
        CancellationToken cancellationToken
    );

    // One page of the filter's projects in the order given, with an accurate
    // total from a count, not from the page.
    Task<ProjectPage> QueryProjectsAsync(
        string vesselId,
        ProjectPageRequest request,
        CancellationToken cancellationToken
    );

    Task<int> CountProjectsAsync(
        string vesselId,
        ProjectFilter filter,
        CancellationToken cancellationToken
    );

    // The live projects among these ids, by id; unknown, deleted and other
    // vessels' ids are left out.
    Task<IReadOnlyList<Versioned<Project>>> GetProjectsAsync(
        string vesselId,
        IReadOnlyCollection<string> projectIds,
        CancellationToken cancellationToken
    );

    // One read for many projects, by task id within each; every id asked for is
    // a key (an empty list when it has no tasks).
    Task<
        IReadOnlyDictionary<string, IReadOnlyList<Versioned<ProjectTask>>>
    > ListTasksOfProjectsAsync(
        string vesselId,
        IReadOnlyCollection<string> projectIds,
        CancellationToken cancellationToken
    );

    // One read for many projects, without the notes' text; every id asked for
    // is a key.
    Task<IReadOnlyDictionary<string, NoteTally>> TallyNotesAsync(
        string vesselId,
        IReadOnlyCollection<string> projectIds,
        CancellationToken cancellationToken
    );

    // Everything search reads in one go: the live projects of one kind, every
    // task, and each note's text, attachments and cost, for the vessel. Tasks
    // and notes of a project being deleted are left out. The caller's match
    // rule (LogbookSearch) decides what is used.
    Task<LogbookSearchData> ReadSearchDataAsync(
        string vesselId,
        ProjectKind kind,
        CancellationToken cancellationToken
    );

    // One entry per task that isn't Done and is due before the cutoff, whatever
    // its project's status (the caller drops closed ones).
    Task<IReadOnlyList<string>> ListProjectIdsOfTasksDueBeforeAsync(
        string vesselId,
        DateTimeOffset before,
        CancellationToken cancellationToken
    );

    // NotFound when the project doesn't exist for this vessel.
    Task<Result<Versioned<Project>>> GetProjectAsync(
        string vesselId,
        string projectId,
        CancellationToken cancellationToken
    );

    // Validation when a project with this id already exists.
    Task<Result<Versioned<Project>>> CreateProjectAsync(
        Project project,
        CancellationToken cancellationToken
    );

    // NotFound if gone; Conflict if the stored ETag isn't ifMatch.
    Task<Result<Versioned<Project>>> ReplaceProjectAsync(
        Project project,
        string ifMatch,
        CancellationToken cancellationToken
    );

    // Replaces a job that was completed or skipped and creates its next job
    // and the next job's tasks in the same write: all or nothing. NotFound if
    // gone, Conflict if the stored ETag isn't ifMatch (nothing is created),
    // Validation if the next job's id exists or the tasks are too many.
    Task<Result<ProjectWithNext>> ReplaceProjectWithNextAsync(
        Project project,
        string ifMatch,
        NextJobPlan next,
        CancellationToken cancellationToken
    );

    // Deletes the project's tasks and notes with it; no caller ever sees some
    // of them left behind.
    Task<Result> DeleteProjectAsync(
        string vesselId,
        string projectId,
        string ifMatch,
        CancellationToken cancellationToken
    );

    // NotFound when the project doesn't exist.
    Task<Result<IReadOnlyList<Versioned<ProjectTask>>>> ListTasksAsync(
        string vesselId,
        string projectId,
        CancellationToken cancellationToken
    );

    Task<Result<Versioned<ProjectTask>>> GetTaskAsync(
        string vesselId,
        string projectId,
        string taskId,
        CancellationToken cancellationToken
    );

    // NotFound when the task's project doesn't exist; Validation when the
    // project already has the most tasks allowed.
    Task<Result<Versioned<ProjectTask>>> CreateTaskAsync(
        ProjectTask task,
        CancellationToken cancellationToken
    );

    Task<Result<Versioned<ProjectTask>>> ReplaceTaskAsync(
        ProjectTask task,
        string ifMatch,
        CancellationToken cancellationToken
    );

    Task<Result> DeleteTaskAsync(
        string vesselId,
        string projectId,
        string taskId,
        string ifMatch,
        CancellationToken cancellationToken
    );

    // Newest first: RecordedAt descending, then Id descending. NotFound when
    // the project doesn't exist.
    Task<Result<IReadOnlyList<Versioned<ProjectNote>>>> ListNotesAsync(
        string vesselId,
        string projectId,
        CancellationToken cancellationToken
    );

    Task<Result<Versioned<ProjectNote>>> GetNoteAsync(
        string vesselId,
        string projectId,
        string noteId,
        CancellationToken cancellationToken
    );

    // NotFound when the note's project doesn't exist; Validation when the id
    // exists or the project has the most notes allowed.
    Task<Result<Versioned<ProjectNote>>> CreateNoteAsync(
        ProjectNote note,
        CancellationToken cancellationToken
    );

    Task<Result<Versioned<ProjectNote>>> ReplaceNoteAsync(
        ProjectNote note,
        string ifMatch,
        CancellationToken cancellationToken
    );

    Task<Result> DeleteNoteAsync(
        string vesselId,
        string projectId,
        string noteId,
        string ifMatch,
        CancellationToken cancellationToken
    );
}
