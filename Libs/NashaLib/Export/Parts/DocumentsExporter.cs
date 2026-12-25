/*
 * Module Name
 *
 *      DocumentsExporter.cs
 *
 * Reference
 *
 *      docs/architecture/export/export-and-backups.md section 4
 *      docs/architecture/export/export-and-backups.md section 4.1
 *
 * Abstract
 *
 *      The documents part: every document of the vessel in each Cosmos
 *      container of the catalog, one canonical JSON line each, written to
 *      data/<container>.ndjson in id order whatever order the store
 *      answered in.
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
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using NashaLib.Common;
using NashaLib.Settings;

namespace NashaLib.Export;

internal sealed class DocumentsExporter(
    IEnumerable<IExportDocumentSource> sources
) : IArchiveExporter
{
    private const string TemporarySuffix = ".tmp";

    private static readonly UTF8Encoding _utf8 = new(false);

    private sealed record Entry(string Id, long Offset, int Length);

    public string Name => ArchivePartNames.Documents;

    public async Task<Result> ExportAsync(
        ExportContext context,
        ArchiveManifestBuilder manifest,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(manifest);

        foreach (
            string container in ExportCatalog.Included(CatalogStore.Cosmos)
        )
        {
            IExportDocumentSource? source = sources.FirstOrDefault(found =>
                found.ContainerName == container
            );
            if (source is null)
            {
                return Error.Validation(
                    $"No document source is registered for the {container} container."
                );
            }

            Result done = await ExportContainerAsync(
                context,
                manifest,
                source,
                cancellationToken
            );
            if (done.IsFailure)
            {
                return done;
            }
        }

        return Result.Success();
    }

    public async Task<PartVerifyResult> VerifyAsync(
        VerifyContext context,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(context);

        List<string> problems = [];
        if (context.Manifest.Containers.Count == 0)
        {
            return new PartVerifyResult(Name, true, problems);
        }

        foreach (
            string container in ExportCatalog.Included(CatalogStore.Cosmos)
        )
        {
            if (!context.Manifest.Containers.ContainsKey(container))
            {
                problems.Add($"{container}: missing from the manifest.");
            }
        }

        foreach (
            KeyValuePair<string, ManifestContainer> pair in context
                .Manifest
                .Containers
        )
        {
            await VerifyContainerAsync(
                context,
                pair.Key,
                pair.Value,
                problems,
                cancellationToken
            );
        }

        return new PartVerifyResult(Name, problems.Count == 0, problems);
    }

    private async Task<Result> ExportContainerAsync(
        ExportContext context,
        ArchiveManifestBuilder manifest,
        IExportDocumentSource source,
        CancellationToken cancellationToken
    )
    {
        string container = source.ContainerName;
        string relative = ArchiveFormat.DataFile(container);
        string path = Path.Combine(context.Folder, relative);
        string temporary = path + TemporarySuffix;

        int before = await source.CountAsync(
            context.VesselId,
            cancellationToken
        );
        List<Entry> entries = [];
        SortedDictionary<string, int> types = new(StringComparer.Ordinal);
        int leftOut = 0;
        await using (FileStream stream = ArchiveFiles.CreateFile(temporary))
        {
            long offset = 0;
            await foreach (
                ExportDocument document in source.ReadAsync(
                    context.VesselId,
                    cancellationToken
                )
            )
            {
                // Settings travel in settings.json, validated on import.
                if (IsSettingDocument(container, document))
                {
                    leftOut++;
                    continue;
                }

                byte[] line = _utf8.GetBytes(document.Json + "\n");
                await stream.WriteAsync(line, cancellationToken);
                entries.Add(new Entry(document.Id, offset, line.Length));
                offset += line.Length;
                types[document.Type] =
                    types.GetValueOrDefault(document.Type) + 1;
            }
        }

        string sha256 = await WriteSortedAsync(
            temporary,
            path,
            entries,
            cancellationToken
        );
        File.Delete(temporary);

        int after = await source.CountAsync(
            context.VesselId,
            cancellationToken
        );
        Result<string?> reconciled = ExportCoverage.Reconcile(
            container,
            before,
            after,
            entries.Count,
            leftOut
        );
        if (reconciled.IsFailure)
        {
            return reconciled.Error;
        }

        if (reconciled.Value is { } changed)
        {
            manifest.AddChangedDuringExport(changed);
            await context.Out.WriteLineAsync(
                $"warning  changed during the export: {changed}"
            );
        }

        manifest.AddContainer(
            container,
            new ManifestContainer(relative, entries.Count, sha256, types)
        );
        await WriteCensusAsync(context.Out, container, entries.Count, types);
        return Result.Success();
    }

    private static bool IsSettingDocument(
        string container,
        ExportDocument document
    ) =>
        container == StorageOptions.LogbookContainer
        && document.Type == SettingDocuments.DocumentType;

    // The final file in id order, read back from the temporary one by offset,
    // so memory holds only the ids.
    private static async Task<string> WriteSortedAsync(
        string temporary,
        string path,
        List<Entry> entries,
        CancellationToken cancellationToken
    )
    {
        entries.Sort(
            (left, right) =>
            {
                int byId = string.CompareOrdinal(left.Id, right.Id);
                return byId != 0 ? byId : left.Offset.CompareTo(right.Offset);
            }
        );
        using IncrementalHash hash = IncrementalHash.CreateHash(
            HashAlgorithmName.SHA256
        );
        using SafeFileHandleScope source = new(temporary);
        await using FileStream target = ArchiveFiles.CreateFile(path);
        foreach (Entry entry in entries)
        {
            byte[] buffer = new byte[entry.Length];
            int read = await source.ReadAsync(
                buffer,
                entry.Offset,
                cancellationToken
            );
            if (read != entry.Length)
            {
                throw new InvalidDataException(
                    "The temporary data file is shorter than written."
                );
            }

            hash.AppendData(buffer);
            await target.WriteAsync(buffer, cancellationToken);
        }

        return Convert.ToHexStringLower(hash.GetHashAndReset());
    }

    private static async Task VerifyContainerAsync(
        VerifyContext context,
        string container,
        ManifestContainer expected,
        List<string> problems,
        CancellationToken cancellationToken
    )
    {
        string path = Path.Combine(context.Folder, expected.File);
        string? actual = await ArchiveFiles.HashFileAsync(
            path,
            cancellationToken
        );
        if (actual is null)
        {
            problems.Add($"{container}: {expected.File} is missing.");
            return;
        }

        if (actual != expected.Sha256)
        {
            problems.Add(
                $"{container}: {expected.File} does not match its SHA-256 in the manifest."
            );
            return;
        }

        int count = 0;
        SortedDictionary<string, int> types = new(StringComparer.Ordinal);
        foreach (string line in File.ReadLines(path, _utf8))
        {
            count++;
            string type;
            try
            {
                JsonObject document =
                    JsonNode.Parse(line) as JsonObject
                    ?? throw new FormatException("not an object");
                if (document["id"] is null)
                {
                    problems.Add($"{container}: line {count} has no id.");
                }

                type = (string?)document["type"] ?? ExportDocuments.NoType;
            }
            catch (Exception exception)
                when (exception
                        is FormatException
                            or System.Text.Json.JsonException
                )
            {
                problems.Add(
                    $"{container}: line {count} is not a document ({exception.Message})."
                );
                continue;
            }

            types[type] = types.GetValueOrDefault(type) + 1;
        }

        if (count != expected.Count)
        {
            problems.Add(
                $"{container}: {count} lines, the manifest says {expected.Count}."
            );
        }

        if (
            !types
                .OrderBy(pair => pair.Key, StringComparer.Ordinal)
                .SequenceEqual(
                    expected.Types.OrderBy(
                        pair => pair.Key,
                        StringComparer.Ordinal
                    )
                )
        )
        {
            problems.Add(
                $"{container}: the count by type differs from the manifest's census."
            );
        }

        await WriteCensusAsync(context.Out, container, count, types);
    }

    private static Task WriteCensusAsync(
        TextWriter output,
        string container,
        int count,
        IReadOnlyDictionary<string, int> types
    ) =>
        output.WriteLineAsync(
            $"  {container}: {count} documents"
                + (
                    types.Count == 0
                        ? string.Empty
                        : " ("
                            + string.Join(
                                ", ",
                                types.Select(pair => $"{pair.Key} {pair.Value}")
                            )
                            + ")"
                )
        );

    // Reads by offset from a file kept open for the sorted copy.
    private sealed class SafeFileHandleScope : IDisposable
    {
        private readonly Microsoft.Win32.SafeHandles.SafeFileHandle _handle;

        public SafeFileHandleScope(string path) =>
            _handle = File.OpenHandle(
                path,
                FileMode.Open,
                FileAccess.Read,
                FileShare.Read,
                FileOptions.Asynchronous | FileOptions.RandomAccess
            );

        public async ValueTask<int> ReadAsync(
            byte[] buffer,
            long offset,
            CancellationToken cancellationToken
        )
        {
            int total = 0;
            while (total < buffer.Length)
            {
                int read = await RandomAccess.ReadAsync(
                    _handle,
                    buffer.AsMemory(total),
                    offset + total,
                    cancellationToken
                );
                if (read == 0)
                {
                    break;
                }

                total += read;
            }

            return total;
        }

        public void Dispose() => _handle.Dispose();
    }
}
