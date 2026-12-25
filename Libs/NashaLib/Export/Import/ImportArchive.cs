/*
 * Module Name
 *
 *      ImportArchive.cs
 *
 * Reference
 *
 *      docs/architecture/export/export-and-backups.md section 5
 *
 * Abstract
 *
 *      Reads an archive folder for the import: the manifest, its hashes, the documents and the files index.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using NashaLib.Common;

namespace NashaLib.Export;

internal static class ImportArchive
{
    // At most this many problems are listed; the rest are counted.
    private const int MaxProblems = 20;

    // Every hash and count in the manifest, checked before anything is read
    // into the target. Empty when the archive is whole.
    public static async Task<IReadOnlyList<string>> CheckAsync(
        string folder,
        ArchiveManifest manifest,
        CancellationToken cancellationToken
    )
    {
        List<string> problems = [];
        foreach (
            (string name, ManifestContainer container) in manifest.Containers
        )
        {
            string path = Path.Combine(folder, container.File);
            string? problem = await CheckFileAsync(
                path,
                container.File,
                container.Sha256,
                cancellationToken
            );
            if (problem is null)
            {
                int lines = await CountLinesAsync(path, cancellationToken);
                problem =
                    lines == container.Count
                        ? null
                        : $"{container.File} has {lines} documents, the manifest says {container.Count}";
            }

            AddProblem(problems, problem);
            if (name != Path.GetFileNameWithoutExtension(container.File))
            {
                AddProblem(
                    problems,
                    $"container {name} points at {container.File}"
                );
            }
        }

        // A documents-only archive has no files part: nothing to check.
        AddProblem(
            problems,
            ArchiveFiles.CheckFilesPartPresence(folder, manifest.Files)
        );
        if (manifest.Files.Sha256.Length > 0)
        {
            string indexPath = Path.Combine(folder, manifest.Files.Index);
            string? indexProblem = await CheckFileAsync(
                indexPath,
                manifest.Files.Index,
                manifest.Files.Sha256,
                cancellationToken
            );
            AddProblem(problems, indexProblem);
            if (indexProblem is null)
            {
                Result<IReadOnlyList<FilesIndexEntry>> index =
                    await ReadFilesIndexAsync(
                        folder,
                        manifest,
                        cancellationToken
                    );
                if (index.IsFailure)
                {
                    AddProblem(problems, index.Error.Message);
                }
                else
                {
                    if (index.Value.Count != manifest.Files.Count)
                    {
                        AddProblem(
                            problems,
                            $"the files index has {index.Value.Count} files, the manifest says {manifest.Files.Count}"
                        );
                    }

                    foreach (FilesIndexEntry entry in index.Value)
                    {
                        string filePath = FilePathOf(folder, entry);
                        string? problem = await CheckFileAsync(
                            filePath,
                            ArchiveFormat.FilePath(entry.Container, entry.Name),
                            entry.Sha256,
                            cancellationToken
                        );
                        if (
                            problem is null
                            && new FileInfo(filePath).Length != entry.Size
                        )
                        {
                            problem =
                                $"{ArchiveFormat.FilePath(entry.Container, entry.Name)} is not {entry.Size} bytes";
                        }

                        AddProblem(problems, problem);
                    }
                }
            }
        }

        if (manifest.Settings is { } settings)
        {
            AddProblem(
                problems,
                await CheckFileAsync(
                    Path.Combine(folder, settings.File),
                    settings.File,
                    settings.Sha256,
                    cancellationToken
                )
            );
        }

        return problems;
    }

    public static async Task<
        Result<IReadOnlyList<FilesIndexEntry>>
    > ReadFilesIndexAsync(
        string folder,
        ArchiveManifest manifest,
        CancellationToken cancellationToken
    )
    {
        string path = Path.Combine(folder, manifest.Files.Index);
        if (!File.Exists(path))
        {
            return Result.Success<IReadOnlyList<FilesIndexEntry>>([]);
        }

        try
        {
            await using FileStream stream = File.OpenRead(path);
            List<FilesIndexEntry>? entries =
                await JsonSerializer.DeserializeAsync<List<FilesIndexEntry>>(
                    stream,
                    ArchiveJson.Options,
                    cancellationToken
                );
            foreach (FilesIndexEntry entry in entries ?? [])
            {
                if (
                    ArchiveFiles.UnsafeBlobName(entry.Name) is not null
                    || entry.Container.Length == 0
                    || entry.Container.Contains('/')
                    || entry.Container.Contains('\\')
                    || entry.Container is "." or ".."
                )
                {
                    return Error.Validation(
                        $"The files index names an unsafe path: {entry.Container}/{entry.Name}."
                    );
                }
            }

            return Result.Success<IReadOnlyList<FilesIndexEntry>>(
                entries ?? []
            );
        }
        catch (JsonException exception)
        {
            return Error.Validation(
                $"The files index cannot be read: {exception.Message}"
            );
        }
    }

    public static string FilePathOf(string folder, FilesIndexEntry entry) =>
        Path.Combine(
            folder,
            ArchiveFormat.FilePath(entry.Container, entry.Name)
        );

    public static async IAsyncEnumerable<ExportDocument> ReadDocumentsAsync(
        string folder,
        ManifestContainer container,
        [EnumeratorCancellation] CancellationToken cancellationToken
    )
    {
        using StreamReader reader = new(
            Path.Combine(folder, container.File),
            Encoding.UTF8
        );
        while (await reader.ReadLineAsync(cancellationToken) is { } line)
        {
            if (line.Length == 0)
            {
                continue;
            }

            JsonObject document =
                JsonNode.Parse(line) as JsonObject
                ?? throw new JsonException(
                    $"A line of {container.File} is not a JSON object."
                );
            yield return new ExportDocument(
                (string?)document["id"]
                    ?? throw new JsonException(
                        $"A document of {container.File} has no id."
                    ),
                (string?)document["type"] ?? string.Empty,
                line
            );
        }
    }

    private static async Task<string?> CheckFileAsync(
        string path,
        string shown,
        string expected,
        CancellationToken cancellationToken
    )
    {
        string? actual = await ArchiveFiles.HashFileAsync(
            path,
            cancellationToken
        );
        if (actual is null)
        {
            return $"{shown} is missing";
        }

        return string.Equals(
            actual,
            expected,
            StringComparison.OrdinalIgnoreCase
        )
            ? null
            : $"{shown} does not match its SHA-256 in the manifest";
    }

    private static async Task<int> CountLinesAsync(
        string path,
        CancellationToken cancellationToken
    )
    {
        int count = 0;
        using StreamReader reader = new(path, Encoding.UTF8);
        while (await reader.ReadLineAsync(cancellationToken) is { } line)
        {
            if (line.Length > 0)
            {
                count++;
            }
        }

        return count;
    }

    private static void AddProblem(List<string> problems, string? problem)
    {
        if (problem is not null && problems.Count <= MaxProblems)
        {
            problems.Add(problem);
        }
    }
}
