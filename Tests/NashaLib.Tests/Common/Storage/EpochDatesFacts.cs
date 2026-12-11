/*
 * Module Name
 *
 *      EpochDatesFacts.cs
 *
 * Abstract
 *
 *      Decisions #81 and #83: stored dates are UTC epoch milliseconds and only that form is read; ISO text is refused naming the document. The converter, the readers of stored
 *      text, the SQLite columns, verify, and "logbook migrate-dates" on every document store.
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

    private static readonly DateTimeOffset _at = new(2026, 12, 8, 9, 30, 15, 123, TimeSpan.FromHours(-5));

    private static string Write(Sample sample) => JsonSerializer.Serialize(sample, StorageJson.Options);

    private static Sample Read(string json) => JsonSerializer.Deserialize<Sample>(json, StorageJson.Options)!;

    [Fact]
    public void ADateIsWrittenAsAnIntegerOfEpochMillisecondsInUtcWhateverItsOffset()
    {
        string json = Write(new Sample(_at, null));

        Assert.Equal($"{{\"at\":{_at.ToUniversalTime().ToUnixTimeMilliseconds()},\"optional\":null}}", json);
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
        JsonException refused = Assert.Throws<JsonException>(() => Read("{\"at\":\"2026-12-08T14:30:15.1230000Z\",\"optional\":null}"));

        Assert.Contains("migrate-dates --apply", refused.Message, StringComparison.Ordinal);
        Assert.Contains("$.at", refused.Path, StringComparison.Ordinal);
        Assert.Throws<JsonException>(() => Read("{\"at\":1796740215123,\"optional\":\"2026-12-08T14:30:15.1230000+00:00\"}"));
    }

    [Fact]
    public void ADateBeforeTheEpochRoundTrips()
    {
        DateTimeOffset before = new(1969, 12, 31, 23, 59, 59, 999, TimeSpan.Zero);

        Assert.Equal("{\"at\":-1,\"optional\":null}", Write(new Sample(before, null)));
        Assert.Equal(before, Read(Write(new Sample(before, null))).At);
        Assert.Equal(new DateTimeOffset(1900, 1, 1, 0, 0, 0, TimeSpan.Zero), Read(Write(new Sample(new DateTimeOffset(1900, 1, 1, 0, 0, 0, TimeSpan.Zero), null))).At);
    }

    // The one precision lost: ticks below a millisecond, rounded down (also before 1970).
    [Fact]
    public void TicksBelowAMillisecondAreDroppedRoundingDown()
    {
        DateTimeOffset withTicks = _at.AddTicks(4567);
        DateTimeOffset beforeEpoch = DateTimeOffset.UnixEpoch.AddTicks(-1);

        DateTimeOffset back = Read(Write(new Sample(withTicks, null))).At;
        DateTimeOffset backBefore = Read(Write(new Sample(beforeEpoch, null))).At;

        Assert.Equal(_at, back);
        Assert.NotEqual(withTicks, back);
        Assert.True(withTicks - back < TimeSpan.FromMilliseconds(1));
        Assert.Equal(DateTimeOffset.UnixEpoch.AddMilliseconds(-1), backBefore);
    }

    [Fact]
    public void ADateThatCannotBeReadFailsLoudly()
    {
        Assert.Throws<JsonException>(() => Read("{\"at\":\"not a date\",\"optional\":null}"));
        Assert.ThrowsAny<Exception>(() => Read("{\"at\":1.5,\"optional\":null}"));
    }

    [Fact]
    public void AColumnOrNodeHoldsEpochMillisecondsOnlyAndRefusesTextAndGarbage()
    {
        Assert.True(StoredInstant.TryParseColumn("1796740215123", out DateTimeOffset fromNumber));
        Assert.True(StoredInstant.TryRead(JsonValue.Create(1_796_740_215_123L), out DateTimeOffset fromNode));

        Assert.Equal([_at, _at], [fromNumber, fromNode]);
        Assert.False(StoredInstant.TryParseColumn("2026-12-08T14:30:15.1230000Z", out _));
        Assert.False(StoredInstant.TryRead(JsonValue.Create("2026-12-08T14:30:15.1230000Z"), out _));
        Assert.False(StoredInstant.TryParseColumn("garbage", out _));
        Assert.False(StoredInstant.TryRead(JsonValue.Create("garbage"), out _));
        Assert.False(StoredInstant.TryRead(JsonValue.Create(long.MaxValue), out _));
        Assert.False(StoredInstant.TryRead(null, out _));
        Assert.False(StoredInstant.IsStoredIso("2026-12-08T14:30:15Z"));
        Assert.True(StoredInstant.IsStoredIso("2026-12-08T14:30:15.1230000Z"));
        Assert.Equal(_at, StoredInstant.ParseIso("2026-12-08T14:30:15.1230000Z"));
    }

    [Fact]
    public void ReadFieldNamesTheDocumentAndFieldOfTextAndSaysToMigrate()
    {
        InvalidDataException refused = Assert.Throws<System.IO.InvalidDataException>(() => StoredInstant.ReadField(JsonValue.Create("2026-12-08T14:30:15.1230000Z"), "note:p1:n1", "recordedAt"));

        Assert.Contains("note:p1:n1", refused.Message, StringComparison.Ordinal);
        Assert.Contains("recordedAt", refused.Message, StringComparison.Ordinal);
        Assert.Contains("migrate-dates --apply", refused.Message, StringComparison.Ordinal);
        Assert.Null(StoredInstant.ReadField(null, "x", "y"));
        Assert.Equal(_at, StoredInstant.ReadField(JsonValue.Create(1_796_740_215_123L), "x", "y"));
        Assert.DoesNotContain("migrate-dates --apply", Assert.Throws<System.IO.InvalidDataException>(() => StoredInstant.ReadField(JsonValue.Create("garbage"), "x", "y")).Message, StringComparison.Ordinal);
    }

    [Fact]
    public void AnAuditEntryIsStillWrittenAsMillisecondsAndALineOfTextIsRefused()
    {
        AuditEntry entry = new(_at, "actor", Vessels.Nasha, AuditActions.ProjectUpdate, "project", "p1", ["status"]);

        string line = System.Text.Encoding.UTF8.GetString(BlobAuditLog.LineFor(entry, "e1"));

        Assert.Contains("\"at\":1796740215123,", line, StringComparison.Ordinal);
        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<AuditEntry>(
            "{\"at\":\"2026-12-08T14:30:15.1230000Z\",\"actor\":\"actor\",\"vesselId\":\"nasha\",\"action\":\"project.update\",\"targetType\":\"project\",\"targetId\":\"p1\",\"changedFields\":[\"status\"]}",
            StorageJson.Options));
    }
}

public sealed class StoredDateMappingFacts
{
    [Fact]
    public void AProjectRowReadsNumbersAndAnAbsentCompletedDateAndRefusesText()
    {
        DateTimeOffset updated = new(2026, 12, 8, 10, 0, 0, TimeSpan.Zero);
        JsonObject Row(JsonNode updatedAt, JsonNode? completed) => new()
        {
            ["projectId"] = "p1",
            ["status"] = "Active",
            ["priority"] = "High",
            ["updatedAt"] = updatedAt,
            ["completedDate"] = completed,
        };

        ProjectRow numbers = CosmosDocumentMapping.ToProjectRow(Row(updated.ToUnixTimeMilliseconds(), updated.AddDays(1).ToUnixTimeMilliseconds()));
        ProjectRow open = CosmosDocumentMapping.ToProjectRow(Row(updated.ToUnixTimeMilliseconds(), null));

        Assert.Equal((updated, updated.AddDays(1)), (numbers.UpdatedAt, numbers.CompletedDate));
        Assert.Null(open.CompletedDate);
        Assert.Equal(updated, open.CompletedAt);
        Assert.Throws<System.IO.InvalidDataException>(() => CosmosDocumentMapping.ToProjectRow(Row("garbage", null)));
        InvalidDataException refused = Assert.Throws<System.IO.InvalidDataException>(() => CosmosDocumentMapping.ToProjectRow(Row("2026-12-08T10:00:00.0000000Z", null)));
        Assert.Contains("projectId p1", refused.Message, StringComparison.Ordinal);
        Assert.Contains("updatedAt", refused.Message, StringComparison.Ordinal);
        Assert.Contains("migrate-dates --apply", refused.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ADocumentOfNumbersReadsBackAsTheSameRecordAndOneOfTextIsRefusedNamingIt()
    {
        AuditStamp stamp = new("a", new DateTimeOffset(2026, 12, 8, 9, 0, 0, TimeSpan.Zero), "a", new DateTimeOffset(2026, 12, 8, 9, 5, 0, TimeSpan.Zero));
        ProjectNote note = new("n1", Vessels.Nasha, "p1", "text", new DateTimeOffset(2026, 12, 8, 9, 0, 0, TimeSpan.Zero), [], Role.Editor, stamp);
        JsonObject document = CosmosDocumentMapping.ToDocument(note);
        JsonObject legacy = (JsonObject)document.DeepClone();
        legacy["recordedAt"] = StoredInstant.ToIso(note.RecordedAt);

        Assert.Equal(note with { Attachments = [] }, CosmosDocumentMapping.ToNote(document) with { Attachments = [] });
        InvalidDataException refused = Assert.Throws<System.IO.InvalidDataException>(() => CosmosDocumentMapping.ToNote(legacy));
        Assert.Contains(legacy["id"]!.GetValue<string>(), refused.Message, StringComparison.Ordinal);
        Assert.Contains("recordedAt", refused.Message, StringComparison.Ordinal);
        Assert.Contains("migrate-dates --apply", refused.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void AnIsoDateInsideTheStampIsRefusedNamingTheDocument()
    {
        AuditStamp stamp = new("a", new DateTimeOffset(2026, 12, 8, 9, 0, 0, TimeSpan.Zero), "a", new DateTimeOffset(2026, 12, 8, 9, 5, 0, TimeSpan.Zero));
        JsonObject document = CosmosDocumentMapping.ToDocument(new ProjectNote("n1", Vessels.Nasha, "p1", "text", new DateTimeOffset(2026, 12, 8, 9, 0, 0, TimeSpan.Zero), [], Role.Editor, stamp));
        document["stamp"]!["createdAt"] = "2026-12-08T09:00:00.0000000Z";

        InvalidDataException refused = Assert.Throws<System.IO.InvalidDataException>(() => CosmosDocumentMapping.ToNote(document));

        Assert.Contains(document["id"]!.GetValue<string>(), refused.Message, StringComparison.Ordinal);
        Assert.Contains("createdAt", refused.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void TheDueDateQueryComparesOnlyNumbers()
    {
        DateTimeOffset cutoff = new(2026, 12, 10, 0, 0, 0, TimeSpan.Zero);

        QueryDefinition definition = CosmosLogbookContainer.BuildQuery(new LogbookQuery(LogbookQueryKind.TasksDueBefore) { Before = cutoff });
        Dictionary<string, object> parameters = definition.GetQueryParameters().ToDictionary(parameter => parameter.Name, parameter => parameter.Value);

        Assert.Contains("IS_NUMBER(c.dueDate) AND c.dueDate < @beforeMs", definition.QueryText, StringComparison.Ordinal);
        Assert.DoesNotContain("IS_STRING", definition.QueryText, StringComparison.Ordinal);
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
        SqliteLogbookDocuments documents = new(_file.NewDatabase(), new FixedTimeProvider(now));
        await documents.CreateAsync(Vessels.Nasha, new JsonObject { ["id"] = "project:p1", ["type"] = "project" }, _none);

        Assert.Equal("1796817600250", await ColumnAsync("project:p1"));
        Assert.Equal(now.ToUnixTimeSeconds(), (long?)(await documents.ReadAsync(Vessels.Nasha, "project:p1", _none))!.Body["_ts"]);

        await SetColumnAsync("project:p1", "2026-12-08T10:00:00.0000000Z");
        InvalidDataException refused = await Assert.ThrowsAsync<System.IO.InvalidDataException>(() => documents.ReadAsync(Vessels.Nasha, "project:p1", _none));
        Assert.Contains("project:p1", refused.Message, StringComparison.Ordinal);
        Assert.Contains("updated_at", refused.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TheAuditLogColumnIsWrittenAsMillisecondsAndAnOldRowIsRefusedNamingTheEntry()
    {
        SqliteAuditLog log = new(_file.NewDatabase());
        DateTimeOffset at = new(2026, 12, 8, 14, 30, 0, 5, TimeSpan.Zero);
        await log.AppendAsync(new AuditEntry(at, "actor", Vessels.Nasha, AuditActions.ProjectUpdate, "project", "p1", []), _none);
        await using (SqliteConnection connection = await _file.NewDatabase().OpenAsync(_none))
        {
            await using SqliteCommand insert = connection.CreateCommand();
            insert.CommandText = "INSERT INTO audit_log (entry_id, at, actor, vessel_id, action, target_type, target_id, changed_fields) VALUES ('old', '2026-12-08T14:30:00.0000000Z', 'actor', 'nasha', 'project.update', 'project', 'p2', '[]')";
            await insert.ExecuteNonQueryAsync(_none);
        }

        InvalidDataException refused = await Assert.ThrowsAsync<System.IO.InvalidDataException>(() => log.ReadAllAsync(_none));

        Assert.Contains("entry old", refused.Message, StringComparison.Ordinal);
        await using SqliteConnection connection2 = await _file.NewDatabase().OpenAsync(_none);
        await using SqliteCommand remove = connection2.CreateCommand();
        remove.CommandText = "DELETE FROM audit_log WHERE entry_id = 'old'";
        await remove.ExecuteNonQueryAsync(_none);
        Assert.Equal([at], (await log.ReadAllAsync(_none)).Select(entry => entry.Entry.At));
    }

    private async Task<string?> ColumnAsync(string id)
    {
        await using SqliteConnection connection = await _file.NewDatabase().OpenAsync(_none);
        await using SqliteCommand command = connection.CreateCommand();
        command.CommandText = "SELECT updated_at FROM documents WHERE id = @id";
        command.Parameters.AddWithValue("@id", id);
        return (string?)await command.ExecuteScalarAsync(_none);
    }

    private async Task SetColumnAsync(string id, string value)
    {
        await using SqliteConnection connection = await _file.NewDatabase().OpenAsync(_none);
        await using SqliteCommand command = connection.CreateCommand();
        command.CommandText = "UPDATE documents SET updated_at = @value WHERE id = @id";
        command.Parameters.AddWithValue("@id", id);
        command.Parameters.AddWithValue("@value", value);
        await command.ExecuteNonQueryAsync(_none);
    }
}

public sealed class VerifyMixedDateFacts
{
    private static VerifyCheck Dates(params JsonObject[] documents) =>
        VerifyRules.Verify(Vessels.Nasha, documents).Checks.Single(check => check.Number == 7);

    private static JsonObject Note(JsonNode recordedAt, JsonNode createdAt, JsonNode updatedAt)
    {
        JsonObject note = VerifyRulesFacts.Note();
        note["recordedAt"] = recordedAt;
        note["stamp"]!["createdAt"] = createdAt;
        note["stamp"]!["updatedAt"] = updatedAt;
        return note;
    }

    private static long Ms(int day) => new DateTimeOffset(2026, 12, day, 0, 0, 0, TimeSpan.Zero).ToUnixTimeMilliseconds();

    [Fact]
    public void NumbersPassAndAMissingDateIsFine()
    {
        JsonObject numbers = Note(Ms(1), Ms(1), Ms(2));
        JsonObject person = VerifyRulesFacts.Person();
        person["lastSeen"] = Ms(3);

        VerifyCheck check = Dates(numbers, person, VerifyRulesFacts.Project("p1"));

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
        JsonObject leftover = Note("2026-12-01T00:00:00.0000000Z", Ms(1), Ms(2));
        leftover["id"] = "note:p1:old";
        JsonObject fine = Note(Ms(1), Ms(1), Ms(2));
        JsonObject stampText = Note(Ms(1), "2026-12-01T00:00:00.0000000Z", Ms(2));
        stampText["id"] = "note:p1:old2";

        VerifyCheck check = Dates(leftover, fine, stampText);

        Assert.Equal(2, check.Problems);
        Assert.Contains("note:p1:old", check.Examples);
        Assert.Contains(check.Notes, note => note.Contains("2 document(s) still hold old ISO date text", StringComparison.Ordinal) && note.Contains("migrate-dates --apply", StringComparison.Ordinal));
    }

    [Fact]
    public void AnOffsetTextAGarbageStringAndAnOutOfRangeNumberAreFlagged()
    {
        Assert.Equal(1, Dates(Note("2026-12-01T00:00:00.0000000-05:00", Ms(1), Ms(2))).Problems);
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

        Assert.Equal(["[INFO] Complete projects with no completed date: 1 (the app uses the last update)"], check.Notes);
    }
}

public sealed class DateMigrationRulesFacts
{
    private static readonly string _iso = "2026-12-08T14:30:15.1234567Z";

    [Fact]
    public void OnlyTextOfExactlyTheStoredFormatBecomesMillisecondsAtAnyDepth()
    {
        JsonObject document = new()
        {
            ["id"] = _iso,
            ["title"] = _iso,
            ["text"] = _iso,
            ["recordedAt"] = _iso,
            ["comment"] = "2026-12-08T14:30:15Z",
            ["other"] = "see 2026-12-08T14:30:15.1234567Z today",
            ["stamp"] = new JsonObject { ["createdAt"] = _iso, ["createdBy"] = _iso },
            ["attachments"] = new JsonArray(new JsonObject { ["capture"] = new JsonObject { ["capturedAt"] = _iso } }, _iso),
            ["cost"] = 12.5,
            ["count"] = 1_796_740_215_123,
        };
        Dictionary<string, int> fields = new(StringComparer.Ordinal);

        int changed = DateMigrationRules.Convert(document, fields);

        Assert.Equal(4, changed);
        Assert.Equal(1_796_740_215_123, (long?)document["recordedAt"]);
        Assert.Equal(1_796_740_215_123, (long?)document["stamp"]!["createdAt"]);
        Assert.Equal(1_796_740_215_123, (long?)document["attachments"]![0]!["capture"]!["capturedAt"]);
        Assert.Equal(1_796_740_215_123, (long?)document["attachments"]![1]);
        Assert.All(
            new[] { document["id"], document["title"], document["text"], document["stamp"]!["createdBy"] },
            node => Assert.Equal(_iso, (string?)node));
        Assert.Equal("2026-12-08T14:30:15Z", (string?)document["comment"]);
        Assert.Equal("see 2026-12-08T14:30:15.1234567Z today", (string?)document["other"]);
        Assert.Equal(12.5, (double?)document["cost"]);
        Assert.Equal(
            ["attachments[]", "attachments[].capture.capturedAt", "recordedAt", "stamp.createdAt"],
            fields.Keys.Order(StringComparer.Ordinal));
    }

    [Fact]
    public void ADocumentAlreadyConvertedChangesNothing()
    {
        JsonObject document = new() { ["recordedAt"] = 1_796_740_215_123, ["stamp"] = new JsonObject { ["createdAt"] = 1_796_740_215_123 } };

        Assert.Equal(0, DateMigrationRules.Convert(document, []));
    }
}

public abstract class MigrateDatesContract
{
    private static readonly CancellationToken _none = CancellationToken.None;

    private static readonly DateTimeOffset _then = new(2026, 11, 1, 9, 0, 0, 7, TimeSpan.Zero);

    private static readonly DateTimeOffset _run = new(2026, 12, 10, 15, 0, 0, TimeSpan.Zero);

    private readonly InMemoryAuditLog _audit = new();

    private readonly FakeConsole _console = new(isInputInteractive: false);

    private ILogbookDocuments? _documents;

    internal abstract ILogbookDocuments CreateDocuments();

    internal ILogbookDocuments Documents => _documents ??= CreateDocuments();

    private MigrateDatesCommand Command(ILogbookDocuments? over = null) => new(_audit, _console, new FixedTimeProvider(_run), over ?? Documents);

    private static string Iso(int day) => StoredInstant.ToIso(_then.AddDays(day));

    // Raw documents as the build before decision #81 stored them: every date as ISO text.
    private async Task SeedLegacyAsync(int projects = 3)
    {
        for (int projectIdx = 0; projectIdx < projects; projectIdx++)
        {
            string id = $"p{projectIdx}";
            JsonObject stamp = new() { ["createdBy"] = "actor", ["createdAt"] = Iso(projectIdx), ["updatedBy"] = "actor", ["updatedAt"] = Iso(projectIdx + 1) };
            await Documents.CreateAsync(Vessels.Nasha, new JsonObject
            {
                ["id"] = $"project:{id}",
                ["type"] = "project",
                ["projectId"] = id,
                ["title"] = $"Looks like a date {Iso(0)}",
                ["status"] = "Active",
                ["startDate"] = Iso(projectIdx),
                ["completedDate"] = null,
                ["stamp"] = stamp.DeepClone(),
            }, _none);
            await Documents.CreateAsync(Vessels.Nasha, new JsonObject
            {
                ["id"] = $"note:{id}:n1",
                ["type"] = "note",
                ["projectId"] = id,
                ["noteId"] = "n1",
                ["text"] = Iso(5),
                ["recordedAt"] = Iso(projectIdx),
                ["attachments"] = new JsonArray(new JsonObject { ["id"] = "a1", ["capture"] = new JsonObject { ["capturedAt"] = Iso(projectIdx) }, ["requestedAt"] = Iso(projectIdx) }),
                ["stamp"] = stamp.DeepClone(),
            }, _none);
        }

        await Documents.CreateAsync(Vessels.Nasha, new JsonObject
        {
            ["id"] = "person:x",
            ["type"] = "person",
            ["objectId"] = "x",
            ["lastSeen"] = Iso(2),
            ["leftAt"] = Iso(3),
        }, _none);
        await Documents.CreateAsync(Vessels.Sim, new JsonObject
        {
            ["id"] = "project:s1",
            ["type"] = "project",
            ["projectId"] = "s1",
            ["stamp"] = new JsonObject { ["createdAt"] = Iso(0), ["updatedAt"] = Iso(0) },
        }, _none);
    }

    private async Task<List<string>> SnapshotAsync() =>
        [.. (await Documents.QueryAsync(Vessels.Nasha, new LogbookQuery(LogbookQueryKind.All), _none))
            .Concat(await Documents.QueryAsync(Vessels.Sim, new LogbookQuery(LogbookQueryKind.All), _none))
            .OrderBy(document => (string?)document.Body["id"], StringComparer.Ordinal)
            .Select(document => document.Body.ToJsonString())];

    private static bool HasIsoDate(string json) =>
        System.Text.RegularExpressions.Regex.IsMatch(json, "\"(createdAt|updatedAt|startDate|recordedAt|capturedAt|requestedAt|lastSeen|leftAt)\":\"20");

    private async Task<JsonObject> ReadAsync(string id, string vesselId = Vessels.Nasha) =>
        (await Documents.ReadAsync(vesselId, id, _none))!.Body;

    [Fact]
    public async Task ADryRunChangesNothingAndSaysWhatItWould()
    {
        await SeedLegacyAsync();
        List<string> before = await SnapshotAsync();

        Result result = await Command().RunAsync(new MigrateDatesOptions(), _none);

        Assert.True(result.IsSuccess);
        Assert.Equal(before, await SnapshotAsync());
        Assert.Empty(_audit.Entries);
        string output = _console.OutWriter.ToString();
        Assert.Contains("Dry run summary", output, StringComparison.Ordinal);
        Assert.Contains("Vessel nasha: 7 document(s) would convert", output, StringComparison.Ordinal);
        Assert.Contains("    project: 3 document(s)", output, StringComparison.Ordinal);
        Assert.Contains("    note: 3 document(s)", output, StringComparison.Ordinal);
        Assert.Contains("    person: 1 document(s)", output, StringComparison.Ordinal);
        Assert.Contains("    stamp.createdAt: 6 value(s)", output, StringComparison.Ordinal);
        Assert.Contains("    attachments[].capture.capturedAt: 3 value(s)", output, StringComparison.Ordinal);
        Assert.Contains("quiet time", output, StringComparison.Ordinal);
        Assert.Contains("Vessel sim: 1 document(s) would convert", output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ApplyConvertsEveryDateFieldAndLeavesTextAndOtherValuesAlone()
    {
        await SeedLegacyAsync();
        string etagBefore = (await Documents.ReadAsync(Vessels.Nasha, "project:p0", _none))!.ETag;

        Result result = await Command().RunAsync(new MigrateDatesOptions { Apply = true }, _none);

        Assert.True(result.IsSuccess);
        JsonObject project = await ReadAsync("project:p1");
        Assert.Equal(StoredInstant.ToEpochMilliseconds(_then.AddDays(1)), (long?)project["startDate"]);
        Assert.Equal(StoredInstant.ToEpochMilliseconds(_then.AddDays(2)), (long?)project["stamp"]!["updatedAt"]);
        Assert.Null(project["completedDate"]);
        Assert.Equal($"Looks like a date {Iso(0)}", (string?)project["title"]);
        Assert.Equal("actor", (string?)project["stamp"]!["createdBy"]);
        JsonObject note = await ReadAsync("note:p1:n1");
        Assert.Equal(Iso(5), (string?)note["text"]);
        Assert.Equal(StoredInstant.ToEpochMilliseconds(_then.AddDays(1)), (long?)note["attachments"]![0]!["capture"]!["capturedAt"]);
        Assert.Equal(StoredInstant.ToEpochMilliseconds(_then.AddDays(3)), (long?)(await ReadAsync("person:x"))["leftAt"]);
        Assert.Equal(StoredInstant.ToEpochMilliseconds(_then), (long?)(await ReadAsync("project:s1", Vessels.Sim))["stamp"]!["createdAt"]);
        Assert.NotEqual(etagBefore, (await Documents.ReadAsync(Vessels.Nasha, "project:p0", _none))!.ETag);

        // The typed read still gives the same instants, to the millisecond.
        ProjectNote typed = CosmosDocumentMapping.ToNote(await ReadAsync("note:p1:n1"));
        Assert.Equal(_then.AddDays(1), typed.RecordedAt);
        Assert.Equal(_then.AddDays(1), typed.Attachments.Single().Capture?.CapturedAt);
    }

    [Fact]
    public async Task ApplyWritesOneCountsOnlyAuditEntryPerVessel()
    {
        await SeedLegacyAsync();

        await Command().RunAsync(new MigrateDatesOptions { Apply = true }, _none);

        Assert.Equal([Vessels.Nasha, Vessels.Sim], _audit.Entries.Select(entry => entry.VesselId).Order(StringComparer.Ordinal));
        AuditEntry entry = _audit.Entries.Single(candidate => candidate.VesselId == Vessels.Nasha);
        Assert.Equal((ImportActor.Id, AuditActions.LogbookDatesMigrate, _run), (entry.Actor, entry.Action, entry.At));
        Assert.Equal(["documents:7", "values:26"], entry.ChangedFields);
    }

    [Fact]
    public async Task ARerunChangesNothingAndWritesNoAudit()
    {
        await SeedLegacyAsync();
        await Command().RunAsync(new MigrateDatesOptions { Apply = true }, _none);
        List<string> after = await SnapshotAsync();
        int audited = _audit.Entries.Count;

        Result again = await Command().RunAsync(new MigrateDatesOptions { Apply = true }, _none);

        Assert.True(again.IsSuccess);
        Assert.Equal(after, await SnapshotAsync());
        Assert.Equal(audited, _audit.Entries.Count);
        Assert.Contains("0 document(s) to convert", _console.OutWriter.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task AFailureMidwayLeavesSomeConvertedAndARerunFinishesTheRest()
    {
        await SeedLegacyAsync();
        FailingReplaces flaky = new(Documents, failOnReplace: 4);

        await Assert.ThrowsAsync<InvalidOperationException>(() => Command(flaky).RunAsync(new MigrateDatesOptions { Apply = true, VesselId = Vessels.Nasha }, _none));

        List<string> half = await SnapshotAsync();
        Assert.Equal(3, half.Count(json => !HasIsoDate(json) && json.Contains("\"stamp\"", StringComparison.Ordinal) && json.Contains("note", StringComparison.Ordinal)));
        Assert.Contains(half, HasIsoDate);
        AuditEntry entry = Assert.Single(_audit.Entries);
        Assert.Equal("documents:3", entry.ChangedFields[0]);

        Result rerun = await Command().RunAsync(new MigrateDatesOptions { Apply = true }, _none);

        Assert.True(rerun.IsSuccess);
        ProjectNote typedNote = CosmosDocumentMapping.ToNote(await ReadAsync("note:p2:n1"));
        Assert.Equal(_then.AddDays(2), typedNote.RecordedAt);
        Assert.DoesNotContain(await SnapshotAsync(), HasIsoDate);
    }

    [Fact]
    public async Task ADocumentChangedMeanwhileIsReportedAndPickedUpByARerun()
    {
        await SeedLegacyAsync(1);
        ChangesBeforeReplace racing = new(Documents, "project:p0");

        Result result = await Command(racing).RunAsync(new MigrateDatesOptions { Apply = true, VesselId = Vessels.Nasha }, _none);

        Assert.Equal(ErrorKind.Conflict, result.Error?.Kind);
        Assert.Contains("changed or vanished", result.Error?.Message, StringComparison.Ordinal);
        Result again = await Command().RunAsync(new MigrateDatesOptions { Apply = true, VesselId = Vessels.Nasha }, _none);
        Assert.True(again.IsSuccess);
        JsonObject project = await ReadAsync("project:p0");
        Assert.Equal(StoredInstant.ToEpochMilliseconds(_then), (long?)project["startDate"]);
        Assert.Equal("Edited meanwhile", (string?)project["title"]);
    }

    [Fact]
    public async Task AnUnknownVesselIsNotFoundAndWithoutStoredDocumentsItRefuses()
    {
        Result unknown = await Command().RunAsync(new MigrateDatesOptions { VesselId = "nope" }, _none);
        Result without = await new MigrateDatesCommand(_audit, _console, TimeProvider.System).RunAsync(new MigrateDatesOptions(), _none);

        Assert.Equal(ErrorKind.NotFound, unknown.Error?.Kind);
        Assert.Equal(ErrorKind.Validation, without.Error?.Kind);
    }

    // Decision #83: a leftover ISO document is unreadable until the command converts it, then reads fine.
    [Fact]
    public async Task ALeftoverIsoDocumentIsRefusedUntilMigratedThenReadsAsTheSameInstants()
    {
        await SeedLegacyAsync();
        LogbookQuery query = new(LogbookQueryKind.Notes, "p0");
        Assert.Throws<System.IO.InvalidDataException>(() => CosmosDocumentMapping.ToNote(Documents.ReadAsync(Vessels.Nasha, "note:p0:n1", _none).GetAwaiter().GetResult()!.Body));
        await Assert.ThrowsAsync<System.IO.InvalidDataException>(() => Documents.QueryAsync(Vessels.Nasha, query, _none));

        await Command().RunAsync(new MigrateDatesOptions { Apply = true }, _none);

        IReadOnlyList<StoredDocument> notes = await Documents.QueryAsync(Vessels.Nasha, query, _none);
        Assert.Equal(["note:p0:n1"], notes.Select(note => (string)note.Body["id"]!));
        Assert.Equal(_then, CosmosDocumentMapping.ToNote(notes.Single().Body).RecordedAt);
    }

    private sealed class FailingReplaces(ILogbookDocuments inner, int failOnReplace) : ILogbookDocuments
    {
        private int _replaces;

        public Task<StoredDocument?> ReadAsync(string vesselId, string id, CancellationToken cancellationToken) => inner.ReadAsync(vesselId, id, cancellationToken);

        public Task<DocumentWrite> CreateAsync(string vesselId, JsonObject document, CancellationToken cancellationToken) => inner.CreateAsync(vesselId, document, cancellationToken);

        public Task<DocumentWrite> ReplaceAsync(string vesselId, JsonObject document, string ifMatch, CancellationToken cancellationToken) =>
            ++_replaces == failOnReplace ? throw new InvalidOperationException("The store went away.") : inner.ReplaceAsync(vesselId, document, ifMatch, cancellationToken);

        public Task<DocumentWrite> DeleteAsync(string vesselId, string id, string? ifMatch, CancellationToken cancellationToken) => inner.DeleteAsync(vesselId, id, ifMatch, cancellationToken);

        public Task<DocumentWrite> DeleteBatchAsync(string vesselId, IReadOnlyList<string> ids, CancellationToken cancellationToken) => inner.DeleteBatchAsync(vesselId, ids, cancellationToken);

        public Task<IReadOnlyList<StoredDocument>> QueryAsync(string vesselId, LogbookQuery query, CancellationToken cancellationToken) => inner.QueryAsync(vesselId, query, cancellationToken);

        public Task<int> CountAsync(string vesselId, LogbookQuery query, CancellationToken cancellationToken) => inner.CountAsync(vesselId, query, cancellationToken);
    }

    // Another writer replaces the document just before the migration's own replace, so its etag is stale.
    private sealed class ChangesBeforeReplace(ILogbookDocuments inner, string id) : ILogbookDocuments
    {
        private bool _done;

        public Task<StoredDocument?> ReadAsync(string vesselId, string documentId, CancellationToken cancellationToken) => inner.ReadAsync(vesselId, documentId, cancellationToken);

        public Task<DocumentWrite> CreateAsync(string vesselId, JsonObject document, CancellationToken cancellationToken) => inner.CreateAsync(vesselId, document, cancellationToken);

        public async Task<DocumentWrite> ReplaceAsync(string vesselId, JsonObject document, string ifMatch, CancellationToken cancellationToken)
        {
            if (!_done)
            {
                _done = true;
                StoredDocument current = (await inner.ReadAsync(vesselId, id, cancellationToken))!;
                JsonObject changed = (JsonObject)current.Body.DeepClone();
                changed["title"] = "Edited meanwhile";
                await inner.ReplaceAsync(vesselId, changed, current.ETag, cancellationToken);
            }

            return await inner.ReplaceAsync(vesselId, document, ifMatch, cancellationToken);
        }

        public Task<DocumentWrite> DeleteAsync(string vesselId, string documentId, string? ifMatch, CancellationToken cancellationToken) => inner.DeleteAsync(vesselId, documentId, ifMatch, cancellationToken);

        public Task<DocumentWrite> DeleteBatchAsync(string vesselId, IReadOnlyList<string> ids, CancellationToken cancellationToken) => inner.DeleteBatchAsync(vesselId, ids, cancellationToken);

        public Task<IReadOnlyList<StoredDocument>> QueryAsync(string vesselId, LogbookQuery query, CancellationToken cancellationToken) => inner.QueryAsync(vesselId, query, cancellationToken);

        public Task<int> CountAsync(string vesselId, LogbookQuery query, CancellationToken cancellationToken) => inner.CountAsync(vesselId, query, cancellationToken);
    }
}

public sealed class MigrateDatesFakeFacts : MigrateDatesContract
{
    internal override ILogbookDocuments CreateDocuments() => new FakeLogbookDocuments();
}

public sealed class MigrateDatesSqliteFacts : MigrateDatesContract, IDisposable
{
    private readonly TempSqliteFile _file = new();

    internal override ILogbookDocuments CreateDocuments() => new SqliteLogbookDocuments(_file.NewDatabase(), TimeProvider.System);

    public void Dispose() => _file.Dispose();
}
