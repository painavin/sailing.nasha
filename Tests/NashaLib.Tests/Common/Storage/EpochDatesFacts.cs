/*
 * Module Name
 *
 *      EpochDatesFacts.cs
 *
 * Reference
 *
 *      docs/architecture/common/time-and-dates.md section 1
 *
 * Abstract
 *
 *      Stored dates are UTC epoch milliseconds and only that form is read; ISO
 *      text is refused naming the document. The converter, the readers of
 *      stored text, the SQLite columns and verify.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Azure.Cosmos;
using Microsoft.Data.Sqlite;
using NashaLib.Common;
using NashaLib.Logbook;
using Xunit;

namespace NashaLib.Tests;

public sealed class StoredDateConverterFacts
{
    private sealed record Sample(DateTimeOffset At, DateTimeOffset? Optional);

    private static readonly DateTimeOffset _at = new(
        2026,
        12,
        8,
        9,
        30,
        15,
        123,
        TimeSpan.FromHours(-5)
    );

    private static string Write(Sample sample) =>
        JsonSerializer.Serialize(sample, StorageJson.Options);

    private static Sample Read(string json) =>
        JsonSerializer.Deserialize<Sample>(json, StorageJson.Options)!;

    [Fact]
    public void ADateIsWrittenAsAnIntegerOfEpochMillisecondsInUtcWhateverItsOffset()
    {
        string json = Write(new Sample(_at, null));

        Assert.Equal(
            $"{{\"at\":{_at.ToUniversalTime().ToUnixTimeMilliseconds()},\"optional\":null}}",
            json
        );
        Assert.Equal(1_796_740_215_123, _at.ToUnixTimeMilliseconds());
    }

    [Fact]
    public void ARoundTripKeepsTheInstantForOffsetsOptionalAndNullDates()
    {
        Sample withOptional = Read(Write(new Sample(_at, _at.AddDays(3))));
        Sample without = Read(Write(new Sample(_at, null)));

        Assert.Equal(_at, withOptional.At);
        Assert.Equal(TimeSpan.Zero, withOptional.At.Offset);
        Assert.Equal(_at.AddDays(3), withOptional.Optional);
        Assert.Null(without.Optional);
    }

    [Fact]
    public void TheEarlierIsoTextIsRefusedAndSaysHowToConvertIt()
    {
        JsonException refused = Assert.Throws<JsonException>(() =>
            Read("{\"at\":\"2026-12-08T14:30:15.1230000Z\",\"optional\":null}")
        );

        Assert.Contains(
            "old ISO text",
            refused.Message,
            StringComparison.Ordinal
        );
        Assert.Contains("$.at", refused.Path, StringComparison.Ordinal);
        Assert.Throws<JsonException>(() =>
            Read(
                "{\"at\":1796740215123,\"optional\":\"2026-12-08T14:30:15.1230000+00:00\"}"
            )
        );
    }

    [Fact]
    public void ADateBeforeTheEpochRoundTrips()
    {
        DateTimeOffset before = new(
            1969,
            12,
            31,
            23,
            59,
            59,
            999,
            TimeSpan.Zero
        );

        Assert.Equal(
            "{\"at\":-1,\"optional\":null}",
            Write(new Sample(before, null))
        );
        Assert.Equal(before, Read(Write(new Sample(before, null))).At);
        Assert.Equal(
            new DateTimeOffset(1900, 1, 1, 0, 0, 0, TimeSpan.Zero),
            Read(
                Write(
                    new Sample(
                        new DateTimeOffset(1900, 1, 1, 0, 0, 0, TimeSpan.Zero),
                        null
                    )
                )
            ).At
        );
    }

    // The one precision lost: ticks below a millisecond, rounded down (also
    // before 1970).
    [Fact]
    public void TicksBelowAMillisecondAreDroppedRoundingDown()
    {
        DateTimeOffset withTicks = _at.AddTicks(4567);
        DateTimeOffset beforeEpoch = DateTimeOffset.UnixEpoch.AddTicks(-1);

        DateTimeOffset back = Read(Write(new Sample(withTicks, null))).At;
        DateTimeOffset backBefore = Read(
            Write(new Sample(beforeEpoch, null))
        ).At;

        Assert.Equal(_at, back);
        Assert.NotEqual(withTicks, back);
        Assert.True(withTicks - back < TimeSpan.FromMilliseconds(1));
        Assert.Equal(DateTimeOffset.UnixEpoch.AddMilliseconds(-1), backBefore);
    }

    [Fact]
    public void ADateThatCannotBeReadFailsLoudly()
    {
        Assert.Throws<JsonException>(() =>
            Read("{\"at\":\"not a date\",\"optional\":null}")
        );
        Assert.ThrowsAny<Exception>(() =>
            Read("{\"at\":1.5,\"optional\":null}")
        );
    }

    [Fact]
    public void AColumnOrNodeHoldsEpochMillisecondsOnlyAndRefusesTextAndGarbage()
    {
        Assert.True(
            StoredInstant.TryParseColumn(
                "1796740215123",
                out DateTimeOffset fromNumber
            )
        );
        Assert.True(
            StoredInstant.TryRead(
                JsonValue.Create(1_796_740_215_123L),
                out DateTimeOffset fromNode
            )
        );

        Assert.Equal([_at, _at], [fromNumber, fromNode]);
        Assert.False(
            StoredInstant.TryParseColumn("2026-12-08T14:30:15.1230000Z", out _)
        );
        Assert.False(
            StoredInstant.TryRead(
                JsonValue.Create("2026-12-08T14:30:15.1230000Z"),
                out _
            )
        );
        Assert.False(StoredInstant.TryParseColumn("garbage", out _));
        Assert.False(StoredInstant.TryRead(JsonValue.Create("garbage"), out _));
        Assert.False(
            StoredInstant.TryRead(JsonValue.Create(long.MaxValue), out _)
        );
        Assert.False(StoredInstant.TryRead(null, out _));
        Assert.False(StoredInstant.IsStoredIso("2026-12-08T14:30:15Z"));
        Assert.True(StoredInstant.IsStoredIso("2026-12-08T14:30:15.1230000Z"));
        Assert.Equal(
            _at,
            StoredInstant.ParseIso("2026-12-08T14:30:15.1230000Z")
        );
    }

    [Fact]
    public void ReadFieldNamesTheDocumentAndFieldOfTextAndSaysItIsOldText()
    {
        InvalidDataException refused =
            Assert.Throws<System.IO.InvalidDataException>(() =>
                StoredInstant.ReadField(
                    JsonValue.Create("2026-12-08T14:30:15.1230000Z"),
                    "note:p1:n1",
                    "recordedAt"
                )
            );

        Assert.Contains(
            "note:p1:n1",
            refused.Message,
            StringComparison.Ordinal
        );
        Assert.Contains(
            "recordedAt",
            refused.Message,
            StringComparison.Ordinal
        );
        Assert.Contains(
            "old ISO text",
            refused.Message,
            StringComparison.Ordinal
        );
        Assert.Null(StoredInstant.ReadField(null, "x", "y"));
        Assert.Equal(
            _at,
            StoredInstant.ReadField(
                JsonValue.Create(1_796_740_215_123L),
                "x",
                "y"
            )
        );
        Assert.DoesNotContain(
            "old ISO text",
            Assert
                .Throws<System.IO.InvalidDataException>(() =>
                    StoredInstant.ReadField(
                        JsonValue.Create("garbage"),
                        "x",
                        "y"
                    )
                )
                .Message,
            StringComparison.Ordinal
        );
    }

    [Fact]
    public void AnAuditEntryIsStillWrittenAsMillisecondsAndALineOfTextIsRefused()
    {
        AuditEntry entry = new(
            _at,
            "actor",
            Vessels.Nasha,
            AuditActions.ProjectUpdate,
            "project",
            "p1",
            ["status"]
        );

        string line = System.Text.Encoding.UTF8.GetString(
            BlobAuditLog.LineFor(entry, "e1")
        );

        Assert.Contains(
            "\"at\":1796740215123,",
            line,
            StringComparison.Ordinal
        );
        Assert.Throws<JsonException>(() =>
            JsonSerializer.Deserialize<AuditEntry>(
                "{\"at\":\"2026-12-08T14:30:15.1230000Z\",\"actor\":\"actor\",\"vesselId\":\"nasha\",\"action\":\"project.update\",\"targetType\":\"project\",\"targetId\":\"p1\",\"changedFields\":[\"status\"]}",
                StorageJson.Options
            )
        );
    }
}

public sealed class StoredDateMappingFacts
{
    [Fact]
    public void AProjectRowReadsNumbersAndAnAbsentCompletedDateAndRefusesText()
    {
        DateTimeOffset updated = new(2026, 12, 8, 10, 0, 0, TimeSpan.Zero);
        JsonObject Row(JsonNode updatedAt, JsonNode? completed) =>
            new()
            {
                ["projectId"] = "p1",
                ["status"] = "Active",
                ["priority"] = "High",
                ["updatedAt"] = updatedAt,
                ["completedDate"] = completed,
            };

        ProjectRow numbers = CosmosDocumentMapping.ToProjectRow(
            Row(
                updated.ToUnixTimeMilliseconds(),
                updated.AddDays(1).ToUnixTimeMilliseconds()
            )
        );
        ProjectRow open = CosmosDocumentMapping.ToProjectRow(
            Row(updated.ToUnixTimeMilliseconds(), null)
        );

        Assert.Equal(
            (updated, updated.AddDays(1)),
            (numbers.UpdatedAt, numbers.CompletedDate)
        );
        Assert.Null(open.CompletedDate);
        Assert.Equal(updated, open.CompletedAt);
        Assert.Throws<System.IO.InvalidDataException>(() =>
            CosmosDocumentMapping.ToProjectRow(Row("garbage", null))
        );
        InvalidDataException refused =
            Assert.Throws<System.IO.InvalidDataException>(() =>
                CosmosDocumentMapping.ToProjectRow(
                    Row("2026-12-08T10:00:00.0000000Z", null)
                )
            );
        Assert.Contains(
            "projectId p1",
            refused.Message,
            StringComparison.Ordinal
        );
        Assert.Contains("updatedAt", refused.Message, StringComparison.Ordinal);
        Assert.Contains(
            "old ISO text",
            refused.Message,
            StringComparison.Ordinal
        );
    }

    [Fact]
    public void ADocumentOfNumbersReadsBackAsTheSameRecordAndOneOfTextIsRefusedNamingIt()
    {
        AuditStamp stamp = new(
            "a",
            new DateTimeOffset(2026, 12, 8, 9, 0, 0, TimeSpan.Zero),
            "a",
            new DateTimeOffset(2026, 12, 8, 9, 5, 0, TimeSpan.Zero)
        );
        ProjectNote note = new(
            "n1",
            Vessels.Nasha,
            "p1",
            "text",
            new DateTimeOffset(2026, 12, 8, 9, 0, 0, TimeSpan.Zero),
            [],
            Role.Editor,
            stamp
        );
        JsonObject document = CosmosDocumentMapping.ToDocument(note);
        JsonObject legacy = (JsonObject)document.DeepClone();
        legacy["recordedAt"] = StoredInstant.ToIso(note.RecordedAt);

        Assert.Equal(
            note with
            {
                Attachments = [],
            },
            CosmosDocumentMapping.ToNote(document) with
            {
                Attachments = [],
            }
        );
        InvalidDataException refused =
            Assert.Throws<System.IO.InvalidDataException>(() =>
                CosmosDocumentMapping.ToNote(legacy)
            );
        Assert.Contains(
            legacy["id"]!.GetValue<string>(),
            refused.Message,
            StringComparison.Ordinal
        );
        Assert.Contains(
            "recordedAt",
            refused.Message,
            StringComparison.Ordinal
        );
        Assert.Contains(
            "old ISO text",
            refused.Message,
            StringComparison.Ordinal
        );
    }

    [Fact]
    public void AnIsoDateInsideTheStampIsRefusedNamingTheDocument()
    {
        AuditStamp stamp = new(
            "a",
            new DateTimeOffset(2026, 12, 8, 9, 0, 0, TimeSpan.Zero),
            "a",
            new DateTimeOffset(2026, 12, 8, 9, 5, 0, TimeSpan.Zero)
        );
        JsonObject document = CosmosDocumentMapping.ToDocument(
            new ProjectNote(
                "n1",
                Vessels.Nasha,
                "p1",
                "text",
                new DateTimeOffset(2026, 12, 8, 9, 0, 0, TimeSpan.Zero),
                [],
                Role.Editor,
                stamp
            )
        );
        document["stamp"]!["createdAt"] = "2026-12-08T09:00:00.0000000Z";

        InvalidDataException refused =
            Assert.Throws<System.IO.InvalidDataException>(() =>
                CosmosDocumentMapping.ToNote(document)
            );

        Assert.Contains(
            document["id"]!.GetValue<string>(),
            refused.Message,
            StringComparison.Ordinal
        );
        Assert.Contains("createdAt", refused.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void TheDueDateQueryComparesOnlyNumbers()
    {
        DateTimeOffset cutoff = new(2026, 12, 10, 0, 0, 0, TimeSpan.Zero);

        QueryDefinition definition = CosmosLogbookContainer.BuildQuery(
            new LogbookQuery(LogbookQueryKind.TasksDueBefore)
            {
                Before = cutoff,
            }
        );
        Dictionary<string, object> parameters = definition
            .GetQueryParameters()
            .ToDictionary(
                parameter => parameter.Name,
                parameter => parameter.Value
            );

        Assert.Contains(
            "IS_NUMBER(c.dueDate) AND c.dueDate < @beforeMs",
            definition.QueryText,
            StringComparison.Ordinal
        );
        Assert.DoesNotContain(
            "IS_STRING",
            definition.QueryText,
            StringComparison.Ordinal
        );
        Assert.Equal(cutoff.ToUnixTimeMilliseconds(), parameters["@beforeMs"]);
        Assert.DoesNotContain("@beforeIso", parameters.Keys);
    }
}

public sealed class SqliteStoredDateFacts : IDisposable
{
    private static readonly CancellationToken _none = CancellationToken.None;

    private readonly TempSqliteFile _file = new();

    public void Dispose() => _file.Dispose();

    [Fact]
    public async Task TheUpdatedColumnIsWrittenAsMillisecondsAndATextColumnIsRefusedNamingTheDocument()
    {
        DateTimeOffset now = new(2026, 12, 9, 12, 0, 0, 250, TimeSpan.Zero);
        SqliteLogbookDocuments documents = new(
            _file.NewDatabase(),
            new FixedTimeProvider(now)
        );
        await documents.CreateAsync(
            Vessels.Nasha,
            new JsonObject { ["id"] = "project:p1", ["type"] = "project" },
            _none
        );

        Assert.Equal("1796817600250", await ColumnAsync("project:p1"));
        Assert.Equal(
            now.ToUnixTimeSeconds(),
            (long?)
                (
                    await documents.ReadAsync(
                        Vessels.Nasha,
                        "project:p1",
                        _none
                    )
                )!.Body["_ts"]
        );

        await SetColumnAsync("project:p1", "2026-12-08T10:00:00.0000000Z");
        InvalidDataException refused =
            await Assert.ThrowsAsync<System.IO.InvalidDataException>(() =>
                documents.ReadAsync(Vessels.Nasha, "project:p1", _none)
            );
        Assert.Contains(
            "project:p1",
            refused.Message,
            StringComparison.Ordinal
        );
        Assert.Contains(
            "updated_at",
            refused.Message,
            StringComparison.Ordinal
        );
    }

    [Fact]
    public async Task TheAuditLogColumnIsWrittenAsMillisecondsAndAnOldRowIsRefusedNamingTheEntry()
    {
        SqliteAuditLog log = new(_file.NewDatabase());
        DateTimeOffset at = new(2026, 12, 8, 14, 30, 0, 5, TimeSpan.Zero);
        await log.AppendAsync(
            new AuditEntry(
                at,
                "actor",
                Vessels.Nasha,
                AuditActions.ProjectUpdate,
                "project",
                "p1",
                []
            ),
            _none
        );
        await using (
            SqliteConnection connection = await _file
                .NewDatabase()
                .OpenAsync(_none)
        )
        {
            await using SqliteCommand insert = connection.CreateCommand();
            insert.CommandText =
                "INSERT INTO audit_log (entry_id, at, actor, vessel_id, action, target_type, target_id, changed_fields) VALUES ('old', '2026-12-08T14:30:00.0000000Z', 'actor', 'nasha', 'project.update', 'project', 'p2', '[]')";
            await insert.ExecuteNonQueryAsync(_none);
        }

        InvalidDataException refused =
            await Assert.ThrowsAsync<System.IO.InvalidDataException>(() =>
                log.ReadAllAsync(_none)
            );

        Assert.Contains("entry old", refused.Message, StringComparison.Ordinal);
        await using SqliteConnection connection2 = await _file
            .NewDatabase()
            .OpenAsync(_none);
        await using SqliteCommand remove = connection2.CreateCommand();
        remove.CommandText = "DELETE FROM audit_log WHERE entry_id = 'old'";
        await remove.ExecuteNonQueryAsync(_none);
        Assert.Equal(
            [at],
            (await log.ReadAllAsync(_none)).Select(entry => entry.Entry.At)
        );
    }

    private async Task<string?> ColumnAsync(string id)
    {
        await using SqliteConnection connection = await _file
            .NewDatabase()
            .OpenAsync(_none);
        await using SqliteCommand command = connection.CreateCommand();
        command.CommandText = "SELECT updated_at FROM documents WHERE id = @id";
        command.Parameters.AddWithValue("@id", id);
        return (string?)await command.ExecuteScalarAsync(_none);
    }

    private async Task SetColumnAsync(string id, string value)
    {
        await using SqliteConnection connection = await _file
            .NewDatabase()
            .OpenAsync(_none);
        await using SqliteCommand command = connection.CreateCommand();
        command.CommandText =
            "UPDATE documents SET updated_at = @value WHERE id = @id";
        command.Parameters.AddWithValue("@id", id);
        command.Parameters.AddWithValue("@value", value);
        await command.ExecuteNonQueryAsync(_none);
    }
}

public sealed class VerifyMixedDateFacts
{
    private static VerifyCheck Dates(params JsonObject[] documents) =>
        VerifyRules
            .Verify(Vessels.Nasha, documents)
            .Checks.Single(check => check.Number == 7);

    private static JsonObject Note(
        JsonNode recordedAt,
        JsonNode createdAt,
        JsonNode updatedAt
    )
    {
        JsonObject note = VerifyRulesFacts.Note();
        note["recordedAt"] = recordedAt;
        note["stamp"]!["createdAt"] = createdAt;
        note["stamp"]!["updatedAt"] = updatedAt;
        return note;
    }

    private static long Ms(int day) =>
        new DateTimeOffset(
            2026,
            12,
            day,
            0,
            0,
            0,
            TimeSpan.Zero
        ).ToUnixTimeMilliseconds();

    [Fact]
    public void NumbersPassAndAMissingDateIsFine()
    {
        JsonObject numbers = Note(Ms(1), Ms(1), Ms(2));
        JsonObject person = VerifyRulesFacts.Person();
        person["lastSeen"] = Ms(3);

        VerifyCheck check = Dates(
            numbers,
            person,
            VerifyRulesFacts.Project("p1")
        );

        Assert.Equal(0, check.Problems);
        Assert.Empty(check.Notes);
    }

    [Fact]
    public void CreatedAfterUpdatedIsFlagged()
    {
        Assert.Equal(1, Dates(Note(Ms(1), Ms(5), Ms(2))).Problems);
        Assert.Equal(0, Dates(Note(Ms(1), Ms(2), Ms(2))).Problems);
    }

    [Fact]
    public void LeftoverIsoTextIsReportedAsAProblemWithAnExampleAndAHintNotACrash()
    {
        JsonObject leftover = Note(
            "2026-12-01T00:00:00.0000000Z",
            Ms(1),
            Ms(2)
        );
        leftover["id"] = "note:p1:old";
        JsonObject fine = Note(Ms(1), Ms(1), Ms(2));
        JsonObject stampText = Note(
            Ms(1),
            "2026-12-01T00:00:00.0000000Z",
            Ms(2)
        );
        stampText["id"] = "note:p1:old2";

        VerifyCheck check = Dates(leftover, fine, stampText);

        Assert.Equal(2, check.Problems);
        Assert.Contains("note:p1:old", check.Examples);
        Assert.Contains(check.Notes, note =>
            note.Contains(
                "2 document(s) still hold old ISO date text",
                StringComparison.Ordinal
            ) && note.Contains("rewrite or re-import", StringComparison.Ordinal)
        );
    }

    [Fact]
    public void OldIsoTextIsFoundAtAnyDepthButNotInIdentifierOrFreeTextFields()
    {
        const string iso = "2026-12-08T14:30:15.1234567Z";
        JsonObject deep = Note(Ms(1), Ms(1), Ms(2));
        deep["attachments"] = new JsonArray(
            new JsonObject
            {
                ["capture"] = new JsonObject { ["capturedAt"] = iso },
            }
        );
        JsonObject inArray = Note(Ms(1), Ms(1), Ms(2));
        inArray["marks"] = new JsonArray(iso);
        JsonObject ignored = Note(Ms(1), Ms(1), Ms(2));
        ignored["title"] = iso;
        ignored["text"] = iso;
        ignored["comment"] = "2026-12-08T14:30:15Z";
        ignored["other"] = "see " + iso + " today";

        Assert.Equal(1, Dates(deep).Problems);
        Assert.Equal(1, Dates(inArray).Problems);
        Assert.Equal(0, Dates(ignored).Problems);
    }

    [Fact]
    public void AnOffsetTextAGarbageStringAndAnOutOfRangeNumberAreFlagged()
    {
        Assert.Equal(
            1,
            Dates(
                Note("2026-12-01T00:00:00.0000000-05:00", Ms(1), Ms(2))
            ).Problems
        );
        Assert.Equal(1, Dates(Note("garbage", Ms(1), Ms(2))).Problems);
        Assert.Equal(1, Dates(Note(long.MaxValue, Ms(1), Ms(2))).Problems);
    }

    [Fact]
    public void ACompleteProjectIsUndatedOnlyWhenItsCompletedDateIsAbsent()
    {
        JsonObject dated = VerifyRulesFacts.Project("p1", "Complete");
        dated["completedDate"] = Ms(2);
        JsonObject undated = VerifyRulesFacts.Project("p3", "Complete");

        VerifyCheck check = Dates(dated, undated);

        Assert.Equal(
            [
                "[INFO] Complete projects with no completed date: 1 (the app uses the last update)",
            ],
            check.Notes
        );
    }
}
