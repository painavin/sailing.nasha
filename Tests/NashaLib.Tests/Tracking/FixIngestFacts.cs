/*
 * Module Name
 *
 *      FixIngestFacts.cs
 *
 * Abstract
 *
 *      The ingest core (decision #84, T4, T5, X4), step by step: validation, the bounded stored-fix read, the chunked
 *      write, the raw payload, the audit entry, dry runs and repeated, late and racing delivery. Synthetic data only.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

using Microsoft.Extensions.Time.Testing;

using NashaLib.Domain;
using NashaLib.Domain.Tracking;
using NashaLib.Storage;
using NashaLib.Storage.InMemory;
using NashaLib.Tracking;

using Xunit;

namespace NashaLib.Tests;

public class FixIngestFacts
{
    internal static readonly DateTimeOffset Now = new(2026, 12, 10, 12, 0, 0, TimeSpan.Zero);

    private static readonly DateTimeOffset _noon = new(2025, 6, 15, 12, 0, 0, TimeSpan.Zero);

    private static readonly byte[] _file = Encoding.UTF8.GetBytes("<kml>synthetic</kml>");

    private static CancellationToken None => CancellationToken.None;

    private readonly RecordingFixStore _store = new();

    private readonly InMemoryRawPayloadStore _raw = new();

    private readonly InMemoryAuditLog _audit = new();

    private FixIngest Ingest(IFixStore? store = null) => new(store ?? _store, _raw, _audit, new FakeTimeProvider(Now));

    private static SourceDescriptor Import { get; } = new(Vessels.Nasha, "inreach-1", FixSourceKind.Import);

    private static PositionFix Fix(string id, DateTimeOffset time) => PositionFixFacts.Fix(id, time);

    private static FixIngestRequest Request(IReadOnlyList<PositionFix> fixes, bool dryRun = false, RawPayload? raw = null, DateTimeOffset? notBefore = null) =>
        new(Import, fixes, "cli") { DryRun = dryRun, RawPayload = raw, NotBefore = notBefore };

    private static RawPayload Kml => new(_file, "application/vnd.google-earth.kml+xml") { FileName = "export.kml" };

    private async Task<FixIngestResult> RunAsync(FixIngestRequest request, IFixStore? store = null)
    {
        var result = await Ingest(store).IngestAsync(request, None);
        Assert.True(result.IsSuccess, result.ToString());
        return result.Value;
    }

    // Step 1: validation

    [Fact]
    public async Task ABadFixRefusesTheWholeRequestAndSaysWhichRuleAndHowManyButNoValue()
    {
        var bad = Fix("2", _noon) with { Latitude = 123.456 };

        var result = await Ingest().IngestAsync(Request([Fix("1", _noon), bad, bad with { SourceFixId = "3" }], raw: Kml), None);

        Assert.Equal(ErrorKind.Validation, result.Error!.Kind);
        Assert.Contains("2 of 3 fix(es) broke a rule", result.Error.Message, StringComparison.Ordinal);
        Assert.Contains("latitude", result.Error.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("123", result.Error.Message, StringComparison.Ordinal);
        Assert.Empty(_store.Writes);
        Assert.Empty(_store.Reads);
        Assert.Equal(0, _raw.Count);
        Assert.Empty(_audit.Entries);
    }

    [Fact]
    public void AFixThatDoesNotMatchTheRequestsSourceIsARuleBreak()
    {
        var wrongKind = Fix("1", _noon) with { SourceKind = FixSourceKind.Push };
        var wrongSource = Fix("2", _noon) with { Source = "other" };

        var error = FixIngest.Validate(Request([wrongKind, wrongSource]));

        Assert.Equal(ErrorKind.Validation, error!.Kind);
        Assert.Contains("2 of 2", error.Message, StringComparison.Ordinal);
        Assert.Contains("does not match", error.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("")]
    [InlineData("Navin Pai")]
    [InlineData("navin@example.com")]
    public void RequestedByMustBeAShortLabelNotAPerson(string label)
    {
        Assert.Equal(ErrorKind.Validation, FixIngest.Validate(new FixIngestRequest(Import, [], label))!.Kind);
    }

    [Theory]
    [InlineData("cli")]
    [InlineData("checkin")]
    [InlineData("poller:inreach-1")]
    public void TheUsualRequestedByLabelsPass(string label)
    {
        Assert.Null(FixIngest.Validate(new FixIngestRequest(Import, [Fix("1", _noon)], label)));
    }

    [Fact]
    public void AnUnknownVesselIsNotFoundAndAnEmptyRawPayloadIsRefused()
    {
        Assert.Equal(ErrorKind.NotFound, FixIngest.Validate(new FixIngestRequest(Import with { VesselId = "pirate" }, [], "cli"))!.Kind);
        Assert.Equal(ErrorKind.Validation, FixIngest.Validate(Request([], raw: new RawPayload(Array.Empty<byte>(), "text/plain")))!.Kind);
    }

    [Fact]
    public async Task AMissingStoreStopsEvenADryRun()
    {
        var store = new RecordingFixStore { NotReady = true };

        var result = await Ingest(store).IngestAsync(Request([Fix("1", _noon)], dryRun: true), None);

        Assert.Equal(ErrorKind.NotFound, result.Error!.Kind);
        Assert.Empty(store.Reads);
    }

    // Classification

    [Fact]
    public void FixesBeforeTheCutoffInTheFutureOrRepeatedAreCountedAndTheRestAreOldestFirst()
    {
        var request = Request(
            [Fix("5", _noon.AddHours(2)), Fix("1", _noon.AddDays(-30)), Fix("4", _noon), Fix("4", _noon), Fix("9", Now.AddDays(2)), Fix("3", _noon)],
            notBefore: _noon);

        var accepted = FixIngest.Classify(request, Now);

        Assert.Equal(["inreach-1:3", "inreach-1:4", "inreach-1:5"], accepted.Fixes.Select(fix => fix.Id));
        Assert.Equal(1, accepted.Rejected[FixRejectReason.BeforeCutoff]);
        Assert.Equal(1, accepted.Rejected[FixRejectReason.InFuture]);
        Assert.Equal(1, accepted.Rejected[FixRejectReason.DuplicateInRequest]);
    }

    [Fact]
    public void AFixExactlyAtTheCutoffAndExactlyAtTheFutureLimitAreKept()
    {
        var atLimit = Fix("2", Now + PositionFix.MaxFutureSkew);

        var accepted = FixIngest.Classify(Request([Fix("1", _noon), atLimit, Fix("3", Now + PositionFix.MaxFutureSkew + TimeSpan.FromMilliseconds(1))], notBefore: _noon), Now);

        Assert.Equal(["inreach-1:1", "inreach-1:2"], accepted.Fixes.Select(fix => fix.Id));
    }

    // Step 2: the stored read

    [Fact]
    public async Task TheStoredReadIsOneQueryBoundedToTheFixesOwnSpanForThisVesselAndSource()
    {
        await RunAsync(Request([Fix("1", _noon), Fix("2", _noon.AddMinutes(10)), Fix("3", _noon.AddMinutes(5))]));

        var read = Assert.Single(_store.Reads);
        Assert.Equal((Vessels.Nasha, _noon, _noon.AddMinutes(10).AddMilliseconds(1), "inreach-1"), (read.VesselId, read.From, read.To, read.Source));
    }

    [Fact]
    public async Task AnEmptyRequestReadsAndWritesNothing()
    {
        var result = await RunAsync(Request([], raw: null));

        Assert.Equal(0, result.Received);
        Assert.Empty(_store.Reads);
        Assert.Empty(_store.Writes);
        Assert.Empty(_audit.Entries);
    }

    // Step 3: the write

    [Fact]
    public async Task ANewBatchIsWrittenOldestFirstAndCounted()
    {
        var result = await RunAsync(Request([Fix("2", _noon.AddMinutes(1)), Fix("1", _noon)]));

        Assert.Equal((2, 0, 0, 2), (result.Written, result.AlreadyStored, result.WriteDuplicates, result.Received));
        Assert.Equal(["inreach-1:1", "inreach-1:2"], Assert.Single(_store.Writes).Select(fix => fix.Id));
    }

    [Fact]
    public async Task ALargeBatchIsWrittenInChunksOfTheNamedSize()
    {
        var fixes = Enumerable.Range(0, (FixIngest.ChunkSize * 2) + 1).Select(index => Fix(index.ToString(System.Globalization.CultureInfo.InvariantCulture), _noon.AddSeconds(index))).ToList();

        var result = await RunAsync(Request(fixes));

        Assert.Equal([FixIngest.ChunkSize, FixIngest.ChunkSize, 1], _store.Writes.Select(batch => batch.Count));
        Assert.Equal(fixes.Count, result.Written);
    }

    [Fact]
    public async Task AFailedChunkStopsTheRunAndNoAuditEntryIsAppended()
    {
        var store = new RecordingFixStore { FailWritesAfter = 1 };
        var fixes = Enumerable.Range(0, FixIngest.ChunkSize + 1).Select(index => Fix(index.ToString(System.Globalization.CultureInfo.InvariantCulture), _noon.AddSeconds(index))).ToList();

        var result = await Ingest(store).IngestAsync(Request(fixes), None);

        Assert.True(result.IsFailure);
        Assert.Empty(_audit.Entries);
    }

    // Repeated, late and racing delivery (T5)

    [Fact]
    public async Task TheSameRequestTwiceWritesNothingTheSecondTimeAndAuditsOnce()
    {
        var fixes = new[] { Fix("1", _noon), Fix("2", _noon.AddMinutes(1)) };
        await RunAsync(Request(fixes, raw: Kml));

        var again = await RunAsync(Request(fixes, raw: Kml));

        Assert.Equal((0, 2, 0), (again.Written, again.AlreadyStored, again.ToWrite));
        Assert.Single(_store.Writes);
        Assert.Single(_audit.Entries);
    }

    [Fact]
    public async Task AFixOlderThanEverythingStoredIsAcceptedWithItsOwnTime()
    {
        await RunAsync(Request([Fix("5", _noon)]));

        var late = await RunAsync(Request([Fix("1", _noon.AddDays(-40))]));

        Assert.Equal(1, late.Written);
        var all = (await _store.ReadAsync(new FixRangeQuery(Vessels.Nasha, DateTimeOffset.UnixEpoch, Now), None)).Value;
        Assert.Equal(_noon.AddDays(-40), all[0].Time);
    }

    [Fact]
    public async Task AMixOfNewAndStoredFixesWritesOnlyTheNewOnes()
    {
        await RunAsync(Request([Fix("1", _noon), Fix("3", _noon.AddMinutes(2))]));

        var mixed = await RunAsync(Request([Fix("1", _noon), Fix("2", _noon.AddMinutes(1)), Fix("3", _noon.AddMinutes(2))]));

        Assert.Equal((1, 2), (mixed.Written, mixed.AlreadyStored));
        Assert.Equal(["inreach-1:2"], _store.Writes[^1].Select(fix => fix.Id));
    }

    [Fact]
    public async Task TwoWritersRacingOnTheSameFixesStoreOneDocumentAndTheLoserCountsDuplicates()
    {
        var fixes = new[] { Fix("1", _noon), Fix("2", _noon.AddMinutes(1)) };
        var first = new RecordingFixStore();
        // The second writer's read ran before the first wrote, so it sees nothing stored and tries to write.
        var second = new RecordingFixStore { ReadsReturnNothing = true };
        second.ShareStorageWith(first);

        await RunAsync(Request(fixes), first);
        var loser = await RunAsync(Request(fixes), second);

        Assert.Equal((0, 2, 0), (loser.Written, loser.WriteDuplicates, loser.AlreadyStored));
        Assert.Equal(2, (await first.ReadAsync(new FixRangeQuery(Vessels.Nasha, DateTimeOffset.UnixEpoch, Now), None)).Value.Count);
        Assert.Single(_audit.Entries);
    }

    // Step 4: the raw payload

    [Fact]
    public async Task TheRawPayloadIsKeptAndEveryNewFixPointsAtItByNameAndSourceFixId()
    {
        var result = await RunAsync(Request([Fix("1", _noon), Fix("2", _noon.AddMinutes(1))], raw: Kml));

        Assert.StartsWith("raw/inreach-1/2025/06/", result.RawPayloadName, StringComparison.Ordinal);
        Assert.EndsWith(".kml.gz", result.RawPayloadName, StringComparison.Ordinal);
        Assert.Equal((long)_file.Length, result.RawBytesKept);
        Assert.True(result.RawPayloadCreated);
        Assert.Equal([$"{result.RawPayloadName}#1", $"{result.RawPayloadName}#2"], _store.Writes.Single().Select(fix => fix.RawRef));
        var stored = (await _store.ReadAsync(new FixRangeQuery(Vessels.Nasha, DateTimeOffset.UnixEpoch, Now), None)).Value;
        Assert.Equal($"{result.RawPayloadName}#1", stored[0].RawRef);
        using var content = (await _raw.OpenReadAsync(result.RawPayloadName!, None)).Value;
        using var plain = new System.IO.MemoryStream();
        await content.CopyToAsync(plain);
        Assert.Equal(_file, plain.ToArray());
    }

    [Fact]
    public async Task TheSameFileImportedTwiceIsOneBlobAndTheSecondRunWritesNoFixes()
    {
        var fixes = new[] { Fix("1", _noon) };
        var first = await RunAsync(Request(fixes, raw: Kml));

        var second = await RunAsync(Request(fixes, raw: Kml));

        Assert.Equal(1, _raw.Count);
        Assert.Equal(first.RawPayloadName, second.RawPayloadName);
        Assert.False(second.RawPayloadCreated);
        Assert.Equal(0, second.Written);
    }

    [Fact]
    public async Task ACutoffDoesNotRenameTheRawFileBecauseItsDateComesFromTheEarliestFixHandedIn()
    {
        var fixes = new[] { Fix("1", _noon.AddDays(-90)), Fix("2", _noon) };

        var all = await RunAsync(Request(fixes, dryRun: false, raw: Kml));
        var cut = await RunAsync(Request(fixes, dryRun: false, raw: Kml, notBefore: _noon));

        Assert.Equal(all.RawPayloadName, cut.RawPayloadName);
        Assert.Contains("/2025/03/", all.RawPayloadName, StringComparison.Ordinal);
    }

    [Fact]
    public async Task WithNoFixesTheRawFileIsDatedByReceipt()
    {
        var result = await RunAsync(Request([], raw: Kml));

        Assert.Contains("/2026/12/", result.RawPayloadName, StringComparison.Ordinal);
    }

    // Step 5: the audit entry

    [Fact]
    public async Task OneAuditEntryPerWritingRequestWithCountsOnly()
    {
        await RunAsync(Request([Fix("1", _noon), Fix("2", _noon.AddMinutes(1))], raw: Kml));

        var entry = Assert.Single(_audit.Entries);
        Assert.Equal((AuditActions.TelemetryImport, "cli", Vessels.Nasha, "fixes", "inreach-1"), (entry.Action, entry.Actor, entry.VesselId, entry.TargetType, entry.TargetId));
        Assert.Equal(["written:2"], entry.ChangedFields);
    }

    [Fact]
    public async Task APushOrAPollIsAuditedAsTelemetryIngest()
    {
        var push = new FixIngestRequest(new SourceDescriptor(Vessels.Nasha, "signalk-1", FixSourceKind.Push), [Fix("1", _noon) with { Source = "signalk-1", SourceKind = FixSourceKind.Push }], "checkin");

        await RunAsync(push);

        Assert.Equal((AuditActions.TelemetryIngest, "checkin"), (Assert.Single(_audit.Entries).Action, _audit.Entries[0].Actor));
    }

    [Fact]
    public async Task ADryRunAndANoOpAppendNoAuditEntry()
    {
        var fixes = new[] { Fix("1", _noon) };

        await RunAsync(Request(fixes, dryRun: true, raw: Kml));
        Assert.Empty(_audit.Entries);

        await RunAsync(Request(fixes));
        await RunAsync(Request(fixes));
        Assert.Single(_audit.Entries);
    }

    [Fact]
    public async Task AFailedAuditAppendSurfacesAsAnException()
    {
        var ingest = new FixIngest(_store, _raw, new ThrowingAuditLog(), new FakeTimeProvider(Now));

        await Assert.ThrowsAsync<InvalidOperationException>(() => ingest.IngestAsync(Request([Fix("1", _noon)]), None));
    }

    // Dry run

    [Fact]
    public async Task ADryRunReadsButWritesNothingNotEvenTheRawPayload()
    {
        await RunAsync(Request([Fix("1", _noon)]));
        var writesBefore = _store.Writes.Count;

        var dry = await RunAsync(Request([Fix("1", _noon), Fix("2", _noon.AddMinutes(1))], dryRun: true, raw: Kml));

        Assert.Equal((true, 1, 1, 0), (dry.DryRun, dry.AlreadyStored, dry.ToWrite, dry.Written));
        Assert.Equal(writesBefore, _store.Writes.Count);
        Assert.Equal(0, _raw.Count);
        Assert.Null(dry.RawPayloadName);
        Assert.Single(_audit.Entries);
    }

    [Fact]
    public async Task TheResultCarriesTheSpanOfTheAcceptedFixesAndTimings()
    {
        var result = await RunAsync(Request([Fix("1", _noon.AddDays(-5)), Fix("2", _noon), Fix("3", _noon.AddHours(1))], notBefore: _noon));

        Assert.Equal((_noon, _noon.AddHours(1), 1), (result.FirstFix, result.LastFix, result.RejectedTotal));
        Assert.Equal(2, result.Accepted);
        Assert.True(result.Elapsed >= TimeSpan.Zero);
    }

    private sealed class ThrowingAuditLog : IAuditLog
    {
        public Task AppendAsync(AuditEntry entry, CancellationToken cancellationToken) => throw new InvalidOperationException("The audit log is down.");
    }
}

// An InMemoryFixStore that remembers what it was asked and can misbehave on purpose.
internal sealed class RecordingFixStore : IFixStore
{
    private InMemoryFixStore _inner = new();

    public List<IReadOnlyList<PositionFix>> Writes { get; } = [];

    public List<FixRangeQuery> Reads { get; } = [];

    public bool NotReady { get; init; }

    public bool ReadsReturnNothing { get; init; }

    public int? FailWritesAfter { get; init; }

    public void ShareStorageWith(RecordingFixStore other) => _inner = other._inner;

    public Task<Result> CheckReadyAsync(CancellationToken cancellationToken) =>
        NotReady ? Task.FromResult<Result>(Error.NotFound("The container doesn't exist. Nothing was created.")) : _inner.CheckReadyAsync(cancellationToken);

    public Task<Result<FixWriteCounts>> WriteAsync(IReadOnlyList<PositionFix> fixes, CancellationToken cancellationToken)
    {
        if (FailWritesAfter is { } limit && Writes.Count >= limit)
        {
            return Task.FromResult<Result<FixWriteCounts>>(Error.Validation("The store refused the write."));
        }

        Writes.Add(fixes.ToList());
        return _inner.WriteAsync(fixes, cancellationToken);
    }

    public Task<Result<IReadOnlyList<PositionFix>>> ReadAsync(FixRangeQuery query, CancellationToken cancellationToken)
    {
        Reads.Add(query);
        return ReadsReturnNothing
            ? Task.FromResult<Result<IReadOnlyList<PositionFix>>>(Array.Empty<PositionFix>())
            : _inner.ReadAsync(query, cancellationToken);
    }

    public Task<Result<IReadOnlyList<FixCount>>> CountAsync(string vesselId, string? source, CancellationToken cancellationToken) =>
        _inner.CountAsync(vesselId, source, cancellationToken);

    public Task<Result<int>> DeleteVesselAsync(string vesselId, CancellationToken cancellationToken) =>
        _inner.DeleteVesselAsync(vesselId, cancellationToken);
}
