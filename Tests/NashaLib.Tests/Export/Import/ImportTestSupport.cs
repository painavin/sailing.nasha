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
using NashaLib.People;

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

    private ImportTestArchive(string path, FakeArchive archive)
    {
        Path = path;
        Archive = archive;
    }

    // The archive file (a placeholder on disk; its rows are in memory).
    public string Path { get; }

    public FakeArchive Archive { get; }

    public ArchiveFileManifest Manifest => Archive.Manifest!;

    public static ImportTestArchive Create(
        IReadOnlyDictionary<string, string[]> documents,
        IReadOnlyList<TestFile>? files = null,
        string vessel = "nasha",
        string exportedFrom = "prod",
        IReadOnlyList<ArchiveSettingRow>? settings = null,
        IReadOnlyList<AuditRecord>? audit = null
    )
    {
        string path = System.IO.Path.Combine(
            System.IO.Path.GetTempPath(),
            $"nasha-import-{Guid.NewGuid():N}{ArchiveFileFormat.FileExtension}"
        );
        FakeArchive archive = new();
        ArchiveManifestBuilder builder = new(
            vessel,
            exportedFrom,
            Guid.NewGuid().ToString(),
            Start
        );
        Dictionary<string, ArchiveContainerCount> containers = [];
        foreach ((string container, string[] lines) in documents)
        {
            Dictionary<string, int> types = [];
            foreach (string line in lines)
            {
                JsonElement root = JsonDocument.Parse(line).RootElement;
                string type = root.GetProperty("type").GetString()!;
                types[type] = types.GetValueOrDefault(type) + 1;
                archive.Documents.Add(
                    new ArchiveDocument(
                        container,
                        vessel,
                        root.GetProperty("id").GetString()!,
                        type,
                        ArchiveJson.ForExport(line)
                    )
                );
            }

            containers[container] = new ArchiveContainerCount(
                lines.Length,
                types
            );
        }

        builder.SetDocuments(
            new ArchiveDocumentsCount(containers, new Dictionary<string, int>())
        );
        long bytes = 0;
        foreach (TestFile file in files ?? [])
        {
            byte[] content = Encoding.UTF8.GetBytes(file.Text);
            archive.Files[(file.Container, file.Name)] = (
                new ArchiveFileInfo(
                    file.Container,
                    file.Name,
                    file.ContentType,
                    new Dictionary<string, string>(),
                    content.Length,
                    ArchiveJson.Sha256Hex(content)
                ),
                content
            );
            bytes += content.Length;
        }

        builder.SetFiles(new ArchiveFilesCount(archive.Files.Count, bytes));
        if (settings is not null)
        {
            archive.Settings.AddRange(settings);
            builder.SetSettings(new ArchiveSettingsCount(settings.Count));
        }

        if (audit is not null)
        {
            archive.Audit.AddRange(audit);
            builder.SetAudit(
                new ArchiveAuditCount(
                    audit.Count,
                    audit.Count == 0 ? null : audit.Min(r => r.Entry.At),
                    audit.Count == 0 ? null : audit.Max(r => r.Entry.At)
                )
            );
        }

        archive.Manifest = builder.Build(Start.AddMinutes(6));
        File.WriteAllText(path, "archive");
        InMemoryArchiveFiles.Shared.Archives[path] = archive;
        return new ImportTestArchive(path, archive);
    }

    public void Dispose()
    {
        InMemoryArchiveFiles.Shared.Archives.Remove(Path, out _);
        if (File.Exists(Path))
        {
            File.Delete(Path);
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

// The tenant side of an import: accounts by email, created disabled.
internal sealed class FakeImportAccounts : IImportAccounts
{
    public string TenantName { get; set; } = "Test tenant";

    public List<ImportAccount> Accounts { get; } = [];

    public List<(string Email, string Name)> Created { get; } = [];

    // Creating the nth account (1-based) throws.
    public int FailOnCreate { get; set; }

    public Task<ImportAccountList> ListAsync(
        CancellationToken cancellationToken
    ) => Task.FromResult(new ImportAccountList(TenantName, [.. Accounts]));

    public Task<string> CreateDisabledAsync(
        string email,
        string displayName,
        CancellationToken cancellationToken
    )
    {
        if (Created.Count + 1 == FailOnCreate)
        {
            throw new ImportAccountsException("The tenant said no.");
        }

        Created.Add((email, displayName));
        string id = $"dddddddd-0000-4000-8000-{Created.Count:D12}";
        Accounts.Add(new ImportAccount(id, email.ToLowerInvariant(), false));
        return Task.FromResult(id);
    }
}

// A runner over memory targets and the fake blob store.
internal sealed class ImportRig
{
    public ImportRig(bool interactive = true, params string?[] input)
        : this(null, null, null, interactive, input) { }

    public ImportRig(
        IImportAccounts accounts,
        bool interactive = true,
        params string?[] input
    )
        : this(null, accounts, null, interactive, input) { }

    public ImportRig(
        IImportAccounts accounts,
        IPeopleDirectory people,
        bool interactive = true,
        params string?[] input
    )
        : this(null, accounts, people, interactive, input) { }

    public ImportRig(
        IReadOnlyList<IImportDocumentTarget> targets,
        bool interactive = true,
        params string?[] input
    )
        : this(targets, null, null, interactive, input) { }

    public ImportRig(
        IReadOnlyList<IImportDocumentTarget>? targets,
        IImportAccounts? accounts,
        IPeopleDirectory? people,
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
            new AuditPartImporter(
                new Lazy<IAuditImportTarget>(() => AuditTarget ?? Audit),
                new RequestUnitPacer(TimeProvider.System),
                permissions: null
            ),
        ];
        Runner = new ArchiveImportRunner(
            Importers,
            InMemoryArchiveFiles.Shared,
            new ArchiveVerifier(),
            Audit,
            Console,
            new FakeTimeProvider(ImportTestArchive.Start.AddDays(1)),
            people,
            accounts
        );
    }

    public FakeConsole Console { get; }

    public InMemoryAuditLog Audit { get; }

    // Replaces the audit import target (the default is Audit).
    public IAuditImportTarget? AuditTarget { get; set; }

    public FakeExportBlobs Blobs { get; } = new();

    public IReadOnlyDictionary<string, MemoryImportTarget> Targets { get; }

    public IReadOnlyList<IArchiveImporter> Importers { get; }

    public ArchiveImportRunner Runner { get; }

    public string Output => Console.OutWriter.ToString();

    // A context over the archive, for calling an importer's steps directly.
    public static async Task<ImportContext> ContextAsync(
        ImportTestArchive archive
    )
    {
        Result<IArchiveReader> opened =
            await InMemoryArchiveFiles.Shared.OpenAsync(
                archive.Path,
                CancellationToken.None
            );
        return new ImportContext
        {
            Archive = opened.Value,
            Manifest = archive.Manifest,
            SourceName = "prod-nasha",
            TargetVesselId = "nasha",
            Environment = NashaEnvironment.Local,
            Clock = TimeProvider.System,
            Actor = "x",
            Out = TextWriter.Null,
        };
    }

    public Task<Result> RunAsync(
        ImportTestArchive archive,
        bool apply = false,
        bool overwrite = false,
        string? asVessel = null,
        string? personMap = null,
        NashaEnvironment environment = NashaEnvironment.Local
    ) =>
        Runner.RunAsync(
            new ImportRequest(archive.Path, environment)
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
