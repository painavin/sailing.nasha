/*
 * Module Name
 *
 *      DocumentsImporter.cs
 *
 * Reference
 *
 *      docs/architecture/export/export-and-backups.md section 5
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
using System.Threading;
using System.Threading.Tasks;
using NashaLib.Common;
using NashaLib.Logbook;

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
        ImportDocumentPreparer preparer = new(context);
        List<PlanCount> counts = [];
        List<string> different = [];
        List<string> notes = [];
        int leftOut = 0,
            retired = 0,
            alertHolders = 0,
            people = 0;
        foreach (
            (string name, ManifestContainer container) in Containers(context)
        )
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
                ExportDocument archived in ImportArchive.ReadDocumentsAsync(
                    context.Folder,
                    container,
                    cancellationToken
                )
            )
            {
                if (archived.Type == CosmosDocumentMapping.PersonType)
                {
                    people++;
                    alertHolders += HoldsChannel(archived) ? 1 : 0;
                }

                ExportDocument? prepared = preparer.Prepare(archived);
                if (prepared is null)
                {
                    if (preparer.IsLeftOut(archived))
                    {
                        leftOut++;
                    }
                    else
                    {
                        retired++;
                    }

                    continue;
                }

                ExportDocument? stored = await FindAsync(
                    target.Value,
                    preparer.PartitionOf(prepared),
                    prepared,
                    cancellationToken
                );
                switch (ImportClassifier.Classify(prepared.Json, stored?.Json))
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
                            different.Count < ExportOptions.MaxListedDifferences
                        )
                        {
                            different.Add($"{name}/{prepared.Id}");
                        }

                        break;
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

        if (retired > 0)
        {
            notes.Add(
                $"{retired} former person document(s) are not written: the people map moves their work to the new accounts."
            );
        }

        if (people > 0 && context.PersonMap is null)
        {
            notes.Add(
                $"{people} person document(s) come from the old tenant and are written as former people; run import people-map and use --person-map to move their work to the people who sign in here."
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
        foreach (
            (string name, ManifestContainer container) in Containers(context)
        )
        {
            Result<IImportDocumentTarget> target = TargetOf(name);
            if (target.IsFailure)
            {
                return target.Error;
            }

            List<ExportDocument> batch = [];
            string? batchPartition = null;
            await foreach (
                ExportDocument archived in ImportArchive.ReadDocumentsAsync(
                    context.Folder,
                    container,
                    cancellationToken
                )
            )
            {
                ExportDocument? prepared = preparer.Prepare(archived);
                if (prepared is null)
                {
                    skipped++;
                    continue;
                }

                string partition = preparer.PartitionOf(prepared);
                ExportDocument? stored = await FindAsync(
                    target.Value,
                    partition,
                    prepared,
                    cancellationToken
                );
                ImportClass kind = ImportClassifier.Classify(
                    prepared.Json,
                    stored?.Json
                );
                if (kind == ImportClass.Same)
                {
                    skipped++;
                    continue;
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
        foreach (
            (string name, ManifestContainer container) in Containers(context)
        )
        {
            Result<IImportDocumentTarget> target = TargetOf(name);
            if (target.IsFailure)
            {
                problems.Add(target.Error.Message);
                continue;
            }

            await foreach (
                ExportDocument archived in ImportArchive.ReadDocumentsAsync(
                    context.Folder,
                    container,
                    cancellationToken
                )
            )
            {
                ExportDocument? prepared = preparer.Prepare(archived);
                if (prepared is null)
                {
                    continue;
                }

                ExportDocument? stored = await FindAsync(
                    target.Value,
                    preparer.PartitionOf(prepared),
                    prepared,
                    cancellationToken
                );
                ImportClass kind = ImportClassifier.Classify(
                    prepared.Json,
                    stored?.Json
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

        if (total > problems.Count)
        {
            problems.Add($"and {total - problems.Count} more");
        }

        return new PartVerifyResult(Name, problems.Count == 0, problems);
    }

    private static IEnumerable<
        KeyValuePair<string, ManifestContainer>
    > Containers(ImportContext context) =>
        context.Manifest.Containers.OrderBy(
            pair => pair.Key,
            StringComparer.Ordinal
        );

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

    private static bool HoldsChannel(ExportDocument person) =>
        ImportDocumentPreparer.HoldsAlertChannel(
            (System.Text.Json.Nodes.JsonObject)
                System.Text.Json.Nodes.JsonNode.Parse(person.Json)!
        );
}
