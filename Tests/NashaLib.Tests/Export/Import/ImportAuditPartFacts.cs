/*
 * Module Name
 *
 *      ImportAuditPartFacts.cs
 *
 * Reference
 *
 *      docs/architecture/export/sqlite-archive.md section 9.3
 *
 * Abstract
 *
 *      The audit part inside the import runner: counts in the import.run
 *      entry, a missing search copy ends the run red, another vessel skips
 *      the part, a bad source name is refused, and the prod prompt names the
 *      audit entries.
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

public sealed class ImportAuditPartFacts
{
    private const string Project =
        """{"id":"project:p1","type":"project","vesselId":"nasha","title":"Winch"}""";

    private static AuditRecord Record(string id, int minute) =>
        new(
            id,
            new AuditEntry(
                ImportTestArchive.Start.AddMinutes(minute),
                "old-1",
                "nasha",
                "project.update",
                "project",
                "p1",
                ["title"]
            )
        );

    private static ImportTestArchive Archive(params AuditRecord[] audit) =>
        ImportTestArchive.Create(
            new Dictionary<string, string[]> { ["logbook"] = [Project] },
            audit: audit
        );

    private sealed class FailingIndex(InMemoryAuditLog inner)
        : IAuditImportTarget
    {
        public Task<IReadOnlySet<string>> ExistingEntryIdsAsync(
            string source,
            string vesselId,
            CancellationToken cancellationToken
        ) => inner.ExistingEntryIdsAsync(source, vesselId, cancellationToken);

        public Task AppendBatchAsync(
            string source,
            IReadOnlyList<AuditRecord> records,
            CancellationToken cancellationToken
        ) => inner.AppendBatchAsync(source, records, cancellationToken);

        public Task<Result> IndexAsync(
            AuditRecord record,
            CancellationToken cancellationToken
        ) => Task.FromResult<Result>(Error.Busy("index down"));
    }

    [Fact]
    public async Task The_audit_is_imported_last_and_its_counts_go_in_import_run()
    {
        using ImportTestArchive archive = Archive(
            Record("e1", 1),
            Record("e2", 2)
        );
        ImportRig rig = new();

        Result result = await rig.RunAsync(archive, apply: true);

        Assert.True(result.IsSuccess, rig.Output);
        Assert.Contains("audit: 2 written, 0 left as they were", rig.Output);
        Assert.Contains("Verify: 0 differences.", rig.Output);
        Assert.True(
            rig.Output.IndexOf("logbook", StringComparison.Ordinal)
                < rig.Output.IndexOf(
                    "audit: 2 written",
                    StringComparison.Ordinal
                )
        );
        AuditEntry run = rig.Audit.Entries.Single(entry =>
            entry.Action == AuditActions.ImportRun
        );
        Assert.Contains("audit.written=2", run.ChangedFields);
        Assert.Contains("audit.skipped=0", run.ChangedFields);
        Assert.Contains("audit.indexMissing=0", run.ChangedFields);
        Assert.Equal(
            1,
            run.ChangedFields.Count(f => f.StartsWith("audit.written"))
        );
        Assert.Equal(
            2,
            rig.Audit.Entries.Count(entry => entry.Actor == "old-1")
        );
    }

    [Fact]
    public async Task A_dry_run_writes_no_audit_and_names_the_source()
    {
        using ImportTestArchive archive = Archive(Record("e1", 1));
        ImportRig rig = new();

        Result result = await rig.RunAsync(archive);

        Assert.True(result.IsSuccess, rig.Output);
        Assert.Contains("imported/prod-nasha/nasha", rig.Output);
        Assert.DoesNotContain(rig.Audit.Entries, entry =>
            entry.Actor == "old-1"
        );
    }

    [Fact]
    public async Task A_second_run_skips_what_is_there()
    {
        using ImportTestArchive archive = Archive(Record("e1", 1));
        ImportRig rig = new();
        await rig.RunAsync(archive, apply: true);

        Result again = await rig.RunAsync(archive, apply: true);

        Assert.True(again.IsSuccess, rig.Output);
        Assert.Contains("audit: 0 written, 1 left as they were", rig.Output);
        Assert.Equal(
            1,
            rig.Audit.Entries.Count(entry => entry.Actor == "old-1")
        );
    }

    [Fact]
    public async Task A_missing_search_copy_ends_the_run_red_and_names_reindex()
    {
        using ImportTestArchive archive = Archive(Record("e1", 1));
        ImportRig rig = new() { AuditTarget = null };
        rig.AuditTarget = new FailingIndex(rig.Audit);

        Result result = await rig.RunAsync(archive, apply: true);

        Assert.True(result.IsFailure);
        Assert.Contains("audit reindex --apply", result.Error!.Message);
        AuditEntry run = rig.Audit.Entries.Single(entry =>
            entry.Action == AuditActions.ImportRun
        );
        Assert.Contains("audit.indexMissing=1", run.ChangedFields);
        Assert.Contains("failed=true", run.ChangedFields);
    }

    [Fact]
    public async Task Another_vessel_leaves_the_audit_out_and_says_so()
    {
        using ImportTestArchive archive = Archive(Record("e1", 1));
        ImportRig rig = new();

        Result result = await rig.RunAsync(
            archive,
            apply: true,
            asVessel: "sim"
        );

        Assert.True(result.IsSuccess, rig.Output);
        Assert.Contains("not imported as another vessel", rig.Output);
        Assert.DoesNotContain(rig.Audit.Entries, entry =>
            entry.Actor == "old-1"
        );
    }

    [Theory]
    [InlineData("..")]
    [InlineData("a/b")]
    [InlineData("bad\nname")]
    [InlineData("evil\u202Ename")]
    [InlineData("zero\u200Bwidth")]
    [InlineData(
        "TOOLONG_TOOLONG_TOOLONG_TOOLONG_TOOLONG_TOOLONG_TOOLONG_TOOLONG_X"
    )]
    public async Task A_bad_source_name_is_refused_before_anything_is_written(
        string name
    )
    {
        using ImportTestArchive archive = Archive(Record("e1", 1));
        ImportRig rig = new();

        Result result = await rig.Runner.RunAsync(
            new ImportRequest(archive.Path, NashaEnvironment.Local)
            {
                Apply = true,
                SourceName = name,
                Actor = "local:tester",
            },
            CancellationToken.None
        );

        Assert.True(result.IsFailure);
        Assert.Equal(0, rig.Targets["logbook"].Count);
    }

    [Fact]
    public async Task The_prod_prompt_names_the_audit_entries()
    {
        using ImportTestArchive archive = Archive(
            Record("e1", 1),
            Record("e2", 2)
        );
        ImportRig rig = new(true, "yes");

        Result result = await rig.RunAsync(
            archive,
            apply: true,
            environment: NashaEnvironment.Prod
        );

        Assert.True(result.IsSuccess, rig.Output);
        Assert.Contains(
            "2 audit entries, which can never be removed",
            rig.Output
        );
    }
}
