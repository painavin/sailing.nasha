/*
 * Module Name
 *
 *      SettingsPartFacts.cs
 *
 * Reference
 *
 *      docs/architecture/export/sqlite-archive.md section 6
 *
 * Abstract
 *
 *      Facts about the settings part inside an archive: the rows and their
 *      count in the manifest, and the import read back.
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
using Microsoft.Extensions.Time.Testing;
using NashaLib.Common;
using NashaLib.Export;
using NashaLib.Settings;
using NashaLib.Tracking;
using Xunit;

namespace NashaLib.Tests;

public sealed class SettingsPartFacts
{
    private const string OldPerson = SubscribedPeople.First;
    private const string NewPerson = SubscribedPeople.Second;
    private const string OtherPerson = SubscribedPeople.Third;
    private const string Page = "Nasha:Logbook:PlannedPageSize";

    private static readonly DateTimeOffset _now = new(
        2026,
        12,
        25,
        10,
        0,
        0,
        TimeSpan.Zero
    );

    private sealed class Rig : IDisposable
    {
        public Rig()
        {
            FakeTimeProvider time = new(_now);
            SettingsReader reader = new(Store, time);
            InMemoryAuditLog audit = new();
            Service = new SettingsService(
                Store,
                reader,
                audit,
                [],
                [],
                time,
                SettingsCatalog.All,
                SubscribedPeople.CheckOver(reader, time),
                new RunLock(new InMemoryProcessRunStore(), audit, time)
            );
            Transfer = new SettingsTransfer(Service);
            Folder = Path.Combine(
                Path.GetTempPath(),
                $"nasha-part-{Guid.NewGuid():N}"
            );
            Directory.CreateDirectory(Folder);
        }

        public InMemorySettingsStore Store { get; } = new();

        public SettingsService Service { get; }

        public SettingsTransfer Transfer { get; }

        public string Folder { get; }

        public InMemoryArchiveFiles Files { get; } = new();

        public StringWriter Out { get; } = new();

        public string ArchivePath => Path.Combine(Folder, "a.sqlite");

        public string FilePath => Path.Combine(Folder, "settings.json");

        // The settings part exported into an archive (its rows).
        public async Task<FakeArchive> ExportAsync()
        {
            await Files.MakeAsync(
                ArchivePath,
                async (writer, builder) =>
                {
                    Result exported = await new SettingsExporter(
                        Transfer
                    ).ExportAsync(
                        new ExportContext
                        {
                            Archive = writer,
                            VesselId = "nasha",
                            Environment = NashaEnvironment.Local,
                            Clock = TimeProvider.System,
                            Actor = "test",
                            Out = Out,
                        },
                        builder,
                        CancellationToken.None
                    );
                    Assert.True(exported.IsSuccess, exported.ToString());
                },
                exportedFrom: "local"
            );
            return Files.Archives[ArchivePath];
        }

        public async Task<ImportContext> ImportAsync(
            bool apply,
            PersonMapFile? map = null
        )
        {
            Result<IArchiveReader> reader = await Files.OpenAsync(
                ArchivePath,
                CancellationToken.None
            );
            return new ImportContext
            {
                Archive = reader.Value,
                Manifest = Files.Archives[ArchivePath].Manifest!,
                SourceName = "local-nasha",
                TargetVesselId = "nasha",
                Environment = NashaEnvironment.Local,
                Clock = TimeProvider.System,
                Actor = "test",
                Out = Out,
                Apply = apply,
                PersonMap = map,
            };
        }

        // The settings part alone, from its own JSON file.
        public ImportContext FileImport(bool apply) =>
            new()
            {
                SettingsPath = FilePath,
                Manifest = new ArchiveManifestBuilder(
                    "nasha",
                    "local",
                    "",
                    _now
                ).Build(_now),
                SourceName = "local-nasha",
                TargetVesselId = "nasha",
                Environment = NashaEnvironment.Local,
                Clock = TimeProvider.System,
                Actor = "test",
                Out = Out,
                Apply = apply,
                OnlyPart = ArchivePartNames.Settings,
            };

        public void Dispose() => Directory.Delete(Folder, recursive: true);
    }

    // Sets the value of one setting in the archive's rows.
    private static void SetRow(FakeArchive archive, string key, JsonNode value)
    {
        int rowIdx = archive.Settings.FindIndex(row => row.Key == key);
        JsonObject entry = JsonNode
            .Parse(archive.Settings[rowIdx].Body)!
            .AsObject();
        entry["value"] = value;
        archive.Settings[rowIdx] = new ArchiveSettingRow(
            key,
            entry.ToJsonString()
        );
    }

    [Fact]
    public async Task TheExportWritesOneRowPerEditableSettingAndCountsThem()
    {
        using Rig rig = new();

        FakeArchive archive = await rig.ExportAsync();

        int editable = SettingsCatalog.All.Count(SettingsFile.IsExportable);
        Assert.Equal(editable, archive.Settings.Count);
        Assert.Equal(editable, archive.Manifest!.Parts.Settings!.Count);
        ArchiveSettingRow row = archive.Settings.Single(found =>
            found.Key == Page
        );
        Assert.True(JsonNode.Parse(row.Body)!.AsObject().ContainsKey("value"));
        Assert.Equal(
            archive
                .Settings.Select(found => found.Key)
                .Order(StringComparer.Ordinal),
            archive.Settings.Select(found => found.Key)
        );
    }

    [Fact]
    public async Task TheExportAloneWritesTheSettingsJsonFileAndNoRows()
    {
        using Rig rig = new();

        Result exported = await new SettingsExporter(rig.Transfer).ExportAsync(
            new ExportContext
            {
                SettingsPath = rig.FilePath,
                VesselId = "nasha",
                Environment = NashaEnvironment.Local,
                Clock = TimeProvider.System,
                Actor = "test",
                Out = rig.Out,
                OnlyPart = ArchivePartNames.Settings,
            },
            new ArchiveManifestBuilder("nasha", "local", "", _now),
            CancellationToken.None
        );

        Assert.True(exported.IsSuccess, exported.ToString());
        Assert.Contains(
            "\"format\": \"nasha-settings\"",
            File.ReadAllText(rig.FilePath)
        );
    }

    [Fact]
    public async Task TheImportReadsTheRowsAndApplyWritesOnlyTheChangedKeys()
    {
        using Rig rig = new();
        FakeArchive archive = await rig.ExportAsync();
        SetRow(archive, Page, JsonValue.Create(55));
        SettingsImporter importer = new(rig.Transfer);

        Result<PartImportPlan> plan = await importer.PlanAsync(
            await rig.ImportAsync(apply: false),
            CancellationToken.None
        );
        Result<PartImportOutcome> applied = await importer.ApplyAsync(
            await rig.ImportAsync(apply: true),
            CancellationToken.None
        );
        PartVerifyResult after = await importer.VerifyAppliedAsync(
            await rig.ImportAsync(apply: true),
            CancellationToken.None
        );

        Assert.True(plan.IsSuccess, plan.ToString());
        PlanCount count = Assert.Single(plan.Value.Counts);
        Assert.Equal(1, count.New);
        Assert.Equal(0, count.Different);
        Assert.True(applied.IsSuccess, applied.ToString());
        Assert.Equal(1, applied.Value.Written);
        Assert.True(after.Ok);
        Assert.Equal(
            55,
            (
                await rig.Service.ReadStoredAsync(
                    SettingsCatalog.All.Single(setting => setting.Key == Page),
                    CancellationToken.None
                )
            ).Value!.GetValue<int>()
        );
    }

    [Fact]
    public async Task ARowForASettingThatDoesNotExistRefusesTheImport()
    {
        using Rig rig = new();
        FakeArchive archive = await rig.ExportAsync();
        archive.Settings.Add(
            new ArchiveSettingRow("Nasha:No:Such", "{\"value\":1}")
        );

        Result<PartImportPlan> plan = await new SettingsImporter(
            rig.Transfer
        ).PlanAsync(
            await rig.ImportAsync(apply: false),
            CancellationToken.None
        );

        Assert.True(plan.IsFailure);
        Assert.Contains("refused with 1 problem", plan.Error!.Message);
        Assert.Contains("does not exist", rig.Out.ToString());
    }

    [Fact]
    public async Task ARowWithNoValueRefusesTheImport()
    {
        using Rig rig = new();
        FakeArchive archive = await rig.ExportAsync();
        archive.Settings[0] = new ArchiveSettingRow(
            archive.Settings[0].Key,
            "{}"
        );

        Result<PartImportPlan> plan = await new SettingsImporter(
            rig.Transfer
        ).PlanAsync(
            await rig.ImportAsync(apply: false),
            CancellationToken.None
        );

        Assert.True(plan.IsFailure);
    }

    [Fact]
    public async Task APersonMapMovesTheAlertRecipientsOfTheRows()
    {
        using Rig rig = new();
        FakeArchive archive = await rig.ExportAsync();
        SetRow(
            archive,
            SettingKeys.AlertRecipients,
            new JsonArray(OldPerson, OtherPerson)
        );
        PersonMapFile map = new(
            PersonMapFormat.Format,
            PersonMapFormat.Version,
            "nasha",
            [new PersonMapEntry(OldPerson, NewPerson, "Anna", null, "email")]
        );
        SettingsImporter importer = new(rig.Transfer);
        ImportContext context = await rig.ImportAsync(apply: true, map);

        Result<PartImportOutcome> applied = await importer.ApplyAsync(
            context,
            CancellationToken.None
        );
        PartVerifyResult after = await importer.VerifyAppliedAsync(
            context,
            CancellationToken.None
        );

        Assert.True(applied.IsSuccess, applied.ToString());
        Assert.True(after.Ok);
        JsonArray stored = (
            await rig.Service.ReadStoredAsync(
                SettingsCatalog.All.Single(setting =>
                    setting.Key == SettingKeys.AlertRecipients
                ),
                CancellationToken.None
            )
        ).Value!.AsArray();
        Assert.Equal(
            [NewPerson, OtherPerson],
            stored.Select(item => item!.GetValue<string>())
        );
    }

    [Fact]
    public async Task AnArchiveExportedFromAnotherEnvironmentIsANoteNotARefusal()
    {
        using Rig rig = new();
        FakeArchive archive = await rig.ExportAsync();
        archive.Manifest = archive.Manifest! with { ExportedFrom = "prod" };

        Result<PartImportPlan> plan = await new SettingsImporter(
            rig.Transfer
        ).PlanAsync(
            await rig.ImportAsync(apply: false),
            CancellationToken.None
        );

        Assert.True(plan.IsSuccess, plan.ToString());
        Assert.Contains("exported from \"prod\"", plan.Value.Notes.Single());
    }

    [Fact]
    public async Task TheSettingsFileAloneIsReadFromItsPath()
    {
        using Rig rig = new();
        await new SettingsExporter(rig.Transfer).ExportAsync(
            new ExportContext
            {
                SettingsPath = rig.FilePath,
                VesselId = "nasha",
                Environment = NashaEnvironment.Local,
                Clock = TimeProvider.System,
                Actor = "test",
                Out = rig.Out,
                OnlyPart = ArchivePartNames.Settings,
            },
            new ArchiveManifestBuilder("nasha", "local", "", _now),
            CancellationToken.None
        );

        Result<PartImportPlan> plan = await new SettingsImporter(
            rig.Transfer
        ).PlanAsync(rig.FileImport(apply: false), CancellationToken.None);

        Assert.True(plan.IsSuccess, plan.ToString());
        Assert.Equal(0, Assert.Single(plan.Value.Counts).New);
    }

    [Fact]
    public async Task AMissingSettingsFileIsNotFound()
    {
        using Rig rig = new();

        Result<PartImportPlan> plan = await new SettingsImporter(
            rig.Transfer
        ).PlanAsync(rig.FileImport(apply: false), CancellationToken.None);

        Assert.Equal(ErrorKind.NotFound, plan.Error!.Kind);
    }
}
