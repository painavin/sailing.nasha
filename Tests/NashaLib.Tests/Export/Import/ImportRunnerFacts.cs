/*
 * Module Name
 *
 *      ImportRunnerFacts.cs
 *
 * Reference
 *
 *      docs/architecture/export/export-and-backups.md sections 5, 5.1 and 7
 *
 * Abstract
 *
 *      The import run over memory targets and a fake blob store: dry run,
 *      apply, refusal, overwrite, idempotence, --as-vessel, the verify pass,
 *      the prod confirmation and the audit entry.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NashaLib.Common;
using NashaLib.Export;
using Xunit;

namespace NashaLib.Tests;

public sealed class ImportRunnerFacts
{
    private const string Project =
        """{"id":"project:p1","type":"project","vesselId":"nasha","projectId":"p1","title":"Winch"}""";

    private const string Note =
        """{"id":"note:p1:n1","type":"note","vesselId":"nasha","projectId":"p1","noteId":"n1","text":"Seized"}""";

    private const string Post =
        """{"id":"post:01ARZ3NDEKTSV4RRFFQ69G5FAV","type":"post","vesselId":"nasha","title":"Landfall"}""";

    private const string GpsFix =
        """{"id":"inreach-1:a","type":"gpsFix","vesselId":"nasha","day":"2026-12-01","time":1796083200000,"lat":-41.5,"lon":174.9}""";

    private static Dictionary<string, string[]> Documents() =>
        new() { ["logbook"] = [Project, Note], ["content"] = [Post] };

    [Fact]
    public async Task A_dry_run_reports_and_writes_nothing()
    {
        using ImportTestArchive archive = ImportTestArchive.Create(
            Documents(),
            [new TestFile("media", "nasha/a", "photo")]
        );
        ImportRig rig = new();

        Result result = await rig.RunAsync(archive);

        Assert.True(result.IsSuccess);
        Assert.Equal(0, rig.Targets["logbook"].Count);
        Assert.Equal(0, rig.Blobs.Count);
        Assert.Empty(rig.Audit.Entries);
        Assert.Contains("logbook", rig.Output);
        Assert.Contains(
            "new       2  same       0  different     0",
            rig.Output
        );
        Assert.Contains("Dry run: nothing was written.", rig.Output);
    }

    [Fact]
    public async Task Apply_writes_documents_and_files_and_verifies_with_no_differences()
    {
        using ImportTestArchive archive = ImportTestArchive.Create(
            Documents(),
            [new TestFile("media", "nasha/a", "photo")]
        );
        ImportRig rig = new();

        Result result = await rig.RunAsync(archive, apply: true);

        Assert.True(result.IsSuccess);
        Assert.Equal(2, rig.Targets["logbook"].Count);
        Assert.Equal(1, rig.Targets["content"].Count);
        Assert.Equal("photo", rig.Blobs.TextOf("media", "nasha/a"));
        Assert.Contains(
            "documents: 3 written, 0 left as they were.",
            rig.Output
        );
        Assert.Contains("files: 1 written, 0 left as they were.", rig.Output);
        Assert.Contains("Verify: 0 differences.", rig.Output);
    }

    [Fact]
    public async Task A_second_run_changes_nothing()
    {
        using ImportTestArchive archive = ImportTestArchive.Create(
            Documents(),
            [new TestFile("media", "nasha/a", "photo")]
        );
        ImportRig rig = new();
        await rig.RunAsync(archive, apply: true);
        int uploads = rig.Blobs.Uploads;

        Result second = await rig.RunAsync(archive, apply: true);

        Assert.True(second.IsSuccess);
        Assert.Equal(uploads, rig.Blobs.Uploads);
        Assert.Contains(
            "documents: 0 written, 3 left as they were.",
            rig.Output
        );
    }

    [Fact]
    public async Task A_different_document_refuses_the_whole_import_without_overwrite()
    {
        using ImportTestArchive archive = ImportTestArchive.Create(
            Documents(),
            [new TestFile("media", "nasha/a", "photo")]
        );
        ImportRig rig = new();
        await rig.Targets["logbook"]
            .WriteAsync(
                "nasha",
                [
                    new ExportDocument(
                        "project:p1",
                        "project",
                        Project.Replace("Winch", "Other")
                    ),
                ],
                CancellationToken.None
            );

        Result result = await rig.RunAsync(archive, apply: true);

        Assert.True(result.IsFailure);
        Assert.Contains("1 item(s) in the target differ", result.Error.Message);
        Assert.Contains("different  logbook/project:p1", rig.Output);
        Assert.Equal(1, rig.Targets["logbook"].Count);
        Assert.Equal(0, rig.Targets["content"].Count);
        Assert.Equal(0, rig.Blobs.Count);
    }

    [Fact]
    public async Task Overwrite_lets_the_archive_win_and_never_deletes_anything_else()
    {
        using ImportTestArchive archive = ImportTestArchive.Create(Documents());
        ImportRig rig = new();
        await rig.Targets["logbook"]
            .WriteAsync(
                "nasha",
                [
                    new ExportDocument(
                        "project:p1",
                        "project",
                        Project.Replace("Winch", "Other")
                    ),
                    new ExportDocument(
                        "project:extra",
                        "project",
                        """{"id":"project:extra","type":"project"}"""
                    ),
                ],
                CancellationToken.None
            );

        Result result = await rig.RunAsync(
            archive,
            apply: true,
            overwrite: true
        );

        Assert.True(result.IsSuccess);
        Assert.Equal(3, rig.Targets["logbook"].Count);
        ExportDocument? replaced = await rig.Targets["logbook"]
            .FindAsync("nasha", "project:p1", CancellationToken.None);
        Assert.Contains("Winch", replaced!.Json);
        Assert.Contains("Verify: 0 differences.", rig.Output);
    }

    [Fact]
    public async Task As_vessel_rewrites_the_vessel_the_ids_and_the_media_prefix()
    {
        Dictionary<string, string[]> documents = new()
        {
            ["logbook"] =
            [
                Project,
                """{"id":"segment:nasha:leg:1796740200000","type":"segment","vesselId":"nasha"}""",
                """{"id":"tracking-run:nasha","type":"tracking-run","vesselId":"nasha"}""",
                """{"id":"person:oid-1","type":"person","vesselId":"nasha","objectId":"oid-1"}""",
            ],
        };
        using ImportTestArchive archive = ImportTestArchive.Create(
            documents,
            [
                new TestFile("media", "nasha/aaaa", "photo"),
                new TestFile("raw", "raw/inreach/a.gz", "raw"),
            ]
        );
        ImportRig rig = new();

        Result result = await rig.RunAsync(
            archive,
            apply: true,
            asVessel: "sim"
        );

        Assert.True(result.IsSuccess);
        MemoryImportTarget logbook = rig.Targets["logbook"];
        ExportDocument project = (
            await logbook.FindAsync("sim", "project:p1", CancellationToken.None)
        )!;
        Assert.Contains("\"vesselId\":\"sim\"", project.Json);
        Assert.NotNull(
            await logbook.FindAsync(
                "sim",
                "segment:sim:leg:1796740200000",
                CancellationToken.None
            )
        );
        Assert.NotNull(
            await logbook.FindAsync(
                "sim",
                "tracking-run:sim",
                CancellationToken.None
            )
        );
        Assert.Null(
            await logbook.FindAsync(
                "nasha",
                "project:p1",
                CancellationToken.None
            )
        );
        // People are portal-wide: they stay in the Nasha partition.
        ExportDocument person = (
            await logbook.FindAsync(
                "nasha",
                "person:oid-1",
                CancellationToken.None
            )
        )!;
        Assert.Contains("\"vesselId\":\"nasha\"", person.Json);
        Assert.Equal("photo", rig.Blobs.TextOf("media", "sim/aaaa"));
        Assert.Null(rig.Blobs.TextOf("media", "nasha/aaaa"));
        Assert.Equal("raw", rig.Blobs.TextOf("raw", "raw/inreach/a.gz"));
        Assert.Contains("Verify: 0 differences.", rig.Output);
        Assert.Equal("sim", Assert.Single(rig.Audit.Entries).VesselId);
    }

    [Fact]
    public async Task An_unknown_vessel_is_refused()
    {
        using ImportTestArchive archive = ImportTestArchive.Create(Documents());

        Result result = await new ImportRig().RunAsync(
            archive,
            asVessel: "svnabie"
        );

        Assert.True(result.IsFailure);
        Assert.Equal(ErrorKind.NotFound, result.Error.Kind);
    }

    [Fact]
    public async Task Settings_documents_are_left_out_and_noted()
    {
        Dictionary<string, string[]> documents = new()
        {
            ["logbook"] =
            [
                Project,
                """{"id":"settings:alerts","type":"setting","vesselId":"nasha"}""",
            ],
        };
        using ImportTestArchive archive = ImportTestArchive.Create(documents);
        ImportRig rig = new();

        Result result = await rig.RunAsync(archive, apply: true);

        Assert.True(result.IsSuccess);
        Assert.Equal(1, rig.Targets["logbook"].Count);
        Assert.Contains(
            "1 settings document(s) are left out: the settings part restores them.",
            rig.Output
        );
    }

    [Fact]
    public async Task A_container_outside_the_catalog_refuses_the_archive()
    {
        Dictionary<string, string[]> documents = new()
        {
            ["audit"] = ["""{"id":"a","type":"entry"}"""],
        };
        using ImportTestArchive archive = ImportTestArchive.Create(documents);
        ImportRig rig = new();

        Result result = await rig.RunAsync(archive, apply: true);

        Assert.True(result.IsFailure);
        Assert.Contains("not part of the export catalog", result.Error.Message);
    }

    [Fact]
    public async Task Files_of_an_excluded_blob_container_refuse_the_archive()
    {
        using ImportTestArchive archive = ImportTestArchive.Create(
            Documents(),
            [new TestFile("basemap", "maptiles.pmtiles", "tiles")]
        );
        ImportRig rig = new();

        Result result = await rig.RunAsync(archive, apply: true);

        Assert.True(result.IsFailure);
        Assert.Contains("\"basemap\"", result.Error.Message);
        Assert.Equal(0, rig.Blobs.Count);
        Assert.Equal(0, rig.Targets["logbook"].Count);
    }

    [Fact]
    public async Task A_damaged_file_refuses_the_archive_before_anything_is_planned()
    {
        using ImportTestArchive archive = ImportTestArchive.Create(
            Documents(),
            [new TestFile("media", "nasha/a", "photo")]
        );
        archive.Archive.Integrity = "database disk image is malformed";
        ImportRig rig = new();

        Result result = await rig.RunAsync(archive, apply: true);

        Assert.True(result.IsFailure);
        Assert.Contains("refused with 1 problem(s)", result.Error.Message);
        Assert.Equal(0, rig.Targets["logbook"].Count);
    }

    [Fact]
    public async Task A_failure_after_the_documents_is_repaired_by_a_rerun()
    {
        using ImportTestArchive archive = ImportTestArchive.Create(
            Documents(),
            [new TestFile("media", "nasha/a", "photo")]
        );
        ImportRig rig = new();
        FailingFilesImporter failing = new();
        ArchiveImportRunner broken = new(
            [rig.Importers[0], failing],
            InMemoryArchiveFiles.Shared,
            new ArchiveVerifier(),
            rig.Audit,
            rig.Console,
            new Microsoft.Extensions.Time.Testing.FakeTimeProvider()
        );

        Result first = await broken.RunAsync(
            new ImportRequest(archive.Path, NashaEnvironment.Local)
            {
                Apply = true,
                Actor = "local:tester",
            },
            CancellationToken.None
        );
        Result second = await rig.RunAsync(archive, apply: true);

        Assert.True(first.IsFailure);
        Assert.Contains("Stopped in files", rig.Output);
        Assert.Equal(2, rig.Audit.Entries.Count);
        Assert.Equal(
            ["documents.written=3", "failed=true", "stoppedIn=files"],
            rig.Audit.Entries[0].ChangedFields
        );
        Assert.True(second.IsSuccess);
        Assert.Equal("photo", rig.Blobs.TextOf("media", "nasha/a"));
        Assert.Contains(
            "documents: 0 written, 3 left as they were.",
            rig.Output
        );
        Assert.Contains("Verify: 0 differences.", rig.Output);
    }

    [Fact]
    public async Task Apply_writes_one_import_run_audit_entry_with_counts_only()
    {
        using ImportTestArchive archive = ImportTestArchive.Create(
            Documents(),
            [new TestFile("media", "nasha/a", "photo")]
        );
        ImportRig rig = new();

        await rig.RunAsync(archive, apply: true, asVessel: "sim");

        AuditEntry entry = Assert.Single(rig.Audit.Entries);
        Assert.Equal(AuditActions.ImportRun, entry.Action);
        Assert.Equal("local:tester", entry.Actor);
        Assert.Equal("sim", entry.VesselId);
        Assert.Equal("archive", entry.TargetType);
        Assert.Equal(16, entry.TargetId.Length);
        Assert.Equal(
            ["documents.written=3", "files.written=1", "as-vessel"],
            entry.ChangedFields
        );
    }

    [Fact]
    public async Task Prod_onto_the_real_vessel_needs_a_typed_yes()
    {
        using ImportTestArchive archive = ImportTestArchive.Create(Documents());
        ImportRig refused = new(true, "no");

        Result no = await refused.RunAsync(
            archive,
            apply: true,
            environment: NashaEnvironment.Prod
        );

        Assert.True(no.IsFailure);
        Assert.Equal(ErrorKind.Forbidden, no.Error.Kind);
        Assert.Equal(0, refused.Targets["logbook"].Count);

        ImportRig confirmed = new(true, "yes");
        Result yes = await confirmed.RunAsync(
            archive,
            apply: true,
            environment: NashaEnvironment.Prod
        );

        Assert.True(yes.IsSuccess);
        Assert.Equal(2, confirmed.Targets["logbook"].Count);
        Assert.Contains("Type 'yes' to continue", confirmed.Output);
    }

    [Fact]
    public async Task A_local_archive_onto_prod_is_warned_about_in_the_one_yes_prompt()
    {
        using ImportTestArchive archive = ImportTestArchive.Create(
            Documents(),
            exportedFrom: "local"
        );
        ImportRig rig = new(true, "yes");

        Result accepted = await rig.RunAsync(
            archive,
            apply: true,
            overwrite: true,
            environment: NashaEnvironment.Prod
        );

        Assert.True(accepted.IsSuccess, rig.Output);
        Assert.Equal(1, rig.Console.LinesRead);
        Assert.Contains("archive from \"local\"", rig.Output);
        Assert.Contains("--overwrite ON", rig.Output);
        Assert.Contains("NOT from production", rig.Output);
        Assert.Equal(2, rig.Targets["logbook"].Count);
    }

    [Fact]
    public async Task The_settings_part_on_prod_asks_no_extra_yes()
    {
        string path = System.IO.Path.GetTempFileName();
        try
        {
            ImportRig rig = new(false);
            ArchiveImportRunner runner = new(
                [new RecordingSettingsImporter()],
                InMemoryArchiveFiles.Shared,
                new ArchiveVerifier(),
                rig.Audit,
                rig.Console,
                TimeProvider.System
            );

            Result result = await runner.RunAsync(
                new ImportRequest(path, NashaEnvironment.Prod)
                {
                    Part = "settings",
                    Apply = true,
                    Actor = "owner",
                },
                CancellationToken.None
            );

            Assert.True(result.IsSuccess);
            Assert.Empty(rig.Audit.Entries);
        }
        finally
        {
            System.IO.File.Delete(path);
        }
    }

    [Fact]
    public async Task Prod_with_input_redirected_refuses_to_write()
    {
        using ImportTestArchive archive = ImportTestArchive.Create(Documents());
        ImportRig rig = new(false);

        Result result = await rig.RunAsync(
            archive,
            apply: true,
            environment: NashaEnvironment.Prod
        );

        Assert.True(result.IsFailure);
        Assert.Equal(0, rig.Targets["logbook"].Count);
    }

    [Fact]
    public async Task Prod_onto_another_vessel_still_needs_the_typed_yes_and_a_dry_run_asks_nothing()
    {
        using ImportTestArchive archive = ImportTestArchive.Create(Documents());
        ImportRig refused = new(false);
        ImportRig sim = new(true, "yes");
        ImportRig dry = new(false);

        Result noInput = await refused.RunAsync(
            archive,
            apply: true,
            asVessel: "sim",
            environment: NashaEnvironment.Prod
        );
        Result onSim = await sim.RunAsync(
            archive,
            apply: true,
            asVessel: "sim",
            environment: NashaEnvironment.Prod
        );
        Result dryRun = await dry.RunAsync(
            archive,
            environment: NashaEnvironment.Prod
        );

        Assert.Equal(ErrorKind.Forbidden, noInput.Error?.Kind);
        Assert.Equal(0, refused.Targets["logbook"].Count);
        Assert.True(onSim.IsSuccess, sim.Output);
        Assert.Equal(1, sim.Console.LinesRead);
        Assert.True(dryRun.IsSuccess);
        Assert.Equal(0, dry.Console.LinesRead);
    }

    [Fact]
    public async Task An_archive_from_another_environment_warns()
    {
        using ImportTestArchive archive = ImportTestArchive.Create(Documents());
        ImportRig rig = new();

        await rig.RunAsync(archive);

        Assert.Contains(
            "The archive was exported from \"prod\" but this run is --env local.",
            rig.Output
        );
    }

    [Fact]
    public async Task The_verify_pass_names_a_document_that_is_not_as_archived()
    {
        using ImportTestArchive archive = ImportTestArchive.Create(Documents());
        ImportRig rig = new();
        await rig.RunAsync(archive, apply: true);
        await rig.Targets["logbook"]
            .WriteAsync(
                "nasha",
                [
                    new ExportDocument(
                        "note:p1:n1",
                        "note",
                        Note.Replace("Seized", "Free")
                    ),
                ],
                CancellationToken.None
            );
        ImportContext context = await ImportRig.ContextAsync(archive);

        PartVerifyResult result = await rig.Importers[0]
            .VerifyAppliedAsync(context, CancellationToken.None);

        Assert.False(result.Ok);
        Assert.Equal(
            ["logbook/note:p1:n1 is different in the target"],
            result.Problems
        );
    }

    [Fact]
    public async Task The_verify_pass_ignores_the_run_record_a_live_site_rewrites()
    {
        const string Run =
            """{"id":"tracking-run:nasha","type":"tracking-run","vesselId":"nasha","state":"Idle"}""";
        using ImportTestArchive archive = ImportTestArchive.Create(
            new Dictionary<string, string[]> { ["logbook"] = [Project, Run] },
            []
        );
        ImportRig rig = new();
        await rig.Targets["logbook"]
            .WriteAsync(
                "nasha",
                [
                    new ExportDocument("project:p1", "project", Project),
                    new ExportDocument(
                        "tracking-run:nasha",
                        "tracking-run",
                        Run.Replace("Idle", "Running")
                    ),
                ],
                CancellationToken.None
            );
        ImportContext context = await ImportRig.ContextAsync(archive);

        PartVerifyResult result = await rig.Importers[0]
            .VerifyAppliedAsync(context, CancellationToken.None);

        Assert.True(result.Ok);
        Assert.Empty(result.Problems);
    }

    [Fact]
    public async Task The_verify_pass_names_a_missing_file()
    {
        using ImportTestArchive archive = ImportTestArchive.Create(
            Documents(),
            [new TestFile("media", "nasha/a", "photo")]
        );
        ImportRig rig = new();
        ImportContext context = await ImportRig.ContextAsync(archive);

        PartVerifyResult result = await rig.Importers[1]
            .VerifyAppliedAsync(context, CancellationToken.None);

        Assert.Equal(
            ["media/nasha/a is missing in the target"],
            result.Problems
        );
    }

    [Fact]
    public async Task A_file_that_differs_is_refused_without_overwrite_and_replaced_with_it()
    {
        using ImportTestArchive archive = ImportTestArchive.Create(
            Documents(),
            [new TestFile("media", "nasha/a", "photo")]
        );
        ImportRig rig = new();
        rig.Blobs.Put("media", "nasha/a", "older");

        Result refused = await rig.RunAsync(archive, apply: true);
        Result replaced = await rig.RunAsync(
            archive,
            apply: true,
            overwrite: true
        );

        Assert.True(refused.IsFailure);
        Assert.True(replaced.IsSuccess);
        Assert.Equal("photo", rig.Blobs.TextOf("media", "nasha/a"));
    }

    [Fact]
    public async Task The_settings_part_alone_takes_a_file_not_a_folder()
    {
        string path = System.IO.Path.GetTempFileName();
        try
        {
            ImportRig rig = new();
            ArchiveImportRunner runner = new(
                [new RecordingSettingsImporter()],
                InMemoryArchiveFiles.Shared,
                new ArchiveVerifier(),
                rig.Audit,
                rig.Console,
                TimeProvider.System
            );

            Result result = await runner.RunAsync(
                new ImportRequest(path, NashaEnvironment.Local)
                {
                    Part = "settings",
                    Actor = "local:tester",
                },
                CancellationToken.None
            );

            Assert.True(result.IsSuccess);
            Assert.Contains("settings", rig.Output);
        }
        finally
        {
            System.IO.File.Delete(path);
        }
    }

    private sealed class FakePermissions(BlobWriteCheck answer)
        : IBlobPermissionReader
    {
        public List<string> Asked { get; } = [];

        public Task<BlobWriteCheck> CheckWriteAsync(
            IReadOnlyList<string> containers,
            CancellationToken cancellationToken
        )
        {
            Asked.AddRange(containers);
            return Task.FromResult(answer);
        }
    }

    private static async Task<(
        Result Result,
        ImportRig Rig,
        FakePermissions Permissions
    )> RunWithPermissionsAsync(ImportTestArchive archive, BlobWriteCheck answer)
    {
        ImportRig rig = new();
        FakePermissions permissions = new(answer);
        ArchiveImportRunner runner = new(
            [rig.Importers[0], new FilesImporter(rig.Blobs, permissions)],
            InMemoryArchiveFiles.Shared,
            new ArchiveVerifier(),
            rig.Audit,
            rig.Console,
            new Microsoft.Extensions.Time.Testing.FakeTimeProvider()
        );
        Result result = await runner.RunAsync(
            new ImportRequest(archive.Path, NashaEnvironment.Local)
            {
                Apply = true,
                Actor = "local:tester",
            },
            CancellationToken.None
        );
        return (result, rig, permissions);
    }

    [Fact]
    public async Task A_container_the_account_cannot_write_stops_the_run_before_any_document()
    {
        using ImportTestArchive archive = ImportTestArchive.Create(
            Documents(),
            [new TestFile("media", "nasha/a", "photo")]
        );

        (Result result, ImportRig rig, FakePermissions permissions) =
            await RunWithPermissionsAsync(
                archive,
                new BlobWriteCheck(["media"])
            );

        Assert.Equal(ErrorKind.Forbidden, result.Error!.Kind);
        Assert.Contains("media", result.Error.Message);
        Assert.Contains("blobs/write", result.Error.Message);
        Assert.Equal(["media"], permissions.Asked);
        Assert.Equal(0, rig.Targets["logbook"].Count);
        Assert.Empty(rig.Audit.Entries);
    }

    [Fact]
    public async Task A_writable_container_lets_the_import_through()
    {
        using ImportTestArchive archive = ImportTestArchive.Create(
            Documents(),
            [new TestFile("media", "nasha/a", "photo")]
        );

        (Result result, ImportRig rig, FakePermissions _) =
            await RunWithPermissionsAsync(archive, new BlobWriteCheck([]));

        Assert.True(result.IsSuccess, rig.Output);
        Assert.Equal("photo", rig.Blobs.TextOf("media", "nasha/a"));
    }

    [Fact]
    public async Task Unreadable_permissions_are_noted_and_the_import_goes_on()
    {
        using ImportTestArchive archive = ImportTestArchive.Create(
            Documents(),
            [new TestFile("media", "nasha/a", "photo")]
        );

        (Result result, ImportRig rig, FakePermissions _) =
            await RunWithPermissionsAsync(
                archive,
                new BlobWriteCheck([], Unreadable: true)
            );

        Assert.True(result.IsSuccess, rig.Output);
        Assert.Contains("could not be checked", rig.Output);
    }

    [Fact]
    public async Task Nothing_to_upload_asks_for_no_permissions()
    {
        using ImportTestArchive archive = ImportTestArchive.Create(Documents());

        (Result _, ImportRig _, FakePermissions permissions) =
            await RunWithPermissionsAsync(archive, new BlobWriteCheck(["x"]));

        Assert.Empty(permissions.Asked);
    }

    [Theory]
    [InlineData("*", true)]
    [InlineData("Microsoft.Storage/*", true)]
    [InlineData(
        "Microsoft.Storage/storageAccounts/blobServices/containers/blobs/*",
        true
    )]
    [InlineData(
        "Microsoft.Storage/storageAccounts/blobServices/containers/blobs/write",
        true
    )]
    [InlineData(
        "Microsoft.Storage/storageAccounts/blobServices/containers/blobs/read",
        false
    )]
    [InlineData("microsoft.storage/*/blobs/WRITE", true)]
    public void A_data_action_pattern_matches_with_wildcards(
        string pattern,
        bool matches
    )
    {
        Assert.Equal(
            matches,
            BlobPermissionRules.Matches(
                pattern,
                BlobPermissionRules.WriteAction
            )
        );
    }

    [Fact]
    public void A_not_data_action_in_the_same_permission_takes_the_write_away()
    {
        string[] all = ["Microsoft.Storage/*"];
        string[] none = [];
        string[] denyWrite = [BlobPermissionRules.WriteAction];

        Assert.True(
            BlobPermissionRules.Allows(
                [(all, none)],
                BlobPermissionRules.WriteAction
            )
        );
        Assert.False(
            BlobPermissionRules.Allows(
                [(all, denyWrite)],
                BlobPermissionRules.WriteAction
            )
        );
        Assert.False(
            BlobPermissionRules.Allows([], BlobPermissionRules.WriteAction)
        );
        Assert.True(
            BlobPermissionRules.Allows(
                [(all, denyWrite), (all, none)],
                BlobPermissionRules.WriteAction
            )
        );
    }

    private sealed class FailingFilesImporter : IArchiveImporter
    {
        public string Name => "files";

        public Task<Result<PartImportPlan>> PlanAsync(
            ImportContext context,
            CancellationToken cancellationToken
        ) =>
            Task.FromResult(
                Result.Success(new PartImportPlan("files", [], [], []))
            );

        public Task<Result<PartImportOutcome>> ApplyAsync(
            ImportContext context,
            CancellationToken cancellationToken
        ) =>
            Task.FromResult<Result<PartImportOutcome>>(
                Error.Forbidden("The storage account refused the upload.")
            );

        public Task<PartVerifyResult> VerifyAppliedAsync(
            ImportContext context,
            CancellationToken cancellationToken
        ) => Task.FromResult(new PartVerifyResult("files", true, []));
    }

    private sealed class RecordingSettingsImporter : IArchiveImporter
    {
        public string Name => "settings";

        public Task<Result<PartImportPlan>> PlanAsync(
            ImportContext context,
            CancellationToken cancellationToken
        ) =>
            Task.FromResult(
                Result.Success(
                    new PartImportPlan(
                        "settings",
                        [new PlanCount("keys", 1, 0, 0)],
                        [],
                        []
                    )
                )
            );

        public Task<Result<PartImportOutcome>> ApplyAsync(
            ImportContext context,
            CancellationToken cancellationToken
        ) =>
            Task.FromResult(
                Result.Success(new PartImportOutcome("settings", 1, 0, []))
            );

        public Task<PartVerifyResult> VerifyAppliedAsync(
            ImportContext context,
            CancellationToken cancellationToken
        ) => Task.FromResult(new PartVerifyResult("settings", true, []));
    }
}
