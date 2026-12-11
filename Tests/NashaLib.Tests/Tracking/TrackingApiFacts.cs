/*
 * Module Name
 *
 *      TrackingApiFacts.cs
 *
 * Abstract
 *
 *      GET latest: the role matrix (Crew and up; shore contact, guest and signed-out refused; sim needs Editor), the newest
 *      valid fix, and no position in the log. Sample ocean data only.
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

    private TrackingApi Api => new(_store, new RoleGuard(), _logger);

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

    [Fact]
    public async Task AnUnknownVesselIsNotFound()
    {
        var result = await Api.GetLatestAsync(LogbookApiFixture.Crew, "atlantis", CancellationToken.None);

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
        var api = new TrackingApi(new ThrowingFixStore(), new RoleGuard(), _logger);

        var result = await api.GetLatestAsync(LogbookApiFixture.As(LogbookCaller.Guest), null, CancellationToken.None);

        Assert.Equal(ErrorKind.Forbidden, result.Error!.Kind);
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
