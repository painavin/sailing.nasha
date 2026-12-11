/*
 * Module Name
 *
 *      TrackingApiFacts.cs
 *
 * Abstract
 *
 *      GET tracks: the role matrix (Crew and up; shore contact, guest and signed-out refused; sim needs Editor),
 *      bad input as validation problems, the point cap, ISO output, and no position in the log. Sample ocean data only.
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
using Microsoft.Extensions.Logging.Testing;
using NashaApi.Apis;
using NashaApi.Helpers;
using NashaLib.Common;
using NashaLib.Tracking;
using Xunit;

namespace NashaLib.Tests;

public class TrackingApiFacts
{
    private static readonly DateTimeOffset _now = new(2026, 2, 1, 0, 0, 0, TimeSpan.Zero);

    private readonly InMemoryFixStore _store = new();

    private readonly FakeLogger<TrackingApi> _logger = new();

    private TrackingApi Api => new(_store, new RoleGuard(), new FixedTimeProvider(_now), _logger);

    private async Task SeedAsync(string vessel, params PositionFix[] fixes)
    {
        var result = await _store.WriteAsync([.. fixes.Select(fix => fix with { VesselId = vessel })], CancellationToken.None);
        Assert.True(result.IsSuccess);
    }

    private static PositionFix At(double hoursAgo, double lat = 1.0, double lon = -30.0) =>
        new(Vessels.Nasha, "sample", FixSourceKind.Import, $"h{hoursAgo}", _now.AddHours(-hoursAgo), lat, lon, true);

    public static TheoryData<LogbookCaller, string, bool> Callers() => new()
    {
        { LogbookCaller.Anonymous, Vessels.Nasha, false },
        { LogbookCaller.Guest, Vessels.Nasha, false },
        { LogbookCaller.Lookout, Vessels.Nasha, true },
        { LogbookCaller.Lookout, Vessels.Sim, false },
        { LogbookCaller.Crew, Vessels.Nasha, true },
        { LogbookCaller.Editor, Vessels.Nasha, true },
        { LogbookCaller.Owner, Vessels.Nasha, true },
        { LogbookCaller.Crew, Vessels.Sim, false },
        { LogbookCaller.Editor, Vessels.Sim, true },
        { LogbookCaller.Owner, Vessels.Sim, true },
    };

    [Theory]
    [MemberData(nameof(Callers))]
    public async Task OnlyCrewAndUpSeeTracksAndTheSimulatedBoatNeedsAnEditor(LogbookCaller caller, string vessel, bool allowed)
    {
        await SeedAsync(vessel, At(10), At(9));

        var result = await Api.GetTracksAsync(LogbookApiFixture.As(caller), new TracksQuery { Vessel = vessel }, CancellationToken.None);

        Assert.Equal(allowed, result.IsSuccess);
        if (!allowed)
        {
            Assert.Equal(ErrorKind.Forbidden, result.Error!.Kind);
        }
    }

    [Fact]
    public async Task AnUnknownVesselIsNotFound()
    {
        var result = await Api.GetTracksAsync(LogbookApiFixture.Crew, new TracksQuery { Vessel = "atlantis" }, CancellationToken.None);

        Assert.Equal(ErrorKind.NotFound, result.Error!.Kind);
    }

    [Theory]
    [MemberData(nameof(Callers))]
    public async Task OnlyCrewAndUpSeeTheLatestFix(LogbookCaller caller, string vessel, bool allowed)
    {
        await SeedAsync(vessel, At(10), At(9));

        var result = await Api.GetLatestAsync(LogbookApiFixture.As(caller), vessel, CancellationToken.None);

        Assert.Equal(allowed, result.IsSuccess);
        if (!allowed)
        {
            Assert.Equal(ErrorKind.Forbidden, result.Error!.Kind);
        }
    }

    [Fact]
    public async Task TheLatestFixIsTheNewestValidOneAndIsNotLogged()
    {
        await SeedAsync(Vessels.Nasha, At(50, 1.0, -30.0), At(30, 1.5, -29.5), At(9, 2.5, -28.5) with { Valid = false });

        var result = await Api.GetLatestAsync(LogbookApiFixture.Crew, null, CancellationToken.None);

        Assert.True(result.IsSuccess);
        Assert.Equal(_now.AddHours(-30), result.Value.Time);
        Assert.Equal(1.5, result.Value.Latitude);
        Assert.DoesNotContain(_logger.Collector.GetSnapshot(), record => record.Message.Contains("1.5", StringComparison.Ordinal));
    }

    [Fact]
    public async Task NoFixesIsNotFoundAndAnUnknownVesselIsNotFound()
    {
        var empty = await Api.GetLatestAsync(LogbookApiFixture.Crew, null, CancellationToken.None);
        var unknown = await Api.GetLatestAsync(LogbookApiFixture.Crew, "atlantis", CancellationToken.None);

        Assert.Equal(ErrorKind.NotFound, empty.Error!.Kind);
        Assert.Equal(ErrorKind.NotFound, unknown.Error!.Kind);
    }

    [Fact]
    public async Task ARefusedCallerNeverReachesTheStoreForTheLatestFix()
    {
        var api = new TrackingApi(new ThrowingFixStore(), new RoleGuard(), new FixedTimeProvider(_now), _logger);

        var result = await api.GetLatestAsync(LogbookApiFixture.As(LogbookCaller.Guest), null, CancellationToken.None);

        Assert.Equal(ErrorKind.Forbidden, result.Error!.Kind);
    }

    [Fact]
    public async Task ARefusedCallerNeverReachesTheStore()
    {
        var api = new TrackingApi(new ThrowingFixStore(), new RoleGuard(), new FixedTimeProvider(_now), _logger);

        var result = await api.GetTracksAsync(LogbookApiFixture.As(LogbookCaller.Guest), new TracksQuery(), CancellationToken.None);

        Assert.Equal(ErrorKind.Forbidden, result.Error!.Kind);
    }

    [Fact]
    public async Task ALegPerGapWithIsoTimesPerCoordinateAndBounds()
    {
        await SeedAsync(Vessels.Nasha, At(30, 1.0, -30.0), At(29, 1.1, -29.9), At(28, 1.2, -29.8), At(10, 2.0, -29.0), At(9, 2.1, -28.9));

        var result = await Api.GetTracksAsync(
            LogbookApiFixture.Crew,
            new TracksQuery { From = "2026-01-30T00:00:00Z", Until = "2026-02-01T00:00:00Z" },
            CancellationToken.None);

        var collection = result.Value;
        Assert.Equal("FeatureCollection", collection.Type);
        Assert.Equal(2, collection.Features.Count);
        var first = collection.Features[0];
        Assert.Equal(0, first.Properties.LegIdx);
        Assert.Equal(_now.AddHours(-30), first.Properties.StartedAt);
        Assert.Equal(_now.AddHours(-28), first.Properties.EndedAt);
        Assert.Equal(first.Geometry.Coordinates.Count, first.Properties.Times.Count);
        Assert.Equal(3, first.Properties.FixCount);
        Assert.Equal(1, collection.Features[1].Properties.LegIdx);
        Assert.Equal([-30.0, 1.0, -28.9, 2.1], collection.Bbox!);
        Assert.Equal([-30.0, 1.0], first.Geometry.Coordinates[0]);
    }

    [Fact]
    public async Task MaxGapHoursChangesWhereLegsAreCut()
    {
        await SeedAsync(Vessels.Nasha, At(30), At(29), At(10), At(9));

        var wide = await Api.GetTracksAsync(LogbookApiFixture.Crew, new TracksQuery { MaxGapHours = "24" }, CancellationToken.None);
        var narrow = await Api.GetTracksAsync(LogbookApiFixture.Crew, new TracksQuery { MaxGapHours = "6" }, CancellationToken.None);

        Assert.Single(wide.Value.Features);
        Assert.Equal(2, narrow.Value.Features.Count);
    }

    [Fact]
    public async Task ALoneFixIsNotATrack()
    {
        await SeedAsync(Vessels.Nasha, At(30), At(10), At(9));

        var result = await Api.GetTracksAsync(LogbookApiFixture.Crew, new TracksQuery { MaxGapHours = "6" }, CancellationToken.None);

        Assert.Equal(2, result.Value.Features.Single().Properties.FixCount);
    }

    [Fact]
    public async Task NoFixesIsAnEmptyCollectionWithNoBounds()
    {
        var result = await Api.GetTracksAsync(LogbookApiFixture.Crew, new TracksQuery(), CancellationToken.None);

        Assert.Empty(result.Value.Features);
        Assert.Null(result.Value.Bbox);
    }

    [Fact]
    public async Task TheUntilBoundIsExclusiveAndFromInclusive()
    {
        await SeedAsync(Vessels.Nasha, At(48), At(47), At(24), At(1));

        var result = await Api.GetTracksAsync(
            LogbookApiFixture.Crew,
            new TracksQuery { From = _now.AddHours(-48).ToString("O"), Until = _now.AddHours(-24).ToString("O"), MaxGapHours = "100" },
            CancellationToken.None);

        Assert.Equal(2, result.Value.Features.Single().Properties.FixCount);
    }

    [Theory]
    [InlineData("nope", null, null, "from")]
    [InlineData(null, "nope", null, "until")]
    [InlineData(null, "0001-01-01T00:00:00Z", null, "from")]
    [InlineData(null, null, "0", "maxGapHours")]
    [InlineData(null, null, "-3", "maxGapHours")]
    [InlineData(null, null, "NaN", "maxGapHours")]
    [InlineData(null, null, "100000", "maxGapHours")]
    [InlineData("2026-01-31T00:00:00Z", "2026-01-30T00:00:00Z", null, "from")]
    [InlineData("2024-01-01T00:00:00Z", "2026-01-01T00:00:00Z", null, "from")]
    public async Task BadInputIsAValidationProblemNamingTheField(string? from, string? until, string? maxGapHours, string field)
    {
        var result = await Api.GetTracksAsync(
            LogbookApiFixture.Crew, new TracksQuery { From = from, Until = until, MaxGapHours = maxGapHours }, CancellationToken.None);

        Assert.Equal(ErrorKind.Validation, result.Error!.Kind);
        Assert.True(result.Error.FieldErrors!.ContainsKey(field));
    }

    [Fact]
    public async Task AYearIsAllowedAndMoreIsNot()
    {
        var year = await Api.GetTracksAsync(
            LogbookApiFixture.Crew, new TracksQuery { From = "2025-02-01T00:00:00Z", Until = "2026-02-01T00:00:00Z" }, CancellationToken.None);
        var more = await Api.GetTracksAsync(
            LogbookApiFixture.Crew, new TracksQuery { From = "2025-01-30T00:00:00Z", Until = "2026-02-01T00:00:00Z" }, CancellationToken.None);

        Assert.True(year.IsSuccess);
        Assert.Equal(ErrorKind.Validation, more.Error!.Kind);
    }

    [Fact]
    public void TheAnswerStaysUnderThePointCapWhateverTheTrackDoes()
    {
        var wiggly = Enumerable.Range(0, 20_000)
            .Select(step => new PositionFix(
                Vessels.Nasha, "sample", FixSourceKind.Import, $"w{step}", _now.AddMinutes(step), 1.0 + (step % 2) * 0.01, -30.0 + step * 0.0005, true))
            .ToList();

        var response = TrackingApi.Build(wiggly, TimeSpan.FromHours(6));

        Assert.True(response.Features.Sum(feature => feature.Geometry.Coordinates.Count) <= TrackingApi.MaxPoints);
        Assert.Equal(20_000, response.Features.Single().Properties.FixCount);
    }

    [Fact]
    public async Task TheLogNamesCountsButNoPosition()
    {
        await SeedAsync(Vessels.Nasha, At(3, 1.2345678, -29.8765432), At(2, 1.2355678, -29.8755432));

        await Api.GetTracksAsync(LogbookApiFixture.Crew, new TracksQuery(), CancellationToken.None);

        var text = string.Join(' ', _logger.Collector.GetSnapshot().Select(record => record.Message));
        Assert.Contains("2 fixes", text, StringComparison.Ordinal);
        Assert.DoesNotContain("1.2345", text, StringComparison.Ordinal);
        Assert.DoesNotContain("29.87", text, StringComparison.Ordinal);
    }

    private sealed class ThrowingFixStore : IFixStore
    {
        public Task<Result> CheckReadyAsync(CancellationToken cancellationToken) => throw new InvalidOperationException("reached the store");

        public Task<Result<FixWriteCounts>> WriteAsync(IReadOnlyList<PositionFix> fixes, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("reached the store");

        public Task<Result<IReadOnlyList<PositionFix>>> ReadAsync(FixRangeQuery query, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("reached the store");

        public Task<Result<IReadOnlyList<FixCount>>> CountAsync(string vesselId, string? source, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("reached the store");

        public Task<Result<int>> DeleteVesselAsync(string vesselId, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("reached the store");
    }
}
