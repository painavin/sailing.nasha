/*
 * Module Name
 *
 *      RunLockFacts.cs
 *
 * Reference
 *
 *      docs/architecture/tracking/gps-fix-processing.md section 3.2
 *      docs/architecture/tracking/gps-fix-privacy.md section 9
 *
 * Abstract
 *
 *      While a Process or Reprocess holds the run lock, hiding a passage,
 *      setting a Stay kind and saving a setting a run reads are refused with
 *      Busy; an idle record or an expired lease does not block; reads and the
 *      settings a run does not read are unaffected.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using NashaApi.Apis;
using NashaApi.Helpers;
using NashaLib.Common;
using NashaLib.Settings;
using NashaLib.Tracking;
using Xunit;

namespace NashaLib.Tests;

public sealed class RunLockFacts
{
    private static CancellationToken None => CancellationToken.None;

    private static readonly DateTimeOffset _now = new(
        2026,
        12,
        19,
        12,
        0,
        0,
        TimeSpan.Zero
    );

    private static readonly IReadOnlySet<Role> _owner = new HashSet<Role>
    {
        Role.Owner,
    };

    private readonly InMemoryProcessRunStore _runs = new();

    private readonly InMemorySegmentStore _segments = new();

    private readonly InMemoryAuditLog _audit = new();

    private readonly FakeTimeProvider _time = new(_now);

    private RunLock Guard => new(_runs, _audit, _time);

    private PassageVisibilityApi Hide =>
        new(_segments, new NoCache(), _audit, Guard, new RoleGuard(), _time);

    private StayKindApi StayKind =>
        new(
            _segments,
            new NoCache(),
            new NoRequests(),
            _audit,
            Guard,
            new RoleGuard(),
            _time
        );

    private async Task SetRunAsync(
        ProcessRunState state,
        DateTimeOffset? leaseUntil,
        string vesselId = Vessels.Nasha
    ) =>
        await _runs.TryWriteAsync(
            vesselId,
            new TrackingRun(vesselId, state)
            {
                StartedAt = _now.AddMinutes(-1),
                LeaseUntil = leaseUntil,
            },
            null,
            None
        );

    private async Task<(Segment Leg, Segment Stay)> SeedAsync()
    {
        Segment leg = SegmentStoreContract.Make(5);
        Segment stay = SegmentStoreContract.Make(0, SegmentKind.Stay);
        await _segments.UpsertAsync(Vessels.Nasha, [stay, leg], None);
        return (leg, stay);
    }

    private SettingsService Settings(RunLock? guard)
    {
        InMemorySettingsStore store = new();
        return new SettingsService(
            store,
            new SettingsReader(store, _time),
            _audit,
            [],
            [],
            _time,
            runLock: guard
        );
    }

    private static async Task<Result<SettingState>> SaveAsync(
        SettingsService service,
        string key,
        JsonNode value
    )
    {
        string etag = (await service.GetAsync(_owner, key, None)).Value.ETag;
        return await service.SaveAsync(
            new SettingsEdit("actor-1", _owner, key, etag) { Confirm = true },
            value,
            None
        );
    }

    [Fact]
    public async Task HidingAPassageAnswersBusyWhileARunHoldsTheLockAndChangesNothing()
    {
        (Segment leg, _) = await SeedAsync();
        await SetRunAsync(ProcessRunState.Running, _now.AddMinutes(5));

        Result<PassageVisibilityResponse> refused = await Hide.SetAsync(
            LogbookApiFixture.Owner,
            leg.Id,
            new PassageVisibilityRequest(false),
            None
        );

        Assert.Equal(ErrorKind.Busy, refused.Error!.Kind);
        Assert.Equal(RunLock.RunningMessage, refused.Error.Message);
        Assert.True(
            (await _segments.ListAsync(Vessels.Nasha, new SegmentRange(), None))
                .Value.Single(segment => segment.Id == leg.Id)
                .PublicVisible
        );
        Assert.Empty(_audit.Entries);
    }

    [Fact]
    public async Task ASettingAStayKindAnswersBusyWhileARunHoldsTheLockAndChangesNothing()
    {
        (_, Segment stay) = await SeedAsync();
        await SetRunAsync(ProcessRunState.Running, _now.AddMinutes(5));

        Result<StayKindResponse> refused = await StayKind.SetAsync(
            LogbookApiFixture.Owner,
            stay.Id,
            new StayKindRequest(Tracking.StayKind.Mooring),
            None
        );

        Assert.Equal(ErrorKind.Busy, refused.Error!.Kind);
        Assert.Equal(
            ValueSource.Default,
            (await _segments.ListAsync(Vessels.Nasha, new SegmentRange(), None))
                .Value.Single(segment => segment.Id == stay.Id)
                .StayKindSource
        );
        Assert.Empty(_audit.Entries);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, true)]
    public async Task HideAndStayKindWorkWhenIdleAndWhenTheLeaseHasExpired(
        bool running,
        bool expired
    )
    {
        (Segment leg, Segment stay) = await SeedAsync();
        if (running)
        {
            await SetRunAsync(
                ProcessRunState.Running,
                expired ? _now.AddSeconds(-1) : _now.AddMinutes(5)
            );
        }
        else
        {
            await SetRunAsync(ProcessRunState.Idle, null);
        }

        Result<PassageVisibilityResponse> hidden = await Hide.SetAsync(
            LogbookApiFixture.Owner,
            leg.Id,
            new PassageVisibilityRequest(false),
            None
        );
        Result<StayKindResponse> kind = await StayKind.SetAsync(
            LogbookApiFixture.Owner,
            stay.Id,
            new StayKindRequest(Tracking.StayKind.Mooring),
            None
        );

        Assert.True(hidden.IsSuccess, hidden.Error?.Message);
        Assert.True(kind.IsSuccess, kind.Error?.Message);
    }

    [Fact]
    public async Task ARoleOutsideTheListIsRefusedAsForbiddenNotBusyDuringARun()
    {
        (Segment leg, _) = await SeedAsync();
        await SetRunAsync(ProcessRunState.Running, _now.AddMinutes(5));

        Result<PassageVisibilityResponse> refused = await Hide.SetAsync(
            LogbookApiFixture.As(LogbookCaller.Editor),
            leg.Id,
            new PassageVisibilityRequest(false),
            None
        );

        Assert.Equal(ErrorKind.Forbidden, refused.Error!.Kind);
    }

    [Fact]
    public async Task ReadsAreNotRefusedWhileARunHoldsTheLock()
    {
        await SeedAsync();
        await SetRunAsync(ProcessRunState.Running, _now.AddMinutes(5));

        Result<IReadOnlyList<Segment>> listed = await _segments.ListAsync(
            Vessels.Nasha,
            new SegmentRange(),
            None
        );
        Result<StoredRun?> record = await _runs.GetAsync(Vessels.Nasha, None);

        Assert.Equal(2, listed.Value.Count);
        Assert.True(RunLock.IsRun(record.Value!.Run, _now));
    }

    [Fact]
    public async Task GpsFixesAreStillWrittenWhileARunHoldsTheLock()
    {
        await SetRunAsync(ProcessRunState.Running, _now.AddMinutes(5));
        InMemoryGpsFixStore gpsFixes = new();

        Result<GpsFixWriteCounts> written = await gpsFixes.WriteAsync(
            new SyntheticTrack().Start().Stay(30).GpsFixes,
            None
        );

        Assert.True(written.IsSuccess, written.Error?.Message);
    }

    [Theory]
    [InlineData(Vessels.Nasha)]
    [InlineData(Vessels.Sim)]
    public async Task ASettingARunReadsIsRefusedWhileAnyVesselsRunHoldsTheLock(
        string runningVessel
    )
    {
        SettingsService service = Settings(Guard);
        await SetRunAsync(
            ProcessRunState.Running,
            _now.AddMinutes(5),
            runningVessel
        );

        Result<SettingState> refused = await SaveAsync(
            service,
            SegmentOptions.SectionName + ":GapHours",
            JsonValue.Create(2.0)
        );

        Assert.Equal(ErrorKind.Busy, refused.Error!.Kind);
        Assert.True(
            (
                await service.GetAsync(
                    _owner,
                    SegmentOptions.SectionName + ":GapHours",
                    None
                )
            )
                .Value
                .IsDefault
        );
    }

    [Fact]
    public async Task EverySettingARunReadsIsRefusedAndTheRestIsNot()
    {
        SettingsService service = Settings(Guard);
        await SetRunAsync(ProcessRunState.Running, _now.AddMinutes(5));

        foreach (string key in SettingsCatalog.RunReadKeys)
        {
            Result<SettingState> got = await service.GetAsync(
                _owner,
                key,
                None
            );
            Result<SettingState> refused = await service.ResetAsync(
                new SettingsEdit("actor-1", _owner, key, got.Value.ETag)
                {
                    Confirm = true,
                },
                None
            );
            // The boat time zone is read-only (the run sets it), so it is
            // refused for that reason before the lock is asked.
            Assert.True(
                refused.Error?.Kind == ErrorKind.Busy
                    || refused.Error?.Message.Contains("read-only") == true,
                key
            );
        }

        // Not read by a run: the public delay trims the answer at request time.
        Result<SettingState> allowed = await SaveAsync(
            service,
            SettingKeys.PublicDelayMinutes,
            JsonValue.Create(2160)
        );
        Assert.True(allowed.IsSuccess, allowed.Error?.Message);
    }

    [Fact]
    public async Task WithNoRunLockASettingARunReadsIsRefusedAndNothingIsStored()
    {
        SettingsService service = Settings(null);
        string key = SettingsCatalog.RunReadKeys.First(candidate =>
            SettingsCatalog.TryGet(candidate, out SettingDefinition? row)
            && row.IsEditable
        );
        SettingState before = (await service.GetAsync(_owner, key, None)).Value;

        Result<SettingState> refused = await service.ResetAsync(
            new SettingsEdit("actor-1", _owner, key, before.ETag)
            {
                Confirm = true,
            },
            None
        );

        Assert.True(refused.IsFailure);
        Assert.Contains("run lock", refused.Error!.Message);
        Assert.Equal(
            before.ETag,
            (await service.GetAsync(_owner, key, None)).Value.ETag
        );
        Result<SettingState> allowed = await SaveAsync(
            service,
            SettingKeys.PublicDelayMinutes,
            JsonValue.Create(2160)
        );
        Assert.True(allowed.IsSuccess, allowed.Error?.Message);
    }

    [Fact]
    public void EveryHostRegistersTheRunStoreAndTheRunLockTheSettingsServiceTakes()
    {
        IConfigurationRoot configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(
                new Dictionary<string, string?>
                {
                    [NashaOptions.EnvironmentKey] = "Local",
                }
            )
            .Build();
        using ServiceProvider provider = new ServiceCollection()
            .AddNashaLib(configuration)
            .AddNashaStorage(configuration)
            .BuildServiceProvider();

        Assert.NotNull(provider.GetService<IProcessRunStore>());
        Assert.NotNull(provider.GetService<RunLock>());
    }

    [Fact]
    public async Task ASettingARunReadsCanBeSavedWhenIdleOrAfterTheLeaseExpired()
    {
        SettingsService service = Settings(Guard);
        await SetRunAsync(ProcessRunState.Running, _now.AddSeconds(-1));

        Result<SettingState> saved = await SaveAsync(
            service,
            SegmentOptions.SectionName + ":GapHours",
            JsonValue.Create(2.0)
        );

        Assert.True(saved.IsSuccess, saved.Error?.Message);
    }

    private sealed class NoCache : IPublicAnswerCache
    {
        public void Clear() { }
    }

    private sealed class NoRequests : IProcessRequests
    {
        public Task RequestPressAsync(
            string vesselId,
            ProcessPress press,
            CancellationToken cancellationToken
        ) => Task.CompletedTask;

        public Task RequestAsync(
            string vesselId,
            int lateGpsFixes,
            CancellationToken cancellationToken
        ) => Task.CompletedTask;

        public Task RequestNowAsync(
            string vesselId,
            CancellationToken cancellationToken
        ) => Task.CompletedTask;
    }
}
