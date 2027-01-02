/*
 * Module Name
 *
 *      FilesImporter.cs
 *
 * Reference
 *
 *      docs/architecture/export/sqlite-archive.md section 6
 *
 * Abstract
 *
 *      The files part of the import: classifies every archived file against the target blobs by size and SHA-256, then uploads the new ones.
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
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using NashaLib.Common;

namespace NashaLib.Export;

public sealed class FilesImporter(
    IExportBlobs blobs,
    IBlobPermissionReader? permissions = null
) : IArchiveImporter
{
    public string Name => ArchivePartNames.Files;

    public async Task<Result<PartImportPlan>> PlanAsync(
        ImportContext context,
        CancellationToken cancellationToken
    )
    {
        Result<IReadOnlyList<ArchiveFileInfo>> index = await ReadIndexAsync(
            context,
            cancellationToken
        );
        if (index.IsFailure)
        {
            return index.Error;
        }

        foreach (ArchiveFileInfo entry in index.Value)
        {
            string? problem = FileProblem(entry);
            if (problem is not null)
            {
                return Error.Validation(
                    $"{entry.Container}/{entry.Name}: {problem}; nothing was written."
                );
            }
        }

        ImportDocumentPreparer preparer = new(context);
        Dictionary<string, int[]> byContainer = new(StringComparer.Ordinal);
        HashSet<string> written = new(StringComparer.Ordinal);
        List<string> different = [];
        foreach (ArchiveFileInfo entry in index.Value)
        {
            string name = preparer.RewriteBlobName(entry.Container, entry.Name);
            Result<ImportClass> classified = await ClassifyAsync(
                entry,
                name,
                cancellationToken
            );
            if (classified.IsFailure)
            {
                return classified.Error;
            }

            ImportClass kind = classified.Value;
            int[] counts = byContainer.TryGetValue(
                entry.Container,
                out int[]? known
            )
                ? known
                : byContainer[entry.Container] = new int[3];
            counts[(int)kind]++;
            if (kind != ImportClass.Same)
            {
                written.Add(entry.Container);
            }

            if (
                kind == ImportClass.Different
                && different.Count < ExportOptions.MaxListedDifferences
            )
            {
                different.Add($"{entry.Container}/{name}");
            }
        }

        // Before any document is written: a missing role stops the run here.
        if (permissions is not null && written.Count > 0)
        {
            BlobWriteCheck check = await permissions.CheckWriteAsync(
                [.. written.Order(StringComparer.Ordinal)],
                cancellationToken
            );
            if (check.Unreadable)
            {
                await context.Out.WriteLineAsync(
                    "note  The permissions on the storage containers could not be checked; the import goes on, and a re-run repairs a partial write."
                );
            }
            else if (check.Missing.Count > 0)
            {
                return Error.Forbidden(
                    $"The signed-in account cannot write blobs ({BlobPermissionRules.WriteAction}) to the {string.Join(", ", check.Missing)} container(s); it needs Storage Blob Data Contributor on them (docs/guides/deploy.md). Nothing was written."
                );
            }
        }

        return Result.Success(
            new PartImportPlan(
                Name,
                [
                    .. byContainer
                        .OrderBy(pair => pair.Key, StringComparer.Ordinal)
                        .Select(pair => new PlanCount(
                            pair.Key,
                            pair.Value[(int)ImportClass.New],
                            pair.Value[(int)ImportClass.Same],
                            pair.Value[(int)ImportClass.Different]
                        )),
                ],
                different,
                []
            )
        );
    }

    public async Task<Result<PartImportOutcome>> ApplyAsync(
        ImportContext context,
        CancellationToken cancellationToken
    )
    {
        Result<IReadOnlyList<ArchiveFileInfo>> index = await ReadIndexAsync(
            context,
            cancellationToken
        );
        if (index.IsFailure)
        {
            return index.Error;
        }

        ImportDocumentPreparer preparer = new(context);
        int written = 0,
            skipped = 0;
        foreach (ArchiveFileInfo entry in index.Value)
        {
            string name = preparer.RewriteBlobName(entry.Container, entry.Name);
            Result<ImportClass> classified = await ClassifyAsync(
                entry,
                name,
                cancellationToken
            );
            if (classified.IsFailure)
            {
                return classified.Error;
            }

            ImportClass kind = classified.Value;
            if (kind == ImportClass.Same)
            {
                skipped++;
                continue;
            }

            if (kind == ImportClass.Different && !context.Overwrite)
            {
                return Error.Validation(
                    $"{entry.Container}/{name} changed in the target since the dry run; nothing more was uploaded."
                );
            }

            await using Stream source = await context.Archive!.OpenFileAsync(
                entry.Container,
                entry.Name,
                cancellationToken
            );
            // A mismatch throws at the last read, so the upload never commits.
            await using VerifyingStream content = new(
                source,
                entry.Size,
                entry.Sha256
            );
            try
            {
                await blobs.UploadAsync(
                    new ExportBlob(
                        entry.Container,
                        name,
                        entry.Size,
                        entry.ContentType,
                        entry.Metadata
                    ),
                    content,
                    cancellationToken
                );
            }
            catch (InvalidDataException failure)
            {
                return Error.Validation(
                    $"{entry.Container}/{name}: {failure.Message}"
                );
            }

            written++;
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
        Result<IReadOnlyList<ArchiveFileInfo>> index = await ReadIndexAsync(
            context,
            cancellationToken
        );
        if (index.IsFailure)
        {
            return new PartVerifyResult(Name, false, [index.Error.Message]);
        }

        ImportDocumentPreparer preparer = new(context);
        List<string> problems = [];
        int total = 0;
        foreach (ArchiveFileInfo entry in index.Value)
        {
            string name = preparer.RewriteBlobName(entry.Container, entry.Name);
            Result<ImportClass> classified = await ClassifyAsync(
                entry,
                name,
                cancellationToken
            );
            if (classified.IsFailure)
            {
                return new PartVerifyResult(
                    Name,
                    false,
                    [classified.Error.Message]
                );
            }

            ImportClass kind = classified.Value;
            if (kind != ImportClass.Same)
            {
                total++;
                if (problems.Count < ExportOptions.MaxListedDifferences)
                {
                    problems.Add(
                        $"{entry.Container}/{name} is {(kind == ImportClass.New ? "missing" : "different")} in the target"
                    );
                }
            }
        }

        if (total > problems.Count)
        {
            problems.Add($"and {total - problems.Count} more");
        }

        return new PartVerifyResult(Name, problems.Count == 0, problems);
    }

    private async Task<Result<IReadOnlyList<ArchiveFileInfo>>> ReadIndexAsync(
        ImportContext context,
        CancellationToken cancellationToken
    )
    {
        if (context.Archive is null)
        {
            return Result.Success<IReadOnlyList<ArchiveFileInfo>>([]);
        }

        List<ArchiveFileInfo> entries = [];
        await foreach (
            ArchiveFileInfo entry in context.Archive.ReadFileIndexAsync(
                cancellationToken
            )
        )
        {
            if (
                ArchiveBlobNames.Unsafe(entry.Name) is not null
                || entry.Container.Length == 0
                || entry.Container.Contains('/')
                || entry.Container.Contains('\\')
                || entry.Container is "." or ".."
            )
            {
                return Error.Validation(
                    $"The archive names an unsafe file: {entry.Container}/{entry.Name}."
                );
            }

            entries.Add(entry);
        }

        Result<IReadOnlyList<ArchiveFileInfo>> index = Result.Success<
            IReadOnlyList<ArchiveFileInfo>
        >(entries);
        foreach (
            string container in index
                .Value.Select(entry => entry.Container)
                .Distinct(StringComparer.Ordinal)
        )
        {
            if (
                ExportCatalog.Find(CatalogStore.Blob, container)
                is not { Included: true }
            )
            {
                return Error.Validation(
                    $"The archive holds files of \"{container}\", which is not part of the export catalog; nothing was read."
                );
            }
        }

        return index;
    }

    internal static string? FileProblem(ArchiveFileInfo entry)
    {
        if (entry.Size < 0 || entry.Size > ExportOptions.MaxImportFileBytes)
        {
            return $"the size {entry.Size} is outside the allowed range";
        }

        if (
            entry.ContentType is not null
            && !_contentTypePattern.IsMatch(entry.ContentType)
        )
        {
            return "the content type is not a valid media type";
        }

        if (entry.Metadata.Count > 64)
        {
            return "it has too many metadata entries";
        }

        foreach (KeyValuePair<string, string> pair in entry.Metadata)
        {
            if (
                !_metadataKeyPattern.IsMatch(pair.Key)
                || pair.Value.Length > 1024
                || pair.Value.Any(char.IsControl)
            )
            {
                return $"the metadata entry \"{pair.Key}\" is not valid";
            }
        }

        return null;
    }

    private static readonly Regex _contentTypePattern = new(
        @"^[A-Za-z0-9][A-Za-z0-9!#$&^_.+-]{0,126}/[A-Za-z0-9][A-Za-z0-9!#$&^_.+-]{0,126}$",
        RegexOptions.CultureInvariant
    );

    private static readonly Regex _metadataKeyPattern = new(
        @"^[A-Za-z_][A-Za-z0-9_]{0,127}$",
        RegexOptions.CultureInvariant
    );

    private async Task<Result<ImportClass>> ClassifyAsync(
        ArchiveFileInfo entry,
        string name,
        CancellationToken cancellationToken
    )
    {
        try
        {
            ExportBlob? stored = await blobs.FindAsync(
                entry.Container,
                name,
                cancellationToken
            );
            return stored is null
                ? ImportClass.New
                : ImportClassifier.Classify(
                    entry,
                    stored.Size,
                    await blobs.HashAsync(stored, cancellationToken)
                );
        }
        catch (Exception failure)
            when (failure is not OperationCanceledException)
        {
            return Error.Validation(
                $"{entry.Container}/{name} could not be read from the target ({failure.Message}); nothing more was written."
            );
        }
    }
}
