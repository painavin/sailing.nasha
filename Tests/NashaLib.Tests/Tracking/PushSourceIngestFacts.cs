/*
 * Module Name
 *
 *      PushSourceIngestFacts.cs
 *
 * Abstract
 *
 *      Proves the ingest core is one core (decision #84): a test-only push door builds fixes the way the Signal K check-in
 *      will and calls the same IFixIngest the Garmin import uses. Small batches are cheap, repeats are no-ops, late fixes
 *      are accepted, and two sources with the same source fix id do not collide.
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

using NashaLib.Domain;
using NashaLib.Domain.Tracking;
using NashaLib.Storage;
using NashaLib.Storage.InMemory;
using NashaLib.Tracking;

using Xunit;

namespace NashaLib.Tests;

public class PushSourceIngestFacts
{
    private static readonly DateTimeOffset _noon = new(2026, 12, 10, 11, 0, 0, TimeSpan.Zero);

    private static CancellationToken None => CancellationToken.None;

    // What the check-in endpoint will do: parse a delta, build push fixes, hand them to the core.
    private sealed class FakePushSource(IFixIngest ingest, string source = "signalk-1")
    {
        public SourceDescriptor Descriptor { get; } = new(Vessels.Nasha, source, FixSourceKind.Push);

        public PositionFix Fix(string id, DateTimeOffset time) =>
            new(Vessels.Nasha, source, FixSourceKind.Push, id, time, 26.1, -80.1, Valid: true) { SogMps = 2.5 };

        public Task<Result<FixIngestResult>> CheckInAsync(IReadOnlyList<PositionFix> fixes) =>
            ingest.IngestAsync(new FixIngestRequest(Descriptor, fixes, "checkin"), None);
    }

    private readonly RecordingFixStore _store = new();

    private readonly InMemoryAuditLog _audit = new();

    private readonly IFixIngest _ingest;

    public PushSourceIngestFacts()
    {
        _ingest = new FixIngest(_store, new InMemoryRawPayloadStore(), _audit, new FakeTimeProvider(_noon.AddHours(1)));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(3)]
    [InlineData(5)]
    public async Task ASmallBatchWorksAndItsStoreReadIsBoundedToTheBatchsOwnSpan(int count)
    {
        var door = new FakePushSource(_ingest);
        var fixes = Enumerable.Range(0, count).Select(index => door.Fix($"p{index}", _noon.AddSeconds(index * 10))).ToList();

        var result = (await door.CheckInAsync(fixes)).Value;

        Assert.Equal(count, result.Written);
        var read = Assert.Single(_store.Reads);
        Assert.Equal((_noon, _noon.AddSeconds((count - 1) * 10).AddMilliseconds(1), "signalk-1"), (read.From, read.To, read.Source));
        Assert.True(read.To - read.From <= TimeSpan.FromMinutes(1));
        Assert.Equal(AuditActions.TelemetryIngest, Assert.Single(_audit.Entries).Action);
    }

    [Fact]
    public async Task ASecondDeliveryOfTheSameBatchIsANoOp()
    {
        var door = new FakePushSource(_ingest);
        var fixes = new[] { door.Fix("p1", _noon), door.Fix("p2", _noon.AddSeconds(10)) };
        await door.CheckInAsync(fixes);

        var again = (await door.CheckInAsync(fixes)).Value;

        Assert.Equal((0, 2), (again.Written, again.AlreadyStored));
        Assert.Single(_store.Writes);
        Assert.Single(_audit.Entries);
    }

    [Fact]
    public async Task ALateFixOlderThanEverythingStoredIsAcceptedWithItsOriginalTime()
    {
        var door = new FakePushSource(_ingest);
        await door.CheckInAsync([door.Fix("p5", _noon)]);

        var late = (await door.CheckInAsync([door.Fix("p1", _noon.AddHours(-6))])).Value;

        Assert.Equal(1, late.Written);
        var stored = (await _store.ReadAsync(new FixRangeQuery(Vessels.Nasha, DateTimeOffset.UnixEpoch, _noon.AddDays(1)) { Source = "signalk-1" }, None)).Value;
        Assert.Equal([_noon.AddHours(-6), _noon], stored.Select(fix => fix.Time));
        Assert.All(stored, fix => Assert.Equal(FixSourceKind.Push, fix.SourceKind));
    }

    [Fact]
    public async Task AMixedBatchWritesOnlyTheNewFixes()
    {
        var door = new FakePushSource(_ingest);
        await door.CheckInAsync([door.Fix("p1", _noon), door.Fix("p3", _noon.AddSeconds(20))]);

        var mixed = (await door.CheckInAsync([door.Fix("p1", _noon), door.Fix("p2", _noon.AddSeconds(10)), door.Fix("p3", _noon.AddSeconds(20))])).Value;

        Assert.Equal((1, 2), (mixed.Written, mixed.AlreadyStored));
        Assert.Equal(["signalk-1:p2"], _store.Writes[^1].Select(fix => fix.Id));
    }

    [Fact]
    public async Task TwoSourcesWithTheSameSourceFixIdDoNotCollide()
    {
        var push = new FakePushSource(_ingest);
        var garminLike = new FakePushSource(_ingest, "inreach-1");

        await push.CheckInAsync([push.Fix("1001", _noon)]);
        var other = (await garminLike.CheckInAsync([garminLike.Fix("1001", _noon)])).Value;

        Assert.Equal((1, 0), (other.Written, other.AlreadyStored));
        var counts = (await _store.CountAsync(Vessels.Nasha, null, None)).Value;
        Assert.Equal(["inreach-1", "signalk-1"], counts.Select(count => count.Source));
    }

    [Fact]
    public async Task AFixFromAnotherSourceInAPushRequestIsRefused()
    {
        var door = new FakePushSource(_ingest);
        var stray = new FakePushSource(_ingest, "inreach-1").Fix("1", _noon);

        var result = await door.CheckInAsync([stray]);

        Assert.Equal(ErrorKind.Validation, result.Error!.Kind);
        Assert.Empty(_store.Writes);
    }
}
