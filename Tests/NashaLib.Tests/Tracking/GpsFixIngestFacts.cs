/*
 * Module Name
 *
 *      GpsFixIngestFacts.cs
 *
 * Reference
 *
 *      docs/architecture/tracking/position-data.md section 9
 *      docs/architecture/tracking/position-data.md section 1
 *      docs/architecture/common/security.md section 1
 *
 * Abstract
 *
 *      The ingest core, step by step: validation, the bounded stored-GPS-fix
 *      read, the chunked write, the raw payload, the audit entry, dry runs and
 *      repeated, late and racing delivery. Synthetic data only.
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
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using NashaLib.Common;
using NashaLib.Tracking;
using Xunit;

namespace NashaLib.Tests;

public class GpsFixIngestFacts
{
    internal static readonly DateTimeOffset Now = new(
        2026,
        12,
        10,
        12,
        0,
        0,
        TimeSpan.Zero
    );

    private static readonly DateTimeOffset _noon = new(
        2025,
        6,
        15,
        12,
        0,
        0,
        TimeSpan.Zero
    );

    private static readonly byte[] _file = Encoding.UTF8.GetBytes(
        "<kml>synthetic</kml>"
    );

    private static CancellationToken None => CancellationToken.None;

    private readonly RecordingGpsFixStore _store = new();

    private readonly InMemoryRawPayloadStore _raw = new();

    private readonly InMemoryAuditLog _audit = new();

    private GpsFixIngest Ingest(IGpsFixStore? store = null) =>
        new(store ?? _store, _raw, _audit, new FakeTimeProvider(Now));

    private static SourceDescriptor Import { get; } =
        new(Vessels.Nasha, "inreach-1", GpsFixSourceKind.Import);

    private static GpsFix MakeGpsFix(string id, DateTimeOffset time) =>
        GpsFixFacts.MakeGpsFix(id, time);

    private static GpsFixIngestRequest Request(
        IReadOnlyList<GpsFix> gpsFixes,
        bool dryRun = false,
        RawPayload? raw = null,
        DateTimeOffset? notBefore = null
    ) =>
        new(Import, gpsFixes, "cli")
        {
            DryRun = dryRun,
            RawPayload = raw,
            NotBefore = notBefore,
        };

    private static RawPayload Kml =>
        new(_file, "application/vnd.google-earth.kml+xml")
        {
            FileName = "export.kml",
        };

    private async Task<GpsFixIngestResult> RunAsync(
        GpsFixIngestRequest request,
        IGpsFixStore? store = null
    )
    {
        Result<GpsFixIngestResult> result = await Ingest(store)
            .IngestAsync(request, None);
        Assert.True(result.IsSuccess, result.ToString());
        return result.Value;
    }

    // Step 1: validation

    [Fact]
    public async Task ABadGpsFixRefusesTheWholeRequestAndSaysWhichRuleAndHowManyButNoValue()
    {
        GpsFix bad = MakeGpsFix("2", _noon) with { Latitude = 123.456 };

        Result<GpsFixIngestResult> result = await Ingest()
            .IngestAsync(
                Request(
                    [
                        MakeGpsFix("1", _noon),
                        bad,
                        bad with
                        {
                            SourceGpsFixId = "3",
                        },
                    ],
                    raw: Kml
                ),
                None
            );

        Assert.Equal(ErrorKind.Validation, result.Error!.Kind);
        Assert.Contains(
            "2 of 3 GPS fix(es) broke a rule",
            result.Error.Message,
            StringComparison.Ordinal
        );
        Assert.Contains(
            "latitude",
            result.Error.Message,
            StringComparison.Ordinal
        );
        Assert.DoesNotContain(
            "123",
            result.Error.Message,
            StringComparison.Ordinal
        );
        Assert.Empty(_store.Writes);
        Assert.Empty(_store.Reads);
        Assert.Equal(0, _raw.Count);
        Assert.Empty(_audit.Entries);
    }

    [Fact]
    public void AGpsFixThatDoesNotMatchTheRequestsSourceIsARuleBreak()
    {
        GpsFix wrongKind = MakeGpsFix("1", _noon) with
        {
            SourceKind = GpsFixSourceKind.Push,
        };
        GpsFix wrongSource = MakeGpsFix("2", _noon) with { Source = "other" };

        Error? error = GpsFixIngest.Validate(Request([wrongKind, wrongSource]));

        Assert.Equal(ErrorKind.Validation, error!.Kind);
        Assert.Contains("2 of 2", error.Message, StringComparison.Ordinal);
        Assert.Contains(
            "does not match",
            error.Message,
            StringComparison.Ordinal
        );
    }

    [Theory]
    [InlineData("")]
    [InlineData("Navin Pai")]
    [InlineData("navin@example.com")]
    public void RequestedByMustBeAShortLabelNotAPerson(string label)
    {
        Assert.Equal(
            ErrorKind.Validation,
            GpsFixIngest
                .Validate(new GpsFixIngestRequest(Import, [], label))!
                .Kind
        );
    }

    [Theory]
    [InlineData("cli")]
    [InlineData("checkin")]
    [InlineData("poller:inreach-1")]
    public void TheUsualRequestedByLabelsPass(string label)
    {
        Assert.Null(
            GpsFixIngest.Validate(
                new GpsFixIngestRequest(Import, [MakeGpsFix("1", _noon)], label)
            )
        );
    }

    [Fact]
    public void AnUnknownVesselIsNotFoundAndAnEmptyRawPayloadIsRefused()
    {
        Assert.Equal(
            ErrorKind.NotFound,
            GpsFixIngest
                .Validate(
                    new GpsFixIngestRequest(
                        Import with
                        {
                            VesselId = "pirate",
                        },
                        [],
                        "cli"
                    )
                )!
                .Kind
        );
        Assert.Equal(
            ErrorKind.Validation,
            GpsFixIngest
                .Validate(
                    Request(
                        [],
                        raw: new RawPayload(Array.Empty<byte>(), "text/plain")
                    )
                )!
                .Kind
        );
    }

    [Fact]
    public async Task AMissingStoreStopsEvenADryRun()
    {
        RecordingGpsFixStore store = new() { NotReady = true };

        Result<GpsFixIngestResult> result = await Ingest(store)
            .IngestAsync(Request([MakeGpsFix("1", _noon)], dryRun: true), None);

        Assert.Equal(ErrorKind.NotFound, result.Error!.Kind);
        Assert.Empty(store.Reads);
    }

    // Classification

    [Fact]
    public void GpsFixesBeforeTheCutoffInTheFutureOrRepeatedAreCountedAndTheRestAreOldestFirst()
    {
        GpsFixIngestRequest request = Request(
            [
                MakeGpsFix("5", _noon.AddHours(2)),
                MakeGpsFix("1", _noon.AddDays(-30)),
                MakeGpsFix("4", _noon),
                MakeGpsFix("4", _noon),
                MakeGpsFix("9", Now.AddDays(2)),
                MakeGpsFix("3", _noon),
            ],
            notBefore: _noon
        );

        GpsFixIngest.Accepted accepted = GpsFixIngest.Classify(request, Now);

        Assert.Equal(
            ["inreach-1:3", "inreach-1:4", "inreach-1:5"],
            accepted.GpsFixes.Select(gpsFix => gpsFix.Id)
        );
        Assert.Equal(1, accepted.Rejected[GpsFixRejectReason.BeforeCutoff]);
        Assert.Equal(1, accepted.Rejected[GpsFixRejectReason.InFuture]);
        Assert.Equal(
            1,
            accepted.Rejected[GpsFixRejectReason.DuplicateInRequest]
        );
    }

    [Fact]
    public void AGpsFixExactlyAtTheCutoffAndExactlyAtTheFutureLimitAreKept()
    {
        GpsFix atLimit = MakeGpsFix("2", Now + GpsFix.MaxFutureSkew);

        GpsFixIngest.Accepted accepted = GpsFixIngest.Classify(
            Request(
                [
                    MakeGpsFix("1", _noon),
                    atLimit,
                    MakeGpsFix(
                        "3",
                        Now
                            + GpsFix.MaxFutureSkew
                            + TimeSpan.FromMilliseconds(1)
                    ),
                ],
                notBefore: _noon
            ),
            Now
        );

        Assert.Equal(
            ["inreach-1:1", "inreach-1:2"],
            accepted.GpsFixes.Select(gpsFix => gpsFix.Id)
        );
    }

    // Step 2: the stored read

    [Fact]
    public async Task TheStoredReadIsOneQueryBoundedToTheGpsFixesOwnSpanForThisVesselAndSource()
    {
        await RunAsync(
            Request([
                MakeGpsFix("1", _noon),
                MakeGpsFix("2", _noon.AddMinutes(10)),
                MakeGpsFix("3", _noon.AddMinutes(5)),
            ])
        );

        GpsFixRangeQuery read = Assert.Single(_store.Reads);
        Assert.Equal(
            (
                Vessels.Nasha,
                _noon,
                _noon.AddMinutes(10).AddMilliseconds(1),
                "inreach-1"
            ),
            (read.VesselId, read.From, read.To, read.Source)
        );
    }

    [Fact]
    public async Task AnEmptyRequestReadsAndWritesNothing()
    {
        GpsFixIngestResult result = await RunAsync(Request([], raw: null));

        Assert.Equal(0, result.Received);
        Assert.Empty(_store.Reads);
        Assert.Empty(_store.Writes);
        Assert.Empty(_audit.Entries);
    }

    // Step 3: the write

    [Fact]
    public async Task ANewBatchIsWrittenOldestFirstAndCounted()
    {
        GpsFixIngestResult result = await RunAsync(
            Request([
                MakeGpsFix("2", _noon.AddMinutes(1)),
                MakeGpsFix("1", _noon),
            ])
        );

        Assert.Equal(
            (2, 0, 0, 2),
            (
                result.Written,
                result.AlreadyStored,
                result.WriteDuplicates,
                result.Received
            )
        );
        Assert.Equal(
            ["inreach-1:1", "inreach-1:2"],
            Assert.Single(_store.Writes).Select(gpsFix => gpsFix.Id)
        );
    }

    [Fact]
    public async Task ALargeBatchIsWrittenInChunksOfTheNamedSize()
    {
        List<GpsFix> gpsFixes = Enumerable
            .Range(0, (GpsFixIngest.ChunkSize * 2) + 1)
            .Select(index =>
                MakeGpsFix(
                    index.ToString(
                        System.Globalization.CultureInfo.InvariantCulture
                    ),
                    _noon.AddSeconds(index)
                )
            )
            .ToList();

        GpsFixIngestResult result = await RunAsync(Request(gpsFixes));

        Assert.Equal(
            [GpsFixIngest.ChunkSize, GpsFixIngest.ChunkSize, 1],
            _store.Writes.Select(batch => batch.Count)
        );
        Assert.Equal(gpsFixes.Count, result.Written);
    }

    [Fact]
    public async Task AFailedChunkStopsTheRunAndNoAuditEntryIsAppended()
    {
        RecordingGpsFixStore store = new() { FailWritesAfter = 1 };
        List<GpsFix> gpsFixes = Enumerable
            .Range(0, GpsFixIngest.ChunkSize + 1)
            .Select(index =>
                MakeGpsFix(
                    index.ToString(
                        System.Globalization.CultureInfo.InvariantCulture
                    ),
                    _noon.AddSeconds(index)
                )
            )
            .ToList();

        Result<GpsFixIngestResult> result = await Ingest(store)
            .IngestAsync(Request(gpsFixes), None);

        Assert.True(result.IsFailure);
        Assert.Empty(_audit.Entries);
    }

    // Repeated, late and racing delivery

    [Fact]
    public async Task TheSameRequestTwiceWritesNothingTheSecondTimeAndAuditsOnce()
    {
        GpsFix[] gpsFixes = new[]
        {
            MakeGpsFix("1", _noon),
            MakeGpsFix("2", _noon.AddMinutes(1)),
        };
        await RunAsync(Request(gpsFixes, raw: Kml));

        GpsFixIngestResult again = await RunAsync(Request(gpsFixes, raw: Kml));

        Assert.Equal(
            (0, 2, 0),
            (again.Written, again.AlreadyStored, again.ToWrite)
        );
        Assert.Single(_store.Writes);
        Assert.Single(_audit.Entries);
    }

    [Fact]
    public async Task AGpsFixOlderThanEverythingStoredIsAcceptedWithItsOwnTime()
    {
        await RunAsync(Request([MakeGpsFix("5", _noon)]));

        GpsFixIngestResult late = await RunAsync(
            Request([MakeGpsFix("1", _noon.AddDays(-40))])
        );

        Assert.Equal(1, late.Written);
        IReadOnlyList<GpsFix> all = (
            await _store.ReadAsync(
                new GpsFixRangeQuery(
                    Vessels.Nasha,
                    DateTimeOffset.UnixEpoch,
                    Now
                ),
                None
            )
        ).Value;
        Assert.Equal(_noon.AddDays(-40), all[0].Time);
    }

    [Fact]
    public async Task AMixOfNewAndStoredGpsFixesWritesOnlyTheNewOnes()
    {
        await RunAsync(
            Request([
                MakeGpsFix("1", _noon),
                MakeGpsFix("3", _noon.AddMinutes(2)),
            ])
        );

        GpsFixIngestResult mixed = await RunAsync(
            Request([
                MakeGpsFix("1", _noon),
                MakeGpsFix("2", _noon.AddMinutes(1)),
                MakeGpsFix("3", _noon.AddMinutes(2)),
            ])
        );

        Assert.Equal((1, 2), (mixed.Written, mixed.AlreadyStored));
        Assert.Equal(
            ["inreach-1:2"],
            _store.Writes[^1].Select(gpsFix => gpsFix.Id)
        );
    }

    [Fact]
    public async Task TwoWritersRacingOnTheSameGpsFixesStoreOneDocumentAndTheLoserCountsDuplicates()
    {
        GpsFix[] gpsFixes = new[]
        {
            MakeGpsFix("1", _noon),
            MakeGpsFix("2", _noon.AddMinutes(1)),
        };
        RecordingGpsFixStore first = new();
        // The second writer's read ran before the first wrote, so it sees
        // nothing stored and tries to write.
        RecordingGpsFixStore second = new() { ReadsReturnNothing = true };
        second.ShareStorageWith(first);

        await RunAsync(Request(gpsFixes), first);
        GpsFixIngestResult loser = await RunAsync(Request(gpsFixes), second);

        Assert.Equal(
            (0, 2, 0),
            (loser.Written, loser.WriteDuplicates, loser.AlreadyStored)
        );
        Assert.Equal(
            2,
            (
                await first.ReadAsync(
                    new GpsFixRangeQuery(
                        Vessels.Nasha,
                        DateTimeOffset.UnixEpoch,
                        Now
                    ),
                    None
                )
            )
                .Value
                .Count
        );
        Assert.Single(_audit.Entries);
    }

    // Step 4: the raw payload

    [Fact]
    public async Task TheRawPayloadIsKeptAndEveryNewGpsFixPointsAtItByNameAndSourceGpsFixId()
    {
        GpsFixIngestResult result = await RunAsync(
            Request(
                [MakeGpsFix("1", _noon), MakeGpsFix("2", _noon.AddMinutes(1))],
                raw: Kml
            )
        );

        Assert.StartsWith(
            "raw/inreach-1/2025/06/",
            result.RawPayloadName,
            StringComparison.Ordinal
        );
        Assert.EndsWith(
            ".kml.gz",
            result.RawPayloadName,
            StringComparison.Ordinal
        );
        Assert.Equal((long)_file.Length, result.RawBytesKept);
        Assert.True(result.RawPayloadCreated);
        Assert.Equal(
            [$"{result.RawPayloadName}#1", $"{result.RawPayloadName}#2"],
            _store.Writes.Single().Select(gpsFix => gpsFix.RawRef)
        );
        IReadOnlyList<GpsFix> stored = (
            await _store.ReadAsync(
                new GpsFixRangeQuery(
                    Vessels.Nasha,
                    DateTimeOffset.UnixEpoch,
                    Now
                ),
                None
            )
        ).Value;
        Assert.Equal($"{result.RawPayloadName}#1", stored[0].RawRef);
        using Stream content = (
            await _raw.OpenReadAsync(result.RawPayloadName!, None)
        ).Value;
        using MemoryStream plain = new();
        await content.CopyToAsync(plain);
        Assert.Equal(_file, plain.ToArray());
    }

    [Fact]
    public async Task TheSameFileImportedTwiceIsOneBlobAndTheSecondRunWritesNoGpsFixes()
    {
        GpsFix[] gpsFixes = new[] { MakeGpsFix("1", _noon) };
        GpsFixIngestResult first = await RunAsync(Request(gpsFixes, raw: Kml));

        GpsFixIngestResult second = await RunAsync(Request(gpsFixes, raw: Kml));

        Assert.Equal(1, _raw.Count);
        Assert.Equal(first.RawPayloadName, second.RawPayloadName);
        Assert.False(second.RawPayloadCreated);
        Assert.Equal(0, second.Written);
    }

    [Fact]
    public async Task ACutoffDoesNotRenameTheRawFileBecauseItsDateComesFromTheEarliestGpsFixHandedIn()
    {
        GpsFix[] gpsFixes = new[]
        {
            MakeGpsFix("1", _noon.AddDays(-90)),
            MakeGpsFix("2", _noon),
        };

        GpsFixIngestResult all = await RunAsync(
            Request(gpsFixes, dryRun: false, raw: Kml)
        );
        GpsFixIngestResult cut = await RunAsync(
            Request(gpsFixes, dryRun: false, raw: Kml, notBefore: _noon)
        );

        Assert.Equal(all.RawPayloadName, cut.RawPayloadName);
        Assert.Contains(
            "/2025/03/",
            all.RawPayloadName,
            StringComparison.Ordinal
        );
    }

    [Fact]
    public async Task WithNoGpsFixesTheRawFileIsDatedByReceipt()
    {
        GpsFixIngestResult result = await RunAsync(Request([], raw: Kml));

        Assert.Contains(
            "/2026/12/",
            result.RawPayloadName,
            StringComparison.Ordinal
        );
    }

    // Step 5: the audit entry

    [Fact]
    public async Task OneAuditEntryPerWritingRequestWithCountsOnly()
    {
        await RunAsync(
            Request(
                [MakeGpsFix("1", _noon), MakeGpsFix("2", _noon.AddMinutes(1))],
                raw: Kml
            )
        );

        AuditEntry entry = Assert.Single(_audit.Entries);
        Assert.Equal(
            (
                AuditActions.TelemetryImport,
                "cli",
                Vessels.Nasha,
                "gpsFixes",
                "inreach-1"
            ),
            (
                entry.Action,
                entry.Actor,
                entry.VesselId,
                entry.TargetType,
                entry.TargetId
            )
        );
        Assert.Equal(["written:2"], entry.ChangedFields);
    }

    [Fact]
    public async Task APushOrAPollIsAuditedAsTelemetryIngest()
    {
        GpsFixIngestRequest push = new(
            new SourceDescriptor(
                Vessels.Nasha,
                "signalk-1",
                GpsFixSourceKind.Push
            ),
            [
                MakeGpsFix("1", _noon) with
                {
                    Source = "signalk-1",
                    SourceKind = GpsFixSourceKind.Push,
                },
            ],
            "checkin"
        );

        await RunAsync(push);

        Assert.Equal(
            (AuditActions.TelemetryIngest, "checkin"),
            (Assert.Single(_audit.Entries).Action, _audit.Entries[0].Actor)
        );
    }

    [Fact]
    public async Task ADryRunAndANoOpAppendNoAuditEntry()
    {
        GpsFix[] gpsFixes = new[] { MakeGpsFix("1", _noon) };

        await RunAsync(Request(gpsFixes, dryRun: true, raw: Kml));
        Assert.Empty(_audit.Entries);

        await RunAsync(Request(gpsFixes));
        await RunAsync(Request(gpsFixes));
        Assert.Single(_audit.Entries);
    }

    [Fact]
    public async Task AFailedAuditAppendSurfacesAsAnException()
    {
        GpsFixIngest ingest = new(
            _store,
            _raw,
            new ThrowingAuditLog(),
            new FakeTimeProvider(Now)
        );

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            ingest.IngestAsync(Request([MakeGpsFix("1", _noon)]), None)
        );
    }

    // Dry run

    [Fact]
    public async Task ADryRunReadsButWritesNothingNotEvenTheRawPayload()
    {
        await RunAsync(Request([MakeGpsFix("1", _noon)]));
        int writesBefore = _store.Writes.Count;

        GpsFixIngestResult dry = await RunAsync(
            Request(
                [MakeGpsFix("1", _noon), MakeGpsFix("2", _noon.AddMinutes(1))],
                dryRun: true,
                raw: Kml
            )
        );

        Assert.Equal(
            (true, 1, 1, 0),
            (dry.DryRun, dry.AlreadyStored, dry.ToWrite, dry.Written)
        );
        Assert.Equal(writesBefore, _store.Writes.Count);
        Assert.Equal(0, _raw.Count);
        Assert.Null(dry.RawPayloadName);
        Assert.Single(_audit.Entries);
    }

    [Fact]
    public async Task TheResultCarriesTheSpanOfTheAcceptedGpsFixesAndTimings()
    {
        GpsFixIngestResult result = await RunAsync(
            Request(
                [
                    MakeGpsFix("1", _noon.AddDays(-5)),
                    MakeGpsFix("2", _noon),
                    MakeGpsFix("3", _noon.AddHours(1)),
                ],
                notBefore: _noon
            )
        );

        Assert.Equal(
            (_noon, _noon.AddHours(1), 1),
            (result.FirstGpsFix, result.LastGpsFix, result.RejectedTotal)
        );
        Assert.Equal(2, result.Accepted);
        Assert.True(result.Elapsed >= TimeSpan.Zero);
    }

    private sealed class ThrowingAuditLog : IAuditLog
    {
        public Task AppendAsync(
            AuditEntry entry,
            CancellationToken cancellationToken
        ) => throw new InvalidOperationException("The audit log is down.");
    }
}

// An InMemoryGpsFixStore that remembers what it was asked and can misbehave on
// purpose.
internal sealed class RecordingGpsFixStore : IGpsFixStore
{
    private InMemoryGpsFixStore _inner = new();

    public List<IReadOnlyList<GpsFix>> Writes { get; } = [];

    public List<GpsFixRangeQuery> Reads { get; } = [];

    public bool NotReady { get; init; }

    public bool ReadsReturnNothing { get; init; }

    public int? FailWritesAfter { get; init; }

    public void ShareStorageWith(RecordingGpsFixStore other) =>
        _inner = other._inner;

    public Task<Result> CheckReadyAsync(CancellationToken cancellationToken) =>
        NotReady
            ? Task.FromResult<Result>(
                Error.NotFound(
                    "The container doesn't exist. Nothing was created."
                )
            )
            : _inner.CheckReadyAsync(cancellationToken);

    public Task<Result<GpsFixWriteCounts>> WriteAsync(
        IReadOnlyList<GpsFix> gpsFixes,
        CancellationToken cancellationToken
    )
    {
        if (FailWritesAfter is { } limit && Writes.Count >= limit)
        {
            return Task.FromResult<Result<GpsFixWriteCounts>>(
                Error.Validation("The store refused the write.")
            );
        }

        Writes.Add(gpsFixes.ToList());
        return _inner.WriteAsync(gpsFixes, cancellationToken);
    }

    public Task<Result<IReadOnlyList<GpsFix>>> ReadAsync(
        GpsFixRangeQuery query,
        CancellationToken cancellationToken
    )
    {
        Reads.Add(query);
        return ReadsReturnNothing
            ? Task.FromResult<Result<IReadOnlyList<GpsFix>>>(
                Array.Empty<GpsFix>()
            )
            : _inner.ReadAsync(query, cancellationToken);
    }

    public Task<Result<GpsFixTimeBounds?>> TimeBoundsAsync(
        string vesselId,
        CancellationToken cancellationToken
    ) => _inner.TimeBoundsAsync(vesselId, cancellationToken);

    public Task<Result<int>> CountUpToAsync(
        string vesselId,
        DateTimeOffset end,
        CancellationToken cancellationToken
    ) => _inner.CountUpToAsync(vesselId, end, cancellationToken);

    public Task<Result<IReadOnlyList<GpsFixCount>>> CountAsync(
        string vesselId,
        string? source,
        CancellationToken cancellationToken
    ) => _inner.CountAsync(vesselId, source, cancellationToken);

    public Task<Result<int>> DeleteVesselAsync(
        string vesselId,
        CancellationToken cancellationToken
    ) => _inner.DeleteVesselAsync(vesselId, cancellationToken);
}
