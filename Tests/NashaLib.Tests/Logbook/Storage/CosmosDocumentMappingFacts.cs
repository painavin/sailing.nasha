/*
 * Module Name
 *
 *      CosmosDocumentMappingFacts.cs
 *
 * Reference
 *
 *      docs/architecture/common/time-and-dates.md section 1
 *      docs/architecture/people/people.md section 1
 *
 * Abstract
 *
 *      How logbook records look in Cosmos: the envelope, string
 *      enums, fixed-width UTC dates that sort as strings, a clean round trip
 *      past Cosmos's own properties, and the delete mark.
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
using NashaLib.Common;
using NashaLib.Logbook;
using Xunit;

namespace NashaLib.Tests;

public class CosmosDocumentMappingFacts
{
    private static readonly DateTimeOffset _at = new(
        2026,
        12,
        8,
        9,
        30,
        0,
        TimeSpan.FromHours(-5)
    );

    private static readonly AuditStamp _stamp = new(
        "creator",
        _at,
        "updater",
        _at.AddMinutes(5)
    );

    private static readonly Project _project = new(
        "p1",
        Vessels.Nasha,
        "Rig check",
        null,
        "Rigging",
        ProjectPriority.High,
        ProjectStatus.Blocked,
        "Waiting on the rigger",
        _at,
        null,
        null,
        new ProjectMoney(1234.56m),
        _stamp
    );

    private static readonly ProjectTask _task = new(
        "t1",
        Vessels.Nasha,
        "p1",
        "Order shackles",
        ProjectTaskStatus.InProgress,
        null,
        "navin",
        null,
        _stamp
    );

    private static readonly ProjectNote _note = new(
        "n1",
        Vessels.Nasha,
        "p1",
        "Mast stepped.",
        _at,
        [
            new NoteAttachment(
                "a1",
                NoteAttachmentKind.Document,
                "receipt.pdf",
                "application/pdf",
                1024,
                true,
                NoteAttachmentStatus.Ready
            ),
        ],
        Role.Editor,
        _stamp
    );

    // What Cosmos adds to every document it returns.
    private static JsonObject AsReturnedByCosmos(JsonObject document)
    {
        JsonObject returned = (JsonObject)document.DeepClone();
        returned["_rid"] = "abc==";
        returned["_self"] = "dbs/abc==/colls/def==/docs/ghi==/";
        returned["_etag"] = "\"00000000-0000-0000-0000-000000000000\"";
        returned["_attachments"] = "attachments/";
        returned["_ts"] = 1_765_000_000;
        return returned;
    }

    [Fact]
    public void AProjectIsItsOwnJsonUnderAnEnvelope()
    {
        JsonObject document = CosmosDocumentMapping.ToDocument(_project);

        Assert.Equal(
            ["id", "type", "projectId"],
            document.Select(property => property.Key).Take(3)
        );
        Assert.Equal("project:p1", (string?)document["id"]);
        Assert.Equal("project", (string?)document["type"]);
        Assert.Equal("p1", (string?)document["projectId"]);
        Assert.Equal(Vessels.Nasha, (string?)document["vesselId"]);
        Assert.Equal("Blocked", (string?)document["status"]);
        Assert.Equal("High", (string?)document["priority"]);
        Assert.Equal(
            new DateTimeOffset(
                2026,
                12,
                8,
                14,
                30,
                0,
                TimeSpan.Zero
            ).ToUnixTimeMilliseconds(),
            (long?)document["startDate"]
        );
        Assert.Equal(1234.56m, (decimal?)document["money"]!["budget"]);
        Assert.Equal(
            new DateTimeOffset(
                2026,
                12,
                8,
                14,
                35,
                0,
                TimeSpan.Zero
            ).ToUnixTimeMilliseconds(),
            (long?)document["stamp"]!["updatedAt"]
        );
        Assert.False(document.ContainsKey("deleting"));
    }

    [Fact]
    public void TasksAndNotesAreKeyedByTheirProject()
    {
        JsonObject task = CosmosDocumentMapping.ToDocument(_task);
        JsonObject note = CosmosDocumentMapping.ToDocument(_note);

        Assert.Equal("task:p1:t1", (string?)task["id"]);
        Assert.Equal("t1", (string?)task["taskId"]);
        Assert.Equal("p1", (string?)task["projectId"]);
        Assert.Equal("InProgress", (string?)task["status"]);
        Assert.Equal("note:p1:n1", (string?)note["id"]);
        Assert.Equal("n1", (string?)note["noteId"]);
        Assert.Equal("Editor", (string?)note["authorRole"]);
        Assert.Equal(
            new DateTimeOffset(
                2026,
                12,
                8,
                14,
                30,
                0,
                TimeSpan.Zero
            ).ToUnixTimeMilliseconds(),
            (long?)note["recordedAt"]
        );
        Assert.Equal("Document", (string?)note["attachments"]![0]!["kind"]);
    }

    [Fact]
    public void RecordsReadBackPastCosmossOwnProperties()
    {
        Assert.Equal(
            _project,
            CosmosDocumentMapping.ToProject(
                AsReturnedByCosmos(CosmosDocumentMapping.ToDocument(_project))
            )
        );
        Assert.Equal(
            _task,
            CosmosDocumentMapping.ToTask(
                AsReturnedByCosmos(CosmosDocumentMapping.ToDocument(_task))
            )
        );

        ProjectNote note = CosmosDocumentMapping.ToNote(
            AsReturnedByCosmos(CosmosDocumentMapping.ToDocument(_note))
        );
        Assert.Equal(
            _note with
            {
                Attachments = [],
            },
            note with
            {
                Attachments = [],
            }
        );
        Assert.Equal(_note.Attachments, note.Attachments);
    }

    [Fact]
    public void ADocumentOfAnotherTypeIsRefused()
    {
        JsonObject task = CosmosDocumentMapping.ToDocument(_task);

        Assert.Throws<InvalidDataException>(() =>
            CosmosDocumentMapping.ToNote(task)
        );
    }

    // A stored date is an int64 of epoch milliseconds, so numeric order is
    // chronological order whatever the offset.
    [Fact]
    public void DatesAreEpochMillisecondsSoTheyOrderAsNumbers()
    {
        DateTimeOffset[] instants = new[]
        {
            new DateTimeOffset(2026, 12, 8, 14, 0, 0, TimeSpan.Zero),
            new DateTimeOffset(2026, 12, 8, 14, 0, 0, 1, TimeSpan.Zero),
            new DateTimeOffset(
                2026,
                12,
                8,
                9,
                0,
                0,
                500,
                TimeSpan.FromHours(-5)
            ),
            new DateTimeOffset(2026, 12, 9, 1, 0, 0, TimeSpan.FromHours(10)),
        };

        List<long> written = instants
            .Select(instant =>
                (long)
                    CosmosDocumentMapping.ToDocument(
                        _note with
                        {
                            RecordedAt = instant,
                        }
                    )["recordedAt"]!
            )
            .ToList();

        Assert.Equal(
            instants.Select(instant => instant.ToUnixTimeMilliseconds()),
            written
        );
        Assert.Equal(
            instants
                .Select((instant, idx) => (instant, idx))
                .OrderBy(pair => pair.instant)
                .Select(pair => pair.idx),
            written
                .Select((milliseconds, idx) => (milliseconds, idx))
                .OrderBy(pair => pair.milliseconds)
                .Select(pair => pair.idx)
        );
    }

    // Documents written before projects had an owner have no assignedTo, and
    // read as no one.
    [Fact]
    public void AnOlderProjectDocumentWithoutAnOwnerReadsAsUnassigned()
    {
        Project owned = _project with
        {
            AssignedTo = "bbbbbbbb-0000-4000-8000-000000000001",
        };
        JsonObject document = AsReturnedByCosmos(
            CosmosDocumentMapping.ToDocument(owned)
        );

        Assert.Equal(owned, CosmosDocumentMapping.ToProject(document));
        document.Remove("assignedTo");
        Assert.Null(CosmosDocumentMapping.ToProject(document).AssignedTo);
    }

    [Fact]
    public void TheDeleteMarkKeepsTheProjectAndWhoseDeleteItIs()
    {
        JsonObject marked = CosmosDocumentMapping.MarkDeleting(
            AsReturnedByCosmos(CosmosDocumentMapping.ToDocument(_project)),
            "\"v1\""
        );

        Assert.True(CosmosDocumentMapping.IsDeleting(marked));
        Assert.Equal(
            "\"v1\"",
            CosmosDocumentMapping.DeleteAuthorisedBy(marked)
        );
        Assert.DoesNotContain(marked, property => property.Key.StartsWith('_'));
        Assert.Equal(_project, CosmosDocumentMapping.ToProject(marked));
        Assert.False(
            CosmosDocumentMapping.IsDeleting(
                CosmosDocumentMapping.ToDocument(_project)
            )
        );
    }

    [Theory]
    [InlineData("0193a5b2c3d47e8f9a0b1c2d3e4f5a6b", true)]
    [InlineData("note-a", true)]
    [InlineData("", false)]
    [InlineData("a/b", false)]
    [InlineData("a\\b", false)]
    [InlineData("a?b", false)]
    [InlineData("a#b", false)]
    [InlineData("a:b", false)]
    [InlineData("a b", false)]
    [InlineData("a\nb", false)]
    public void IdsMustFitInACosmosId(string id, bool valid)
    {
        Assert.Equal(valid, CosmosDocumentMapping.IsValidId(id));
    }

    [Fact]
    public void IdsHaveALengthLimit()
    {
        Assert.True(
            CosmosDocumentMapping.IsValidId(
                new string('a', CosmosDocumentMapping.MaxIdLength)
            )
        );
        Assert.False(
            CosmosDocumentMapping.IsValidId(
                new string('a', CosmosDocumentMapping.MaxIdLength + 1)
            )
        );
    }
}
