/*
 * Module Name
 *
 *      DocumentsImporter.cs
 *
 * Reference
 *
 *      docs/architecture/export/sqlite-archive.md section 7
 *
 * Abstract
 *
 *      The documents part of the import: classifies every archived document against the target, then upserts the new ones.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using NashaLib.Common;
using NashaLib.Logbook;
using NashaLib.Tracking;

namespace NashaLib.Export;

public sealed class DocumentsImporter(
    IEnumerable<IImportDocumentTarget> targets
) : IArchiveImporter
{
    private readonly IReadOnlyList<IImportDocumentTarget> _targets =
    [
        .. targets,
    ];

    public string Name => ArchivePartNames.Documents;

    public async Task<Result<PartImportPlan>> PlanAsync(
        ImportContext context,
        CancellationToken cancellationToken
    )
    {
        Result rows = await CheckRowsAsync(context, cancellationToken);
        if (rows.IsFailure)
        {
            return rows.Error;
        }

        ImportDocumentPreparer preparer = new(context);
        List<PlanCount> counts = [];
        List<string> different = [];
        List<string> notes = [];
        int leftOut = 0,
            alertHolders = 0,
            people = 0;
        PersonMapRules? rules = context.PersonMap is { } map
            ? new PersonMapRules(map)
            : null;
        int stillNaming = 0;
        HashSet<string> stillNamed = new(StringComparer.OrdinalIgnoreCase);
        foreach (string name in Containers(context))
        {
            Result<IImportDocumentTarget> target = TargetOf(name);
            if (target.IsFailure)
            {
                return target.Error;
            }

            int created = 0,
                same = 0,
                changed = 0;
            await foreach (
                ExportDocument archived in ReadAsync(
                    context,
                    name,
                    cancellationToken
                )
            )
            {
                if (archived.Type == CosmosDocumentMapping.PersonType)
                {
                    people++;
                    alertHolders += HoldsChannel(archived) ? 1 : 0;
                }

                IReadOnlyList<ExportDocument> all = preparer.PrepareAll(
                    archived
                );
                if (all.Count == 0)
                {
                    leftOut++;
                    continue;
                }

                foreach (ExportDocument prepared in all)
                {
                    ExportDocument? stored = await FindAsync(
                        target.Value,
                        preparer.PartitionOf(prepared),
                        prepared,
                        cancellationToken
                    );
                    if (
                        rules is { IsEmpty: false }
                        && stored is not null
                        && CountNamed(rules, stored.Json, stillNamed)
                    )
                    {
                        stillNaming++;
                    }

                    switch (ImportDocumentPreparer.Classify(prepared, stored))
                    {
                        case ImportClass.New:
                            created++;
                            break;
                        case ImportClass.Same:
                            same++;
                            break;
                        default:
                            changed++;
                            if (
                                different.Count
                                < ExportOptions.MaxListedDifferences
                            )
                            {
                                different.Add($"{name}/{prepared.Id}");
                            }

                            break;
                    }
                }
            }

            counts.Add(new PlanCount(name, created, same, changed));
            if (changed > 0 && context.Overwrite)
            {
                notes.Add(
                    $"{changed} {(name == "telemetry" ? "GPS fix(es)" : name + " document(s)")} differ and will be replaced by the archive's (--overwrite)."
                );
            }
        }

        if (leftOut > 0)
        {
            notes.Add(
                $"{leftOut} settings document(s) are left out: the settings part restores them."
            );
        }

        if (people > 0 && context.PersonMap is null)
        {
            notes.Add(
                $"{people} person document(s) come from the old tenant and keep their old ids; run import people-map and use --person-map to move their work to the people who sign in here."
            );
        }

        if (stillNaming > 0)
        {
            notes.Add(
                $"{stillNaming} documents already imported still name {stillNamed.Count} people the people map can now match: run NashaApp logbook reassign-people with the reviewed map file."
            );
        }

        if (alertHolders > 0)
        {
            notes.Add(
                $"{alertHolders} person document(s) hold a Pushover key or an alert email; check who is alerted before the site is armed."
            );
        }

        return Result.Success(
            new PartImportPlan(Name, counts, different, notes)
        );
    }

    public async Task<Result<PartImportOutcome>> ApplyAsync(
        ImportContext context,
        CancellationToken cancellationToken
    )
    {
        ImportDocumentPreparer preparer = new(context);
        int written = 0,
            skipped = 0;
        foreach (string name in Containers(context))
        {
            Result<IImportDocumentTarget> target = TargetOf(name);
            if (target.IsFailure)
            {
                return target.Error;
            }

            List<ExportDocument> batch = [];
            string? batchPartition = null;
            await foreach (
                ExportDocument archived in ReadAsync(
                    context,
                    name,
                    cancellationToken
                )
            )
            {
                IReadOnlyList<ExportDocument> all = preparer.PrepareAll(
                    archived
                );
                if (all.Count == 0)
                {
                    skipped++;
                    continue;
                }

                foreach (ExportDocument item in all)
                {
                    ExportDocument prepared = item;

                    string partition = preparer.PartitionOf(prepared);
                    ExportDocument? stored = await FindAsync(
                        target.Value,
                        partition,
                        prepared,
                        cancellationToken
                    );
                    ImportClass kind = ImportDocumentPreparer.Classify(
                        prepared,
                        stored
                    );
                    if (kind == ImportClass.Same)
                    {
                        skipped++;
                        continue;
                    }

                    // The target owns the person fields once a document exists.
                    if (kind == ImportClass.Different && stored is not null)
                    {
                        prepared = prepared with
                        {
                            Json = ImportClassifier.KeepTargetPersonFields(
                                prepared.Json,
                                stored.Json
                            ),
                        };
                    }

                    if (kind == ImportClass.Different && !context.Overwrite)
                    {
                        return Error.Validation(
                            $"{name}/{prepared.Id} changed in the target since the dry run; nothing more was written."
                        );
                    }

                    if (
                        batchPartition is not null
                        && (
                            batchPartition != partition
                            || batch.Count >= ExportOptions.WriteBatchSize
                        )
                    )
                    {
                        await target.Value.WriteAsync(
                            batchPartition,
                            batch,
                            cancellationToken
                        );
                        written += batch.Count;
                        batch = [];
                    }

                    batchPartition = partition;
                    batch.Add(prepared);
                }
            }

            if (batchPartition is not null && batch.Count > 0)
            {
                await target.Value.WriteAsync(
                    batchPartition,
                    batch,
                    cancellationToken
                );
                written += batch.Count;
            }
        }

        return Result.Success(
            new PartImportOutcome(Name, written, skipped, [])
        );
    }

    public async Task<PartVerifyResult> VerifyAppliedAsync(
        ImportContext context,
        CancellationToken cancellationToken
    )
    {
        ImportDocumentPreparer preparer = new(context);
        List<string> problems = [];
        int total = 0;
        foreach (string name in Containers(context))
        {
            Result<IImportDocumentTarget> target = TargetOf(name);
            if (target.IsFailure)
            {
                problems.Add(target.Error.Message);
                continue;
            }

            await foreach (
                ExportDocument archived in ReadAsync(
                    context,
                    name,
                    cancellationToken
                )
            )
            {
                foreach (
                    ExportDocument prepared in preparer.PrepareAll(archived)
                )
                {
                    // The run record is rewritten by a site that is running.
                    if (prepared.Type == TrackingRun.DocumentType)
                    {
                        continue;
                    }

                    ExportDocument? stored = await FindAsync(
                        target.Value,
                        preparer.PartitionOf(prepared),
                        prepared,
                        cancellationToken
                    );
                    ImportClass kind = ImportDocumentPreparer.Classify(
                        prepared,
                        stored
                    );
                    if (kind != ImportClass.Same)
                    {
                        total++;
                        if (problems.Count < ExportOptions.MaxListedDifferences)
                        {
                            problems.Add(
                                $"{name}/{prepared.Id} is {(kind == ImportClass.New ? "missing" : "different")} in the target"
                            );
                        }
                    }
                }
            }
        }

        if (total > problems.Count)
        {
            problems.Add($"and {total - problems.Count} more");
        }

        return new PartVerifyResult(Name, problems.Count == 0, problems);
    }

    // Refuses, before any write, a row that disagrees with its own body or
    // with the manifest's vessel, or whose body is not a JSON object.
    private static async Task<Result> CheckRowsAsync(
        ImportContext context,
        CancellationToken cancellationToken
    )
    {
        foreach (string name in Containers(context))
        {
            await foreach (
                ArchiveDocument row in context.Archive!.ReadDocumentsAsync(
                    name,
                    cancellationToken
                )
            )
            {
                string? problem = RowProblem(row, context.Manifest.VesselId);
                if (problem is not null)
                {
                    return Error.Validation(
                        $"{name}/{row.Id}: {problem}; nothing was written."
                    );
                }
            }
        }

        return Result.Success();
    }

    internal static string? RowProblem(ArchiveDocument row, string vesselId)
    {
        if (row.VesselId != vesselId)
        {
            return $"the row is for vessel \"{row.VesselId}\", the archive is \"{vesselId}\"";
        }

        JsonObject? body;
        try
        {
            body = JsonNode.Parse(row.Body) as JsonObject;
        }
        catch (JsonException)
        {
            body = null;
        }

        if (body is null)
        {
            return "the body is not a JSON object";
        }

        if (
            (body["id"] as JsonValue)?.TryGetValue(out string? id) != true
            || id != row.Id
        )
        {
            return "the body's id is not the row's id";
        }

        if (
            (body["type"] as JsonValue)?.TryGetValue(out string? type) != true
            || type != row.Type
        )
        {
            return "the body's type is not the row's type";
        }

        // A person document sits in the Nasha partition whatever the vessel.
        if (
            row.Type != CosmosDocumentMapping.PersonType
            && body["vesselId"] is JsonValue vessel
            && (
                !vessel.TryGetValue(out string? bodyVessel)
                || bodyVessel != row.VesselId
            )
        )
        {
            return "the body's vesselId is not the row's vessel";
        }

        return null;
    }

    private static IEnumerable<string> Containers(ImportContext context) =>
        (context.Manifest.Parts.Documents?.Containers.Keys ?? []).Order(
            StringComparer.Ordinal
        );

    private static async IAsyncEnumerable<ExportDocument> ReadAsync(
        ImportContext context,
        string container,
        [EnumeratorCancellation] CancellationToken cancellationToken
    )
    {
        await foreach (
            ArchiveDocument row in context.Archive!.ReadDocumentsAsync(
                container,
                cancellationToken
            )
        )
        {
            yield return new ExportDocument(row.Id, row.Type, row.Body);
        }
    }

    private Result<IImportDocumentTarget> TargetOf(string container)
    {
        ExportCatalogEntry? entry = ExportCatalog.Find(
            CatalogStore.Cosmos,
            container
        );
        if (entry is not { Included: true })
        {
            return Error.Validation(
                $"The archive holds a container \"{container}\" that is not part of the export catalog; it was not read."
            );
        }

        IImportDocumentTarget? target = _targets.FirstOrDefault(target =>
            target.ContainerName == container
        );
        return target is null
            ? Error.Validation(
                $"There is no import target for \"{container}\"."
            )
            : Result.Success(target);
    }

    private static Task<ExportDocument?> FindAsync(
        IImportDocumentTarget target,
        string partition,
        ExportDocument prepared,
        CancellationToken cancellationToken
    ) =>
        target is IImportArchivedLookup lookup
            ? lookup.FindAsync(partition, prepared, cancellationToken)
            : target.FindAsync(partition, prepared.Id, cancellationToken);

    // True when the stored document names a person the map moves.
    private static bool CountNamed(
        PersonMapRules rules,
        string json,
        HashSet<string> named
    )
    {
        IReadOnlyDictionary<string, IReadOnlyDictionary<string, int>> found =
            rules.Count([
                (System.Text.Json.Nodes.JsonObject)
                    System.Text.Json.Nodes.JsonNode.Parse(json)!,
            ]);
        named.UnionWith(found.Keys);
        return found.Count > 0;
    }

    private static bool HoldsChannel(ExportDocument person) =>
        ImportDocumentPreparer.HoldsAlertChannel(
            (System.Text.Json.Nodes.JsonObject)
                System.Text.Json.Nodes.JsonNode.Parse(person.Json)!
        );
}
