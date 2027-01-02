/*
 * Module Name
 *
 *      ExportHarness.cs
 *
 * Reference
 *
 *      docs/architecture/export/sqlite-archive.md section 12
 *
 * Abstract
 *
 *      Memory sources, a memory blob store, a fake clock and stand-in
 *      settings part, wired into the export and verify verbs.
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
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using NashaLib.Common;
using NashaLib.Export;
using Xunit.Sdk;

namespace NashaLib.Tests;

internal sealed class StandInPart(string name) : IArchiveExporter
{
    public string Name => name;

    public async Task<Result> ExportAsync(
        ExportContext context,
        ArchiveManifestBuilder manifest,
        CancellationToken cancellationToken
    )
    {
        if (name != ArchivePartNames.Settings)
        {
            return Result.Success();
        }

        if (context.Archive is null)
        {
            await File.WriteAllTextAsync(
                context.SettingsPath!,
                "{\"format\":\"nasha-settings\"}\n",
                cancellationToken
            );
            return Result.Success();
        }

        await context.Archive.AddSettingsAsync(
            [new ArchiveSettingRow("Nasha:Test", "{\"value\":1}")],
            cancellationToken
        );
        manifest.SetSettings(new ArchiveSettingsCount(1));
        return Result.Success();
    }
}

// A part that fails, to leave an unfinished file.
internal sealed class FailingPart(string name) : IArchiveExporter
{
    public string Name => name;

    public Task<Result> ExportAsync(
        ExportContext context,
        ArchiveManifestBuilder manifest,
        CancellationToken cancellationToken
    ) => Task.FromResult<Result>(Error.Conflict("The part failed."));
}

internal sealed class ExportHarness : IDisposable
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

    public ExportHarness()
    {
        Folder = Path.Combine(
            Path.GetTempPath(),
            $"nasha-export-{Guid.NewGuid():N}"
        );
        Directory.CreateDirectory(Folder);
        Clock = new FakeTimeProvider(Start);
        foreach (string name in ExportCatalog.Included(CatalogStore.Cosmos))
        {
            Sources[name] = new InMemoryExportDocumentSource(name);
        }

        Discovery = new FixedExportContainerDiscovery(
            [.. ExportCatalog.Included(CatalogStore.Cosmos)],
            [.. ExportCatalog.Included(CatalogStore.Blob)]
        );
    }

    public string Folder { get; }

    public FakeTimeProvider Clock { get; }

    public FakeConsole Console { get; } = new(true);

    public InMemoryAuditLog Audit { get; } = new();

    public Dictionary<string, InMemoryExportDocumentSource> Sources { get; } =
    [];

    public InMemoryExportBlobs Blobs { get; } = new();

    public IExportContainerDiscovery Discovery { get; set; }

    public InMemoryArchiveFiles Files { get; } = new();

    public List<IArchiveExporter> ExtraParts { get; } =
    [new StandInPart(ArchivePartNames.Settings)];

    public string Out(string name) => Path.Combine(Folder, name);

    // An archive file: the name with the extension the real files carry.
    public string ArchivePath(string name) =>
        Out(name) + ArchiveFileFormat.FileExtension;

    public IEnumerable<IArchiveExporter> Exporters() =>
        new IArchiveExporter[]
        {
            new DocumentsExporter(Sources.Values),
            new FilesExporter(Blobs),
            new AuditPartExporter(new Lazy<IAuditRecordSource>(() => Audit)),
        }.Concat(ExtraParts);

    public ExportCommand ExportCommand() =>
        new(
            Files,
            Exporters(),
            Discovery,
            Audit,
            Console,
            Clock,
            Options.Create(
                new NashaOptions { Environment = NashaEnvironment.Local }
            ),
            Options.Create(new ProductionGuardOptions()),
            Options.Create(new StorageOptions { Provider = "Sqlite" })
        );

    public ArchiveVerifyCommand VerifyCommand() =>
        new(Files, new ArchiveVerifier(), Console);

    public Task<Result> ExportAsync(
        string? part = null,
        string name = "archive"
    ) =>
        ExportCommand()
            .RunAsync(
                new ExportCommandOptions
                {
                    Part = part,
                    Out =
                        part == ArchivePartNames.Settings
                            ? Out(name)
                            : ArchivePath(name),
                    Environment = NashaEnvironment.Local,
                },
                CancellationToken.None
            );

    public async Task<string> ExportAllAsync(string name = "archive")
    {
        Succeeded(await ExportAsync(null, name));
        return ArchivePath(name);
    }

    public static ExportCommandOptions ExportOptionsFor(
        string? part,
        string path
    ) =>
        new()
        {
            Part = part,
            Out = path,
            Environment = NashaEnvironment.Local,
        };

    public static VerifyCommandOptions VerifyOptions(string path) =>
        new() { File = path };

    public static void Succeeded(Result result)
    {
        if (result.IsFailure)
        {
            throw new XunitException(
                $"Expected success, got {result.Error.Kind}: {result.Error.Message}"
            );
        }
    }

    public void Doc(string container, string id, string type, string extra = "")
    {
        string vessel = ArchiveFileFormat.DefaultVessel;
        Sources[container]
            .Add(
                vessel,
                $"{{\"id\":\"{id}\",\"type\":\"{type}\",\"vesselId\":\"{vessel}\"{extra}}}"
            );
    }

    public void Dispose()
    {
        if (Directory.Exists(Folder))
        {
            Directory.Delete(Folder, recursive: true);
        }
    }
}
