/*
 * Module Name
 *
 *      ImportTestSupport.cs
 *
 * Reference
 *
 *      docs/architecture/export/export-and-backups.md section 12
 *
 * Abstract
 *
 *      Test helpers for the import: an archive written by hand with the
 *      contract, a fake blob store, and a runner over memory targets.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using NashaLib.Common;
using NashaLib.Export;

namespace NashaLib.Tests;

internal sealed record TestFile(
    string Container,
    string Name,
    string Text,
    string? ContentType = "image/jpeg"
);

internal sealed class ImportTestArchive : IDisposable
{
    public static readonly DateTimeOffset Start = new(
        2026,
        12,
        25,
        10,
        15,
        0,
        TimeSpan.Zero
    );

    private ImportTestArchive(string folder)
    {
        Folder = folder;
    }

    public string Folder { get; }

    public ArchiveManifest Manifest { get; private set; } = null!;

    public static ImportTestArchive Create(
        IReadOnlyDictionary<string, string[]> documents,
        IReadOnlyList<TestFile>? files = null,
        string vessel = "nasha",
        string exportedFrom = "prod",
        string? settingsText = null
    )
    {
        string folder = Path.Combine(
            Path.GetTempPath(),
            $"nasha-import-{Guid.NewGuid():N}"
        );
        Directory.CreateDirectory(Path.Combine(folder, "data"));
        ArchiveManifestBuilder builder = new(vessel, exportedFrom, Start);
        foreach ((string container, string[] lines) in documents)
        {
            string path = Path.Combine(
                folder,
                ArchiveFormat.DataFile(container)
            );
            File.WriteAllText(
                path,
                string.Concat(
                    lines.Select(line => ArchiveJson.ForExport(line) + "\n")
                )
            );
            Dictionary<string, int> types = lines
                .GroupBy(line =>
                    JsonDocument
                        .Parse(line)
                        .RootElement.GetProperty("type")
                        .GetString()!
                )
                .ToDictionary(group => group.Key, group => group.Count());
            builder.AddContainer(
                container,
                new ManifestContainer(
                    ArchiveFormat.DataFile(container),
                    lines.Length,
                    ArchiveJson.Sha256Hex(File.ReadAllBytes(path)),
                    types
                )
            );
        }

        List<FilesIndexEntry> index = [];
        foreach (
            TestFile file in (files ?? [])
                .OrderBy(file => file.Container, StringComparer.Ordinal)
                .ThenBy(file => file.Name, StringComparer.Ordinal)
        )
        {
            byte[] bytes = Encoding.UTF8.GetBytes(file.Text);
            string path = Path.Combine(
                folder,
                ArchiveFormat.FilePath(file.Container, file.Name)
            );
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllBytes(path, bytes);
            index.Add(
                new FilesIndexEntry(
                    file.Container,
                    file.Name,
                    bytes.Length,
                    ArchiveJson.Sha256Hex(bytes),
                    file.ContentType,
                    new Dictionary<string, string>()
                )
            );
        }

        byte[] indexBytes = Encoding.UTF8.GetBytes(
            JsonSerializer.Serialize(index, ArchiveJson.Options) + "\n"
        );
        File.WriteAllBytes(
            Path.Combine(folder, ArchiveFormat.FilesIndexFile),
            indexBytes
        );
        builder.SetFiles(
            new ManifestFiles(
                index.Count,
                index.Sum(entry => entry.Size),
                ArchiveFormat.FilesIndexFile,
                ArchiveJson.Sha256Hex(indexBytes)
            )
        );
        if (settingsText is not null)
        {
            byte[] settings = Encoding.UTF8.GetBytes(settingsText);
            File.WriteAllBytes(
                Path.Combine(folder, ArchiveFormat.SettingsFile),
                settings
            );
            builder.SetSettings(
                new ManifestFile(
                    ArchiveFormat.SettingsFile,
                    ArchiveJson.Sha256Hex(settings)
                )
            );
        }

        ArchiveManifest manifest = builder.Build(Start.AddMinutes(6));
        File.WriteAllText(
            Path.Combine(folder, ArchiveFormat.ManifestFile),
            JsonSerializer.Serialize(manifest, ArchiveJson.Options) + "\n"
        );
        return new ImportTestArchive(folder) { Manifest = manifest };
    }

    public void Dispose()
    {
        if (Directory.Exists(Folder))
        {
            Directory.Delete(Folder, recursive: true);
        }
    }
}

internal class FakeExportBlobs : IExportBlobs
{
    private readonly ConcurrentDictionary<
        (string, string),
        (ExportBlob Blob, byte[] Bytes)
    > _blobs = new();

    public int Uploads { get; private set; }

    public int Count => _blobs.Count;

    public void Put(string container, string name, string text) =>
        _blobs[(container, name)] = (
            new ExportBlob(
                container,
                name,
                Encoding.UTF8.GetByteCount(text),
                null,
                new Dictionary<string, string>()
            ),
            Encoding.UTF8.GetBytes(text)
        );

    public string? TextOf(string container, string name) =>
        _blobs.TryGetValue(
            (container, name),
            out (ExportBlob Blob, byte[] Bytes) found
        )
            ? Encoding.UTF8.GetString(found.Bytes)
            : null;

    public async IAsyncEnumerable<ExportBlob> ListAsync(
        string container,
        [EnumeratorCancellation] CancellationToken cancellationToken
    )
    {
        foreach (
            ExportBlob blob in _blobs
                .Where(pair => pair.Key.Item1 == container)
                .Select(pair => pair.Value.Blob)
        )
        {
            yield return blob;
        }

        await Task.CompletedTask;
    }

    public Task<Stream> OpenReadAsync(
        ExportBlob blob,
        CancellationToken cancellationToken
    ) =>
        Task.FromResult<Stream>(
            new MemoryStream(_blobs[(blob.Container, blob.Name)].Bytes)
        );

    public Task<ExportBlob?> FindAsync(
        string container,
        string name,
        CancellationToken cancellationToken
    ) =>
        Task.FromResult(
            _blobs.TryGetValue(
                (container, name),
                out (ExportBlob Blob, byte[] Bytes) found
            )
                ? found.Blob
                : null
        );

    public async Task UploadAsync(
        ExportBlob blob,
        Stream content,
        CancellationToken cancellationToken
    )
    {
        using MemoryStream copy = new();
        await content.CopyToAsync(copy, cancellationToken);
        _blobs[(blob.Container, blob.Name)] = (blob, copy.ToArray());
        Uploads++;
    }

    public Task<string> HashAsync(
        ExportBlob blob,
        CancellationToken cancellationToken
    ) =>
        Task.FromResult(
            ArchiveJson.Sha256Hex(_blobs[(blob.Container, blob.Name)].Bytes)
        );
}

// A runner over memory targets and the fake blob store.
internal sealed class ImportRig
{
    public ImportRig(bool interactive = true, params string?[] input)
        : this(null, interactive, input) { }

    public ImportRig(
        IReadOnlyList<IImportDocumentTarget>? targets,
        bool interactive = true,
        params string?[] input
    )
    {
        Console = new FakeConsole(interactive, input);
        Audit = new InMemoryAuditLog();
        Targets = ImportTargetFactory.Containers.ToDictionary(
            name => name,
            name => new MemoryImportTarget(name)
        );
        Importers =
        [
            new DocumentsImporter(
                targets ?? [.. Targets.Values.Cast<IImportDocumentTarget>()]
            ),
            new FilesImporter(Blobs),
        ];
        Runner = new ArchiveImportRunner(
            Importers,
            Audit,
            Console,
            new FakeTimeProvider(ImportTestArchive.Start.AddDays(1))
        );
    }

    public FakeConsole Console { get; }

    public InMemoryAuditLog Audit { get; }

    public FakeExportBlobs Blobs { get; } = new();

    public IReadOnlyDictionary<string, MemoryImportTarget> Targets { get; }

    public IReadOnlyList<IArchiveImporter> Importers { get; }

    public ArchiveImportRunner Runner { get; }

    public string Output => Console.OutWriter.ToString();

    public Task<Result> RunAsync(
        ImportTestArchive archive,
        bool apply = false,
        bool overwrite = false,
        string? asVessel = null,
        string? personMap = null,
        NashaEnvironment environment = NashaEnvironment.Local
    ) =>
        Runner.RunAsync(
            new ImportRequest(archive.Folder, environment)
            {
                Apply = apply,
                Overwrite = overwrite,
                AsVessel = asVessel,
                PersonMapPath = personMap,
                Actor = "local:tester",
            },
            CancellationToken.None
        );
}
