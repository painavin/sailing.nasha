/*
 * Module Name
 *
 *      SettingsPartFacts.cs
 *
 * Reference
 *
 *      docs/architecture/export/export-and-backups.md section 11
 *
 * Abstract
 *
 *      Facts about the settings part inside an archive folder: settings.json
 *      in the manifest, verify, and the import read back.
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

        public StringWriter Out { get; } = new();

        public ExportContext Export() =>
            new()
            {
                Folder = Folder,
                VesselId = "nasha",
                Environment = NashaEnvironment.Local,
                Clock = TimeProvider.System,
                Actor = "test",
                Out = Out,
            };

        public ImportContext Import(bool apply, PersonMapFile? map = null) =>
            new()
            {
                Folder = Folder,
                Manifest = Manifest(),
                TargetVesselId = "nasha",
                Environment = NashaEnvironment.Local,
                Clock = TimeProvider.System,
                Actor = "test",
                Out = Out,
                Apply = apply,
                PersonMap = map,
            };

        public ArchiveManifest Manifest(ManifestFile? settings = null) =>
            new ArchiveManifestBuilder("nasha", "local", _now).Build(_now) with
            {
                Settings = settings,
            };

        public void Dispose() => Directory.Delete(Folder, recursive: true);
    }

    private static async Task<ManifestFile> ExportAsync(Rig rig)
    {
        ArchiveManifestBuilder builder = new("nasha", "local", _now);
        Result exported = await new SettingsExporter(rig.Transfer).ExportAsync(
            rig.Export(),
            builder,
            CancellationToken.None
        );
        Assert.True(exported.IsSuccess, exported.ToString());
        return builder.Build(_now).Settings!;
    }

    [Fact]
    public async Task TheExportWritesSettingsJsonAndNamesItsHashInTheManifest()
    {
        using Rig rig = new();

        ManifestFile entry = await ExportAsync(rig);

        string path = Path.Combine(rig.Folder, "settings.json");
        Assert.Equal("settings.json", entry.File);
        Assert.Equal(
            ArchiveJson.Sha256Hex(await File.ReadAllBytesAsync(path)),
            entry.Sha256
        );
        Assert.Contains(
            "\"format\": \"nasha-settings\"",
            File.ReadAllText(path)
        );
    }

    [Fact]
    public async Task VerifyAcceptsTheFileAndRefusesAChangedByteOrAMissingFile()
    {
        using Rig rig = new();
        ManifestFile entry = await ExportAsync(rig);
        SettingsExporter exporter = new(rig.Transfer);
        VerifyContext verify = new()
        {
            Folder = rig.Folder,
            Manifest = rig.Manifest(entry),
            Out = rig.Out,
        };

        PartVerifyResult ok = await exporter.VerifyAsync(
            verify,
            CancellationToken.None
        );
        string path = Path.Combine(rig.Folder, "settings.json");
        File.AppendAllText(path, " ");
        PartVerifyResult changed = await exporter.VerifyAsync(
            verify,
            CancellationToken.None
        );
        File.Delete(path);
        PartVerifyResult missing = await exporter.VerifyAsync(
            verify,
            CancellationToken.None
        );

        Assert.True(ok.Ok);
        Assert.False(changed.Ok);
        Assert.Contains("SHA-256", changed.Problems.Single());
        Assert.False(missing.Ok);
        Assert.Contains("missing", missing.Problems.Single());
    }

    [Fact]
    public async Task TheImportReadsSettingsJsonFromTheArchiveAndApplyWritesOnlyItsKeys()
    {
        using Rig rig = new();
        await ExportAsync(rig);
        string path = Path.Combine(rig.Folder, "settings.json");
        JsonNode root = JsonNode.Parse(File.ReadAllText(path))!;
        SetValue(root, Page, JsonValue.Create(55));
        File.WriteAllText(path, root.ToJsonString());
        SettingsImporter importer = new(rig.Transfer);

        Result<PartImportPlan> plan = await importer.PlanAsync(
            rig.Import(apply: false),
            CancellationToken.None
        );
        Result<PartImportOutcome> applied = await importer.ApplyAsync(
            rig.Import(apply: true),
            CancellationToken.None
        );
        PartVerifyResult after = await importer.VerifyAppliedAsync(
            rig.Import(apply: true),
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
    public async Task APersonMapMovesTheAlertRecipientsOfTheFile()
    {
        using Rig rig = new();
        await ExportAsync(rig);
        string path = Path.Combine(rig.Folder, "settings.json");
        JsonNode root = JsonNode.Parse(File.ReadAllText(path))!;
        SetValue(
            root,
            SettingKeys.AlertRecipients,
            new JsonArray(OldPerson, OtherPerson)
        );
        File.WriteAllText(path, root.ToJsonString());
        PersonMapFile map = new(
            PersonMapFormat.Format,
            PersonMapFormat.Version,
            "nasha",
            [new PersonMapEntry(OldPerson, NewPerson, "Anna", null, "email")]
        );
        SettingsImporter importer = new(rig.Transfer);
        ImportContext context = rig.Import(apply: true, map);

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
    public async Task AFileExportedFromAnotherEnvironmentIsANoteNotARefusal()
    {
        using Rig rig = new();
        await ExportAsync(rig);
        string path = Path.Combine(rig.Folder, "settings.json");
        File.WriteAllText(
            path,
            File.ReadAllText(path)
                .Replace("\"local\"", "\"prod\"", StringComparison.Ordinal)
        );

        Result<PartImportPlan> plan = await new SettingsImporter(
            rig.Transfer
        ).PlanAsync(rig.Import(apply: false), CancellationToken.None);

        Assert.True(plan.IsSuccess, plan.ToString());
        Assert.Contains("exported from \"prod\"", plan.Value.Notes.Single());
    }

    [Fact]
    public async Task AMissingSettingsFileIsNotFound()
    {
        using Rig rig = new();

        Result<PartImportPlan> plan = await new SettingsImporter(
            rig.Transfer
        ).PlanAsync(rig.Import(apply: false), CancellationToken.None);

        Assert.Equal(ErrorKind.NotFound, plan.Error!.Kind);
    }

    // The short form of an entry: the key and its value.
    private static void SetValue(JsonNode root, string key, JsonNode value)
    {
        SettingsCatalog.TryGet(key, out SettingDefinition? definition);
        JsonObject areas = root["areas"]!.AsObject();
        JsonObject area =
            areas[definition!.Area] as JsonObject ?? new JsonObject();
        areas[definition.Area] = area;
        JsonObject section =
            area[definition.Section] as JsonObject ?? new JsonObject();
        area[definition.Section] = section;
        section[key] = value;
    }
}
