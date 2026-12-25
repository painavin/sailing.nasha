/*
 * Module Name
 *
 *      PeopleExporter.cs
 *
 * Reference
 *
 *      docs/architecture/export/export-and-backups.md section 6
 *      docs/architecture/export/export-and-backups.md section 8
 *
 * Abstract
 *
 *      The people part: readable JSON, GPX and Markdown copies made from the
 *      same documents as data/. Exact positions and private data, never
 *      filtered by privacy zones or the public delay: the Owner's own copy.
 *      Never read by the import.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using NashaLib.Common;
using NashaLib.Content;
using NashaLib.Logbook;
using NashaLib.People;
using NashaLib.Tracking;

namespace NashaLib.Export;

public sealed class PeopleExporter(IEnumerable<IExportDocumentSource> sources)
    : IArchiveExporter
{
    private static readonly UTF8Encoding _utf8 = new(false);

    public string Name => ArchivePartNames.People;

    public async Task<Result> ExportAsync(
        ExportContext context,
        ArchiveManifestBuilder manifest,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(manifest);

        // On its own (export people) the folder is the part's own.
        bool alone = context.OnlyPart == Name;
        string root = alone
            ? Path.GetFullPath(context.Folder)
            : Path.Combine(context.Folder, ArchiveFormat.PeopleFolder);
        string prefix = alone ? string.Empty : ArchiveFormat.PeopleFolder + "/";
        async Task AddAsync(string relative, byte[] bytes)
        {
            await OwnerOnlyFile.WriteAsync(
                Path.Combine(root, relative),
                bytes,
                cancellationToken
            );
            if (!alone)
            {
                manifest.AddPeopleFile(
                    prefix + relative,
                    new ManifestFile(
                        prefix + relative,
                        ArchiveJson.Sha256Hex(bytes)
                    )
                );
            }
        }

        try
        {
            List<JsonObject> logbook = await ReadAsync(
                context,
                "logbook",
                cancellationToken
            );
            List<JsonObject> readings = await ReadAsync(
                context,
                "readings",
                cancellationToken
            );
            List<JsonObject> content = await ReadAsync(
                context,
                "content",
                cancellationToken
            );

            List<PersonRecord> people = Typed(
                    logbook,
                    CosmosDocumentMapping.PersonType,
                    CosmosDocumentMapping.ToPerson
                )
                .OrderBy(person => person.Id, StringComparer.Ordinal)
                .ToList();
            Dictionary<string, string> names = people.ToDictionary(
                person => person.Id,
                person => person.DisplayName,
                StringComparer.Ordinal
            );
            await AddAsync(PeopleFiles.People, Json(People(people)));
            await AddAsync(
                PeopleFiles.Projects,
                Json(Projects(logbook, names))
            );
            await AddAsync(
                PeopleFiles.MaintenanceJobs,
                Json(Jobs(logbook, names))
            );
            await AddAsync(PeopleFiles.ReadingsSeries, Json(Series(readings)));

            List<Segment> segments = Typed(
                    logbook,
                    Segment.DocumentType,
                    document =>
                        SegmentDocument.FromDocument(context.VesselId, document)
                )
                .OrderBy(segment => segment.Start)
                .ThenBy(segment => segment.Kind)
                .ToList();
            await AddAsync(PeopleFiles.Passages, Json(Passages(segments)));

            List<GpsFixRow> gpsFixes = await GpsFixesAsync(
                context,
                cancellationToken
            );
            await AddAsync(PeopleFiles.GpsFixes, Json(GpsFixes(gpsFixes)));
            foreach (Segment leg in segments.Where(IsLeg))
            {
                await AddAsync(
                    Path.Combine(PeopleFiles.TracksFolder, TrackName(leg)),
                    Track(leg, gpsFixes)
                );
            }

            foreach (
                Post post in Typed(
                        content,
                        PostDocumentMapping.PostType,
                        PostDocumentMapping.ToPost
                    )
                    .Where(post => post.Kind == PostKinds.Journal)
                    .OrderBy(post => post.PostId, StringComparer.Ordinal)
            )
            {
                await AddAsync(
                    Path.Combine(
                        PeopleFiles.JournalFolder,
                        post.PostId + ".md"
                    ),
                    _utf8.GetBytes(Journal(post))
                );
            }
        }
        catch (Exception problem)
            when (problem is InvalidDataException or JsonException)
        {
            // A document the readers refuse is named, never skipped.
            return Error.Validation(
                $"The people files could not be made: {problem.Message}"
            );
        }

        await context.Out.WriteLineAsync(
            $"Wrote the readable people files to {root}. They hold exact positions and private data: keep them private."
        );
        return Result.Success();
    }

    public async Task<PartVerifyResult> VerifyAsync(
        VerifyContext context,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(context);

        List<string> problems = [];
        foreach ((string path, ManifestFile entry) in context.Manifest.People)
        {
            string full = Path.Combine(context.Folder, path);
            if (!File.Exists(full))
            {
                problems.Add($"{path} is missing.");
            }
            else if (
                !string.Equals(
                    ArchiveJson.Sha256Hex(
                        await File.ReadAllBytesAsync(full, cancellationToken)
                    ),
                    entry.Sha256,
                    StringComparison.Ordinal
                )
            )
            {
                problems.Add($"{path} does not match the manifest's SHA-256.");
            }
        }

        string folder = Path.Combine(
            context.Folder,
            ArchiveFormat.PeopleFolder
        );
        if (Directory.Exists(folder))
        {
            foreach (
                string file in Directory.EnumerateFiles(
                    folder,
                    "*",
                    SearchOption.AllDirectories
                )
            )
            {
                string relative = Path.GetRelativePath(context.Folder, file)
                    .Replace('\\', '/');
                if (!context.Manifest.People.ContainsKey(relative))
                {
                    problems.Add($"{relative} is not in the manifest.");
                }
            }
        }

        return new PartVerifyResult(Name, problems.Count == 0, problems);
    }

    // ---- The files

    private static byte[] Json<T>(IReadOnlyList<T> items) =>
        _utf8.GetBytes(
            JsonSerializer.Serialize(items, ArchiveJson.Options) + "\n"
        );

    private static List<PersonEntry> People(IEnumerable<PersonRecord> people) =>
        [
            .. people.Select(person => new PersonEntry(
                person.Id,
                person.DisplayName,
                person.Email,
                person.Roles,
                PeopleFiles.Iso(person.LastSeen),
                PeopleFiles.Iso(person.LeftAt)
            )),
        ];

    private static List<ProjectEntry> Projects(
        List<JsonObject> logbook,
        Dictionary<string, string> names
    )
    {
        List<ProjectTask> tasks = Typed(
            logbook,
            CosmosDocumentMapping.TaskType,
            CosmosDocumentMapping.ToTask
        );
        List<ProjectNote> notes = Typed(
            logbook,
            CosmosDocumentMapping.NoteType,
            CosmosDocumentMapping.ToNote
        );
        HashSet<string> deleting = DeletingProjects(logbook);
        return
        [
            .. Typed(
                    logbook,
                    CosmosDocumentMapping.ProjectType,
                    CosmosDocumentMapping.ToProject
                )
                .Where(project => !deleting.Contains(project.Id))
                .OrderBy(project => project.Id, StringComparer.Ordinal)
                .Select(project =>
                {
                    List<ProjectNote> own =
                    [
                        .. notes
                            .Where(note => note.ProjectId == project.Id)
                            .OrderBy(note => note.RecordedAt)
                            .ThenBy(note => note.Id, StringComparer.Ordinal),
                    ];
                    return new ProjectEntry(
                        project.Id,
                        project.Title,
                        project.Kind.ToString(),
                        project.Status.ToString(),
                        project.Priority.ToString(),
                        project.Category,
                        project.Description,
                        project.BlockedReason,
                        PeopleFiles.Iso(project.StartDate),
                        PeopleFiles.Iso(project.DueDate),
                        PeopleFiles.Iso(project.CompletedDate),
                        project.Money?.Budget,
                        own.Sum(note => note.Cost ?? 0m),
                        project.Money?.Currency,
                        project.AssignedTo,
                        NameOf(names, project.AssignedTo),
                        PeopleFiles.Iso(project.Stamp.CreatedAt),
                        PeopleFiles.Iso(project.Stamp.UpdatedAt),
                        [
                            .. tasks
                                .Where(task => task.ProjectId == project.Id)
                                .OrderBy(
                                    task => task.Id,
                                    StringComparer.Ordinal
                                )
                                .Select(task => new TaskEntry(
                                    task.Id,
                                    task.Name,
                                    task.Status.ToString(),
                                    PeopleFiles.Iso(task.DueDate),
                                    task.AssignedTo,
                                    NameOf(names, task.AssignedTo),
                                    task.Notes
                                )),
                        ],
                        [
                            .. own.Select(note => new NoteEntry(
                                note.Id,
                                PeopleFiles.Iso(note.RecordedAt),
                                note.Text,
                                note.Cost,
                                [
                                    .. note.Attachments.Select(
                                        attachment => new AttachmentEntry(
                                            attachment.FileName,
                                            attachment.Kind.ToString(),
                                            attachment.ContentType,
                                            attachment.SizeBytes,
                                            attachment.IsMoney,
                                            attachment.Caption
                                        )
                                    ),
                                ]
                            )),
                        ]
                    );
                }),
        ];
    }

    private static List<JobEntry> Jobs(
        List<JsonObject> logbook,
        Dictionary<string, string> names
    )
    {
        HashSet<string> deleting = DeletingProjects(logbook);
        return
        [
            .. Typed(
                    logbook,
                    CosmosDocumentMapping.ProjectType,
                    CosmosDocumentMapping.ToProject
                )
                .Where(project =>
                    project.Maintenance is not null
                    && !deleting.Contains(project.Id)
                )
                .OrderBy(project => project.Id, StringComparer.Ordinal)
                .Select(project => new JobEntry(
                    project.Id,
                    project.Title,
                    project.Maintenance!.SeriesId,
                    project.Status.ToString(),
                    PeopleFiles.Iso(project.DueDate),
                    PeopleFiles.Iso(project.CompletedDate),
                    project.Maintenance.RepeatDays,
                    project.Maintenance.RemindDays,
                    project.Maintenance.RepeatUsage,
                    project.Maintenance.RemindUsage,
                    project.Maintenance.MeterId,
                    project.Maintenance.DueReading,
                    project.Maintenance.DoneReading,
                    project.AssignedTo,
                    NameOf(names, project.AssignedTo)
                )),
        ];
    }

    private static List<SeriesEntry> Series(List<JsonObject> readings) =>
        [
            .. readings
                .Where(document => TypeOf(document) == "series")
                .OrderBy(
                    document => document["id"]!.ToString(),
                    StringComparer.Ordinal
                )
                .Select(document =>
                {
                    JsonObject? latest = document["latest"] as JsonObject;
                    return new SeriesEntry(
                        document["id"]!
                            .ToString()
                            .Replace(
                                "series:",
                                string.Empty,
                                StringComparison.Ordinal
                            ),
                        document["name"]?.ToString() ?? string.Empty,
                        document["kind"]?.ToString() ?? string.Empty,
                        document["unit"]?.ToString() ?? string.Empty,
                        document["category"]?.ToString() ?? string.Empty,
                        document["audience"]?.ToString() ?? string.Empty,
                        latest?["value"]?.GetValue<double>(),
                        latest?["at"] is { } at
                            ? PeopleFiles.IsoMs(at.GetValue<long>())
                            : null
                    );
                }),
        ];

    private static List<PassageEntry> Passages(List<Segment> segments) =>
        [
            .. segments.Select(segment => new PassageEntry(
                segment.Id,
                segment.Kind.ToString(),
                PeopleFiles.Iso(segment.Start),
                PeopleFiles.Iso(segment.End),
                segment.StartTimeZone,
                segment.EndTimeZone,
                segment.DistanceM,
                Math.Round(segment.DistanceM / 1852d, 2),
                segment.GpsFixes,
                new PositionEntry(
                    segment.StartPosition.Latitude,
                    segment.StartPosition.Longitude
                ),
                new PositionEntry(
                    segment.EndPosition.Latitude,
                    segment.EndPosition.Longitude
                ),
                segment.StayKind?.ToString(),
                segment.Place,
                segment.Country,
                segment.PublicVisible,
                segment.Open
            )),
        ];

    private static List<GpsFixEntry> GpsFixes(List<GpsFixRow> rows) =>
        [
            .. rows.Select(row => new GpsFixEntry(
                PeopleFiles.IsoMs(row.TimeMs),
                row.Latitude,
                row.Longitude,
                row.Source,
                row.Valid
            )),
        ];

    private static bool IsLeg(Segment segment) =>
        segment.Kind == SegmentKind.Leg;

    // Segment ids hold colons, so the name uses the start time.
    private static string TrackName(Segment leg) =>
        $"{leg.Start.UtcDateTime:yyyy-MM-dd}-leg-{leg.Start.ToUnixTimeMilliseconds()}.gpx";

    // The valid GPS fixes from the Leg's start to its end, both included.
    private static byte[] Track(Segment leg, List<GpsFixRow> gpsFixes)
    {
        long from = leg.Start.ToUnixTimeMilliseconds();
        long until = leg.End.ToUnixTimeMilliseconds();
        List<TrackPoint> points =
        [
            .. gpsFixes
                .Where(row =>
                    row.Valid && row.TimeMs >= from && row.TimeMs <= until
                )
                .Select(row => new TrackPoint(
                    row.TimeMs,
                    row.Latitude,
                    row.Longitude
                )),
        ];
        return GpxWriter.Write($"Leg {PeopleFiles.Iso(leg.Start)}", points);
    }

    private static string Journal(Post post) =>
        $"<!-- {post.PostId}: {post.State}, {post.Audience}, "
        + $"created {PeopleFiles.Iso(post.CreatedAt)}"
        + (
            post.PublishedAt is { } published
                ? $", published {PeopleFiles.Iso(published)}"
                : string.Empty
        )
        + " -->\n\n"
        + JournalMarkdown.Convert(post.Body);

    // ---- Reading the documents

    private sealed record GpsFixRow(
        long TimeMs,
        double Latitude,
        double Longitude,
        string Source,
        bool Valid
    );

    private async Task<List<GpsFixRow>> GpsFixesAsync(
        ExportContext context,
        CancellationToken cancellationToken
    )
    {
        List<GpsFixRow> rows = [];
        await foreach (
            JsonObject document in DocumentsAsync(
                context,
                "telemetry",
                cancellationToken
            )
        )
        {
            if (TypeOf(document) != GpsFixDocument.GpsFixType)
            {
                continue;
            }

            rows.Add(
                new GpsFixRow(
                    document["time"]!.GetValue<long>(),
                    document["lat"]!.GetValue<double>(),
                    document["lon"]!.GetValue<double>(),
                    document["source"]?.ToString() ?? string.Empty,
                    document["valid"]?.GetValue<bool>() ?? true
                )
            );
        }

        rows.Sort(
            (left, right) =>
                left.TimeMs != right.TimeMs
                    ? left.TimeMs.CompareTo(right.TimeMs)
                    : string.CompareOrdinal(left.Source, right.Source)
        );
        return rows;
    }

    private async Task<List<JsonObject>> ReadAsync(
        ExportContext context,
        string container,
        CancellationToken cancellationToken
    )
    {
        List<JsonObject> documents = [];
        await foreach (
            JsonObject document in DocumentsAsync(
                context,
                container,
                cancellationToken
            )
        )
        {
            documents.Add(document);
        }

        return documents;
    }

    // From the archive's own data file when the documents part has written
    // it (one read of the store), else from the store.
    private async IAsyncEnumerable<JsonObject> DocumentsAsync(
        ExportContext context,
        string container,
        [EnumeratorCancellation] CancellationToken cancellationToken
    )
    {
        string file = Path.Combine(
            context.Folder,
            ArchiveFormat.DataFile(container)
        );
        if (context.OnlyPart != Name && File.Exists(file))
        {
            await foreach (
                string line in File.ReadLinesAsync(file, cancellationToken)
            )
            {
                if (
                    line.Length > 0
                    && JsonNode.Parse(line) is JsonObject document
                )
                {
                    yield return document;
                }
            }

            yield break;
        }

        IExportDocumentSource source = sources.FirstOrDefault(candidate =>
            candidate.ContainerName == container
        )
            ?? throw new InvalidDataException(
                $"No document source for the {container} container."
            );
        await foreach (
            ExportDocument document in source.ReadAsync(
                context.VesselId,
                cancellationToken
            )
        )
        {
            if (JsonNode.Parse(document.Json) is JsonObject parsed)
            {
                yield return parsed;
            }
        }
    }

    private static string TypeOf(JsonObject document) =>
        document["type"]?.ToString() ?? string.Empty;

    private static List<T> Typed<T>(
        List<JsonObject> documents,
        string type,
        Func<JsonObject, T> map
    ) => [.. documents.Where(document => TypeOf(document) == type).Select(map)];

    // A project being deleted reads as gone, as it does everywhere.
    private static HashSet<string> DeletingProjects(List<JsonObject> logbook) =>
        [
            .. logbook
                .Where(document =>
                    TypeOf(document) == CosmosDocumentMapping.ProjectType
                    && CosmosDocumentMapping.IsDeleting(document)
                )
                .Select(document => document["projectId"]!.ToString()),
        ];

    private static string? NameOf(
        Dictionary<string, string> names,
        string? personId
    ) =>
        personId is not null && names.TryGetValue(personId, out string? name)
            ? name
            : null;
}
