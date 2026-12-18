/*
 * Module Name
 *
 *      TestAlarmStores.cs
 *
 * Reference
 *
 *      docs/architecture/notify/alarm-delivery.md section 10
 *
 * Abstract
 *
 *      The test alarm's small stored record: the test that is running or last
 *      ran, and a few finished ones. One document `test-alarm:{vessel}` in the
 *      logbook container, written with an ETag so two hosts cannot both advance
 *      it. It holds names, outcomes and times only: never a Pushover key, an
 *      email address or Pushover's acknowledged_by (it does hold receipts,
 *      which only the application token can use).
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
using NashaLib.Common;
using NashaLib.Logbook;

namespace NashaLib.Notify;

public sealed record TestAlarmEmailResult(
    string PersonId,
    string Label,
    bool Sent,
    string? Failure
);

public sealed record TestAlarmRun(TestAlarmState State, string StartedBy)
{
    // Names of people whose Pushover key stopped working and was cleared before
    // this test.
    public IReadOnlyList<string> ClearedNames { get; init; } = [];

    public IReadOnlyList<TestAlarmEmailResult> Emails { get; init; } = [];

    // Listed people with an alert email and no Pushover key: never rung, and
    // never part of the outcome (an email cannot be acknowledged). A record
    // stored before this field existed reads as none.
    public IReadOnlyList<string> EmailOnlyNames { get; init; } = [];

    // Things the Owner should know: a receipt that could not be read or
    // cancelled, a dead key that could not be cleared.
    public IReadOnlyList<string> Problems { get; init; } = [];

    // The "test alarm result" audit entry is written once, when the test is
    // finished.
    public bool ResultAudited { get; init; }

    // People whose receipt could not be cancelled when the run was aborted; the
    // timer retries until the receipt expires.
    public IReadOnlyList<string> CancelPendingPersonIds { get; init; } = [];

    public DateTimeOffset? CancelRetriedAt { get; init; }

    // Cancels that went through on a retry, kept for the one final audit entry.
    public int CancelRetriedOk { get; init; }
}

public sealed record TestAlarmPersonSummary(
    string Label,
    AlarmPersonState State,
    DateTimeOffset? SentAt,
    DateTimeOffset? AcknowledgedAt,
    string? Failure
);

public sealed record TestAlarmSummary(
    string Id,
    DateTimeOffset StartedAt,
    DateTimeOffset? FinishedAt,
    TestAlarmOutcome Outcome,
    bool Cancelled,
    IReadOnlyList<TestAlarmPersonSummary> People
)
{
    public IReadOnlyList<string> EmailOnlyNames { get; init; } = [];
}

public sealed record TestAlarmRecord(string VesselId)
{
    public const string DocumentType = "test-alarm";

    public TestAlarmRun? Current { get; init; }

    public IReadOnlyList<TestAlarmSummary> History { get; init; } = [];

    public static string IdOf(string vesselId) => $"{DocumentType}:{vesselId}";
}

public sealed record StoredTestAlarm(TestAlarmRecord Record, string ETag);

public interface ITestAlarmStore
{
    // Null when no test alarm was ever sent.
    Task<Result<StoredTestAlarm?>> GetAsync(
        string vesselId,
        CancellationToken cancellationToken
    );

    // A null ifMatch creates the record; false means someone else wrote first,
    // and nothing was written.
    Task<Result<bool>> TryWriteAsync(
        string vesselId,
        TestAlarmRecord record,
        string? ifMatch,
        CancellationToken cancellationToken
    );
}

internal sealed class InMemoryTestAlarmStore : ITestAlarmStore
{
    private readonly object _gate = new();

    private readonly Dictionary<
        string,
        (TestAlarmRecord Record, long Version)
    > _records = new(StringComparer.Ordinal);

    private long _version;

    public Task<Result<StoredTestAlarm?>> GetAsync(
        string vesselId,
        CancellationToken cancellationToken
    )
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!Vessels.IsKnown(vesselId))
        {
            return Task.FromResult<Result<StoredTestAlarm?>>(
                Error.NotFound("There is no such vessel.")
            );
        }

        lock (_gate)
        {
            return Task.FromResult(
                Result.Success<StoredTestAlarm?>(
                    _records.TryGetValue(
                        vesselId,
                        out (TestAlarmRecord Record, long Version) stored
                    )
                        ? new StoredTestAlarm(
                            stored.Record,
                            ETagOf(stored.Version)
                        )
                        : null
                )
            );
        }
    }

    public Task<Result<bool>> TryWriteAsync(
        string vesselId,
        TestAlarmRecord record,
        string? ifMatch,
        CancellationToken cancellationToken
    )
    {
        cancellationToken.ThrowIfCancellationRequested();
        ArgumentNullException.ThrowIfNull(record);
        if (!Vessels.IsKnown(vesselId))
        {
            return Task.FromResult<Result<bool>>(
                Error.NotFound("There is no such vessel.")
            );
        }

        lock (_gate)
        {
            bool exists = _records.TryGetValue(
                vesselId,
                out (TestAlarmRecord Record, long Version) stored
            );
            if (
                ifMatch is null
                    ? exists
                    : !exists || ETagOf(stored.Version) != ifMatch
            )
            {
                return Task.FromResult(Result.Success(false));
            }

            _records[vesselId] = (record, ++_version);
            return Task.FromResult(Result.Success(true));
        }
    }

    private static string ETagOf(long version) =>
        version.ToString(CultureInfo.InvariantCulture);
}

internal sealed class CosmosTestAlarmStore(ILogbookDocuments documents)
    : ITestAlarmStore
{
    public async Task<Result<StoredTestAlarm?>> GetAsync(
        string vesselId,
        CancellationToken cancellationToken
    )
    {
        if (!Vessels.IsKnown(vesselId))
        {
            return Error.NotFound("There is no such vessel.");
        }

        StoredDocument? stored = await documents.ReadAsync(
            vesselId,
            TestAlarmRecord.IdOf(vesselId),
            cancellationToken
        );
        return Result.Success<StoredTestAlarm?>(
            stored is null
                ? null
                : new StoredTestAlarm(
                    FromDocument(vesselId, stored.Body),
                    stored.ETag
                )
        );
    }

    public async Task<Result<bool>> TryWriteAsync(
        string vesselId,
        TestAlarmRecord record,
        string? ifMatch,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(record);
        if (!Vessels.IsKnown(vesselId))
        {
            return Error.NotFound("There is no such vessel.");
        }

        JsonObject body = JsonSerializer
            .SerializeToNode(record, StorageJson.Options)
            ?.AsObject()
            ?? throw new InvalidOperationException(
                "The test alarm record serialised to nothing."
            );
        JsonObject document = new()
        {
            [CosmosDocumentMapping.IdProperty] = TestAlarmRecord.IdOf(vesselId),
            [CosmosDocumentMapping.TypeProperty] = TestAlarmRecord.DocumentType,
            [CosmosDocumentMapping.VesselIdProperty] = vesselId,
        };
        foreach ((string? name, JsonNode? value) in body.ToList())
        {
            if (name is CosmosDocumentMapping.VesselIdProperty)
            {
                continue;
            }

            body.Remove(name);
            document[name] = value;
        }

        DocumentWrite written = ifMatch is null
            ? await documents.CreateAsync(vesselId, document, cancellationToken)
            : await documents.ReplaceAsync(
                vesselId,
                document,
                ifMatch,
                cancellationToken
            );
        return written.Status == DocumentStatus.Ok;
    }

    private static TestAlarmRecord FromDocument(
        string vesselId,
        JsonObject document
    )
    {
        string id = document[CosmosDocumentMapping.IdProperty]?.ToString()
            ?? "(no id)";
        JsonObject body = new();
        foreach ((string? name, JsonNode? value) in document)
        {
            if (
                name
                    is CosmosDocumentMapping.IdProperty
                        or CosmosDocumentMapping.TypeProperty
                || name.StartsWith('_')
            )
            {
                continue;
            }

            body[name] = value?.DeepClone();
        }

        TestAlarmRecord record;
        try
        {
            record = body.Deserialize<TestAlarmRecord>(StorageJson.Options)
                ?? throw new InvalidDataException(
                    $"Test alarm record {id} is empty."
                );
        }
        catch (JsonException refused)
        {
            throw new InvalidDataException(
                $"In test alarm record {id} at {refused.Path}: {refused.Message}",
                refused
            );
        }

        if (record.VesselId != vesselId || id != TestAlarmRecord.IdOf(vesselId))
        {
            throw new InvalidDataException(
                $"In test alarm record {id} at vesselId or id: not the record of '{vesselId}'."
            );
        }

        return record;
    }
}
