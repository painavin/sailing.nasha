/*
 * Module Name
 *
 *      ImportPersonFieldFacts.cs
 *
 * Reference
 *
 *      docs/architecture/export/sqlite-archive.md section 7.2
 *
 * Abstract
 *
 *      The person fields belong to the target once a document exists there:
 *      a second run is safe after the people moved, --overwrite keeps the
 *      target's values, and another field still counts as different.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System.Collections.Generic;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using NashaLib.Common;
using NashaLib.Export;
using Xunit;

namespace NashaLib.Tests;

public sealed class ImportPersonFieldFacts
{
    private const string Task =
        """{"id":"task:p1:t1","type":"task","vesselId":"nasha","projectId":"p1","taskId":"t1","title":"Mend","assignedTo":"old-1","stamp":{"createdBy":"old-1","updatedBy":"old-1","createdAt":1,"updatedAt":2}}""";

    private static Dictionary<string, string[]> Documents() =>
        new() { ["logbook"] = [Task] };

    // What reassign-people does at the target: the same document, new ids.
    private static Task MoveTaskAsync(ImportRig rig, string title = "Mend") =>
        rig.Targets["logbook"]
            .WriteAsync(
                "nasha",
                [
                    new ExportDocument(
                        "task:p1:t1",
                        "task",
                        ArchiveJson.ForExport(
                            Task.Replace("old-1", "new-1")
                                .Replace("\"Mend\"", $"\"{title}\"")
                        )
                    ),
                ],
                CancellationToken.None
            );

    private static async Task<JsonObject> StoredAsync(ImportRig rig) =>
        (JsonObject)
            JsonNode.Parse(
                (
                    await rig.Targets["logbook"]
                        .FindAsync(
                            "nasha",
                            "task:p1:t1",
                            CancellationToken.None
                        )
                )!.Json
            )!;

    [Fact]
    public async Task A_second_run_after_the_people_moved_is_all_same()
    {
        using ImportTestArchive archive = ImportTestArchive.Create(Documents());
        ImportRig rig = new();
        await rig.RunAsync(archive, apply: true);
        await MoveTaskAsync(rig);

        Result second = await rig.RunAsync(archive, apply: true);

        Assert.True(second.IsSuccess, rig.Output);
        Assert.Contains(
            "documents: 0 written, 1 left as they were.",
            rig.Output
        );
        Assert.Equal("new-1", (string?)(await StoredAsync(rig))["assignedTo"]);
    }

    [Fact]
    public async Task A_change_in_another_field_is_still_refused_without_overwrite()
    {
        using ImportTestArchive archive = ImportTestArchive.Create(Documents());
        ImportRig rig = new();
        await rig.RunAsync(archive, apply: true);
        await MoveTaskAsync(rig, title: "Edited at the target");

        Result second = await rig.RunAsync(archive, apply: true);

        Assert.True(second.IsFailure);
        Assert.Contains("differ from the archive", second.Error!.Message);
        Assert.Equal(
            "Edited at the target",
            (string?)(await StoredAsync(rig))["title"]
        );
    }

    [Fact]
    public async Task Overwrite_replaces_the_rest_and_keeps_the_targets_people()
    {
        using ImportTestArchive archive = ImportTestArchive.Create(Documents());
        ImportRig rig = new();
        await rig.RunAsync(archive, apply: true);
        await MoveTaskAsync(rig, title: "Edited at the target");

        Result second = await rig.RunAsync(
            archive,
            apply: true,
            overwrite: true
        );

        Assert.True(second.IsSuccess, rig.Output);
        JsonObject stored = await StoredAsync(rig);
        Assert.Equal("Mend", (string?)stored["title"]);
        Assert.Equal("new-1", (string?)stored["assignedTo"]);
        Assert.Equal("new-1", (string?)stored["stamp"]!["createdBy"]);
        Assert.Contains("Verify: 0 differences.", rig.Output);
    }

    [Fact]
    public async Task A_document_new_to_the_target_keeps_the_archives_people()
    {
        using ImportTestArchive archive = ImportTestArchive.Create(Documents());
        ImportRig rig = new();

        await rig.RunAsync(archive, apply: true);

        Assert.Equal("old-1", (string?)(await StoredAsync(rig))["assignedTo"]);
    }
}
