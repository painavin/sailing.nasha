/*
 * Module Name
 *
 *      PushSourceIngestFacts.cs
 *
 * Reference
 *
 *      docs/architecture/tracking/position-data.md section 9
 *
 * Abstract
 *
 *      Proves the ingest core is one core: a test-only push door builds
 *      GPS fixes the way the Signal K check-in will and calls the same
 *      IGpsFixIngest the Garmin import uses. Small batches are cheap, repeats
 *      are no-ops, late GPS fixes are accepted, and two sources with the same
 *      source GPS fix id do not collide.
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
using Microsoft.Extensions.Time.Testing;
using NashaLib.Common;
using NashaLib.Tracking;
using Xunit;

namespace NashaLib.Tests;

public class PushSourceIngestFacts
{
    private static readonly DateTimeOffset _noon = new(
        2026,
        12,
        10,
        11,
        0,
        0,
        TimeSpan.Zero
    );

    private static CancellationToken None => CancellationToken.None;

    // What the check-in endpoint will do: parse a delta, build push GPS fixes,
    // hand them to the core.
    private sealed class FakePushSource(
        IGpsFixIngest ingest,
        string source = "signalk-1"
    )
    {
        public SourceDescriptor Descriptor { get; } =
            new(Vessels.Nasha, source, GpsFixSourceKind.Push);

        public GpsFix MakeGpsFix(string id, DateTimeOffset time) =>
            new(
                Vessels.Nasha,
                source,
                GpsFixSourceKind.Push,
                id,
                time,
                26.1,
                -80.1,
                Valid: true
            )
            {
                SogMps = 2.5,
            };

        public Task<Result<GpsFixIngestResult>> CheckInAsync(
            IReadOnlyList<GpsFix> gpsFixes
        ) =>
            ingest.IngestAsync(
                new GpsFixIngestRequest(Descriptor, gpsFixes, "checkin"),
                None
            );
    }

    private readonly RecordingGpsFixStore _store = new();

    private readonly InMemoryAuditLog _audit = new();

    private readonly IGpsFixIngest _ingest;

    public PushSourceIngestFacts()
    {
        _ingest = new GpsFixIngest(
            _store,
            new InMemoryRawPayloadStore(),
            _audit,
            new FakeTimeProvider(_noon.AddHours(1))
        );
    }

    [Theory]
    [InlineData(1)]
    [InlineData(3)]
    [InlineData(5)]
    public async Task ASmallBatchWorksAndItsStoreReadIsBoundedToTheBatchsOwnSpan(
        int count
    )
    {
        FakePushSource door = new(_ingest);
        List<GpsFix> gpsFixes = Enumerable
            .Range(0, count)
            .Select(index =>
                door.MakeGpsFix($"p{index}", _noon.AddSeconds(index * 10))
            )
            .ToList();

        GpsFixIngestResult result = (await door.CheckInAsync(gpsFixes)).Value;

        Assert.Equal(count, result.Written);
        GpsFixRangeQuery read = Assert.Single(_store.Reads);
        Assert.Equal(
            (
                _noon,
                _noon.AddSeconds((count - 1) * 10).AddMilliseconds(1),
                "signalk-1"
            ),
            (read.From, read.To, read.Source)
        );
        Assert.True(read.To - read.From <= TimeSpan.FromMinutes(1));
        Assert.Equal(
            AuditActions.TelemetryIngest,
            Assert.Single(_audit.Entries).Action
        );
    }

    [Fact]
    public async Task ASecondDeliveryOfTheSameBatchIsANoOp()
    {
        FakePushSource door = new(_ingest);
        GpsFix[] gpsFixes = new[]
        {
            door.MakeGpsFix("p1", _noon),
            door.MakeGpsFix("p2", _noon.AddSeconds(10)),
        };
        await door.CheckInAsync(gpsFixes);

        GpsFixIngestResult again = (await door.CheckInAsync(gpsFixes)).Value;

        Assert.Equal((0, 2), (again.Written, again.AlreadyStored));
        Assert.Single(_store.Writes);
        Assert.Single(_audit.Entries);
    }

    [Fact]
    public async Task ALateGpsFixOlderThanEverythingStoredIsAcceptedWithItsOriginalTime()
    {
        FakePushSource door = new(_ingest);
        await door.CheckInAsync([door.MakeGpsFix("p5", _noon)]);

        GpsFixIngestResult late = (
            await door.CheckInAsync([door.MakeGpsFix("p1", _noon.AddHours(-6))])
        ).Value;

        Assert.Equal(1, late.Written);
        IReadOnlyList<GpsFix> stored = (
            await _store.ReadAsync(
                new GpsFixRangeQuery(
                    Vessels.Nasha,
                    DateTimeOffset.UnixEpoch,
                    _noon.AddDays(1)
                )
                {
                    Source = "signalk-1",
                },
                None
            )
        ).Value;
        Assert.Equal(
            [_noon.AddHours(-6), _noon],
            stored.Select(gpsFix => gpsFix.Time)
        );
        Assert.All(stored, gpsFix =>
            Assert.Equal(GpsFixSourceKind.Push, gpsFix.SourceKind)
        );
    }

    [Fact]
    public async Task AMixedBatchWritesOnlyTheNewGpsFixes()
    {
        FakePushSource door = new(_ingest);
        await door.CheckInAsync([
            door.MakeGpsFix("p1", _noon),
            door.MakeGpsFix("p3", _noon.AddSeconds(20)),
        ]);

        GpsFixIngestResult mixed = (
            await door.CheckInAsync([
                door.MakeGpsFix("p1", _noon),
                door.MakeGpsFix("p2", _noon.AddSeconds(10)),
                door.MakeGpsFix("p3", _noon.AddSeconds(20)),
            ])
        ).Value;

        Assert.Equal((1, 2), (mixed.Written, mixed.AlreadyStored));
        Assert.Equal(
            ["signalk-1:p2"],
            _store.Writes[^1].Select(gpsFix => gpsFix.Id)
        );
    }

    [Fact]
    public async Task TwoSourcesWithTheSameSourceGpsFixIdDoNotCollide()
    {
        FakePushSource push = new(_ingest);
        FakePushSource garminLike = new(_ingest, "inreach-1");

        await push.CheckInAsync([push.MakeGpsFix("1001", _noon)]);
        GpsFixIngestResult other = (
            await garminLike.CheckInAsync([
                garminLike.MakeGpsFix("1001", _noon),
            ])
        ).Value;

        Assert.Equal((1, 0), (other.Written, other.AlreadyStored));
        IReadOnlyList<GpsFixCount> counts = (
            await _store.CountAsync(Vessels.Nasha, null, None)
        ).Value;
        Assert.Equal(
            ["inreach-1", "signalk-1"],
            counts.Select(count => count.Source)
        );
    }

    [Fact]
    public async Task AGpsFixFromAnotherSourceInAPushRequestIsRefused()
    {
        FakePushSource door = new(_ingest);
        GpsFix stray = new FakePushSource(_ingest, "inreach-1").MakeGpsFix(
            "1",
            _noon
        );

        Result<GpsFixIngestResult> result = await door.CheckInAsync([stray]);

        Assert.Equal(ErrorKind.Validation, result.Error!.Kind);
        Assert.Empty(_store.Writes);
    }
}
