/*
 * Module Name
 *
 *      InventoryExportImportFacts.cs
 *
 * Reference
 *
 *      docs/architecture/export/export-and-backups.md section 12
 *      docs/architecture/inventory/inventory.md section 11
 *
 * Abstract
 *
 *      Spares travel with the logbook container: export, verify and import
 *      through the real services on Local SQLite leave every spare identical.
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
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using Azure.Core;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using NashaLib.Common;
using NashaLib.Export;
using NashaLib.Inventory;
using NashaLib.Logbook;
using Xunit;

namespace NashaLib.Tests;

public sealed class InventoryExportImportFacts
{
    private static readonly DateTimeOffset _now = new(
        2026,
        12,
        28,
        15,
        10,
        0,
        TimeSpan.Zero
    );

    private static CancellationToken None => CancellationToken.None;

    private static ServiceProvider Build(string root, FakeConsole console)
    {
        string key(string name) => $"{StorageOptions.SectionName}:{name}";
        IConfigurationRoot configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(
                new Dictionary<string, string?>
                {
                    [NashaOptions.EnvironmentKey] = "Local",
                    [key(nameof(StorageOptions.Provider))] = "Sqlite",
                    [key(nameof(StorageOptions.SqlitePath))] = Path.Combine(
                        root,
                        "db/nasha.db"
                    ),
                }
            )
            .Build();
        return new ServiceCollection()
            .AddSingleton<INashaConsole>(console)
            .AddNashaLib(configuration)
            .AddSingleton<TokenCredential>(
                new FakeTokenCredential("11111111-1111-1111-1111-111111111111")
            )
            .AddNashaStorage(configuration)
            .AddNashaCommands()
            .AddSingleton(new ServiceIdentity("NashaApp", "1"))
            .BuildServiceProvider(
                new ServiceProviderOptions
                {
                    ValidateOnBuild = true,
                    ValidateScopes = true,
                }
            );
    }

    private static Spare Make(string id, string name) =>
        new(
            id,
            "nasha",
            name,
            "Engines",
            3,
            2,
            new AuditStamp("navin", _now.AddDays(-50), "navin", _now)
        );

    private static async Task SeedAsync(IInventoryStore store)
    {
        List<SpareChange> ten =
        [
            .. Enumerable
                .Range(0, SpareLimits.MaxChanges)
                .Select(changeIdx => new SpareChange(
                    _now.AddHours(-changeIdx),
                    changeIdx % 2 == 0 ? "navin" : "anna",
                    changeIdx % 2 == 0 ? -1 : 2
                )),
        ];
        Spare[] spares =
        [
            Make("s-critical", "Impeller") with
            {
                Critical = true,
                Location = "Port engine bay",
                PartNumber = "PN-0000",
                Fits = "Engines",
                Notes = "Ask for the larger kit.",
            },
            Make("s-tobuy", "Fuel filter") with
            {
                ToBuy = true,
                OnHand = 0,
            },
            Make("s-history", "Anode") with
            {
                LastUsedAt = _now,
                Changes = ten,
            },
        ];
        foreach (Spare spare in spares)
        {
            Assert.True((await store.CreateAsync(spare, None)).IsSuccess);
        }
    }

    // The stored document of each spare, by id: every field as written.
    private static async Task<IReadOnlyList<string>> DocumentsOfAsync(
        ServiceProvider services
    ) =>
        [
            .. (
                await services
                    .GetRequiredService<IInventoryStore>()
                    .ListAsync("nasha", None)
            ).Select(spare =>
                CosmosInventoryStore.ToDocument(spare).ToJsonString()
            ),
        ];

    [Fact]
    public async Task SparesSurviveExportVerifyAndImportUnchanged()
    {
        string root = Path.Combine(
            Path.GetTempPath(),
            $"nasha-spares-{Guid.NewGuid():N}"
        );
        Directory.CreateDirectory(root);
        try
        {
            using ServiceProvider source = Build(
                Path.Combine(root, "a"),
                new FakeConsole(true)
            );
            await SeedAsync(source.GetRequiredService<IInventoryStore>());
            string archive = Path.Combine(root, "archive.sqlite");
            ExportHarness.Succeeded(
                await source
                    .GetRequiredService<ExportCommand>()
                    .RunAsync(
                        ExportHarness.ExportOptionsFor(null, archive),
                        None
                    )
            );
            ExportHarness.Succeeded(
                await source
                    .GetRequiredService<ArchiveVerifyCommand>()
                    .RunAsync(ExportHarness.VerifyOptions(archive), None)
            );
            Result<IArchiveReader> opened = await source
                .GetRequiredService<IArchiveFiles>()
                .OpenAsync(archive, None);
            await using (IArchiveReader reader = opened.Value)
            {
                ArchiveFileManifest manifest = (
                    await reader.ReadManifestAsync(None)
                )!;
                Assert.Equal(
                    3,
                    manifest.Parts.Documents!.Containers.Values.Sum(container =>
                        container.Types.GetValueOrDefault("spare")
                    )
                );
            }

            FakeConsole console = new(true);
            using ServiceProvider target = Build(
                Path.Combine(root, "b"),
                console
            );
            ImportCommand import = target.GetRequiredService<ImportCommand>();
            ExportHarness.Succeeded(
                await import.RunAsync([archive], Options(true), None)
            );

            Assert.Contains("0 differences", console.OutWriter.ToString());
            IReadOnlyList<string> expected = await DocumentsOfAsync(source);
            Assert.Equal(3, expected.Count);
            Assert.Equal(expected, await DocumentsOfAsync(target));
            Spare history = (
                await target
                    .GetRequiredService<IInventoryStore>()
                    .ListAsync("nasha", None)
            ).Single(spare => spare.Id == "s-history");
            Assert.Equal(SpareLimits.MaxChanges, history.Changes.Count);
            Assert.Equal(_now, history.LastUsedAt);
            Assert.Equal(_now, history.Changes[0].At);

            FakeConsole verifyConsole = new(true);
            Result verified = await new VerifyCommand(
                verifyConsole,
                target.GetRequiredService<ILogbookDocuments>()
            ).RunAsync(new VerifyOptions(), None);
            Assert.True(verified.IsSuccess, verifyConsole.OutWriter.ToString());
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task ASpareChangedInTheTargetIsRefusedUntilOverwrite()
    {
        string root = Path.Combine(
            Path.GetTempPath(),
            $"nasha-spares-{Guid.NewGuid():N}"
        );
        Directory.CreateDirectory(root);
        try
        {
            using ServiceProvider source = Build(
                Path.Combine(root, "a"),
                new FakeConsole(true)
            );
            await SeedAsync(source.GetRequiredService<IInventoryStore>());
            string archive = Path.Combine(root, "archive.sqlite");
            ExportHarness.Succeeded(
                await source
                    .GetRequiredService<ExportCommand>()
                    .RunAsync(
                        ExportHarness.ExportOptionsFor(null, archive),
                        None
                    )
            );
            using ServiceProvider target = Build(
                Path.Combine(root, "b"),
                new FakeConsole(true)
            );
            IInventoryStore store =
                target.GetRequiredService<IInventoryStore>();
            await SeedAsync(store);
            await store.UpdateAsync(
                "nasha",
                "s-critical",
                spare => spare with { OnHand = 99 },
                None
            );
            ImportCommand import = target.GetRequiredService<ImportCommand>();

            Result refused = await import.RunAsync(
                [archive],
                Options(true),
                None
            );
            Assert.True(refused.IsFailure);
            Assert.Equal(
                99,
                (await store.ListAsync("nasha", None))
                    .Single(spare => spare.Id == "s-critical")
                    .OnHand
            );

            ExportHarness.Succeeded(
                await import.RunAsync(
                    [archive],
                    Options(true, overwrite: true),
                    None
                )
            );
            Assert.Equal(
                await DocumentsOfAsync(source),
                await DocumentsOfAsync(target)
            );
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    private static ImportCommandOptions Options(
        bool apply,
        bool overwrite = false
    ) =>
        new()
        {
            Environment = NashaEnvironment.Local,
            Apply = apply,
            Overwrite = overwrite,
        };
}
