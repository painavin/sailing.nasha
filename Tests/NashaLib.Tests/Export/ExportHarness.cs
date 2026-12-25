/*
 * Module Name
 *
 *      ExportHarness.cs
 *
 * Reference
 *
 *      docs/architecture/export/export-and-backups.md section 12
 *
 * Abstract
 *
 *      Memory sources, a memory blob store, a fake clock and stand-in
 *      settings and people parts, wired into the export and verify verbs.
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
        if (name == ArchivePartNames.Settings)
        {
            string path = context.OnlyPart is null
                ? Path.Combine(context.Folder, ArchiveFormat.SettingsFile)
                : context.Folder;
            await File.WriteAllTextAsync(
                path,
                "{\"format\":\"nasha-settings\"}\n",
                cancellationToken
            );
            if (context.OnlyPart is null)
            {
                manifest.SetSettings(
                    new ManifestFile(
                        ArchiveFormat.SettingsFile,
                        (
                            await ArchiveFiles.HashFileAsync(
                                path,
                                cancellationToken
                            )
                        )!
                    )
                );
            }

            return Result.Success();
        }

        string people = Path.Combine(
            context.Folder,
            ArchiveFormat.PeopleFolder,
            "people.json"
        );
        Directory.CreateDirectory(Path.GetDirectoryName(people)!);
        await File.WriteAllTextAsync(people, "[]\n", cancellationToken);
        manifest.AddPeopleFile(
            "people/people.json",
            new ManifestFile(
                "people/people.json",
                (await ArchiveFiles.HashFileAsync(people, cancellationToken))!
            )
        );
        return Result.Success();
    }

    public Task<PartVerifyResult> VerifyAsync(
        VerifyContext context,
        CancellationToken cancellationToken
    ) => Task.FromResult(new PartVerifyResult(name, true, []));
}

// A part that fails, to leave an unfinished folder.
internal sealed class FailingPart(string name) : IArchiveExporter
{
    public string Name => name;

    public Task<Result> ExportAsync(
        ExportContext context,
        ArchiveManifestBuilder manifest,
        CancellationToken cancellationToken
    ) => Task.FromResult<Result>(Error.Conflict("The part failed."));

    public Task<PartVerifyResult> VerifyAsync(
        VerifyContext context,
        CancellationToken cancellationToken
    ) => Task.FromResult(new PartVerifyResult(name, true, []));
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

    public List<IArchiveExporter> ExtraParts { get; } =
    [
        new StandInPart(ArchivePartNames.Settings),
        new StandInPart(ArchivePartNames.People),
    ];

    public string Out(string name) => Path.Combine(Folder, name);

    public IEnumerable<IArchiveExporter> Exporters() =>
        new IArchiveExporter[]
        {
            new DocumentsExporter(Sources.Values),
            new FilesExporter(Blobs),
        }.Concat(ExtraParts);

    public ExportCommand ExportCommand() =>
        new(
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

    public ArchiveVerifyCommand VerifyCommand() => new(Exporters(), Console);

    public Task<Result> ExportAsync(
        string? part = null,
        string name = "archive"
    ) =>
        ExportCommand()
            .RunAsync(part, Out(name), false, CancellationToken.None);

    public async Task<string> ExportAllAsync(string name = "archive")
    {
        Succeeded(await ExportAsync(null, name));
        return Out(name);
    }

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
        string vessel = ArchiveFormat.DefaultVessel;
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
