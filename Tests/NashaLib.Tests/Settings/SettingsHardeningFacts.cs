/*
 * Module Name
 *
 *      SettingsHardeningFacts.cs
 *
 * Reference
 *
 *      docs/architecture/settings/settings.md section 4
 *
 * Abstract
 *
 *      Facts for the review fixes: audit before write, the "never loaded" and
 *      bad-key rules of the reader, the confirmations that guard privacy,
 *      recipients that can't be empty, and messages that carry no address or
 *      zone name.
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
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Time.Testing;
using NashaLib.Common;
using NashaLib.Settings;
using Xunit;

namespace NashaLib.Tests;

public sealed class SettingsHardeningFacts
{
    private static readonly IReadOnlySet<Role> _owner = new HashSet<Role>
    {
        Role.Owner,
    };

    private readonly InMemorySettingsStore _store = new();

    private readonly InMemoryAuditLog _audit = new();

    private readonly FakeTimeProvider _time = new(
        new DateTimeOffset(2026, 12, 10, 12, 0, 0, TimeSpan.Zero)
    );

    private SettingsService Service(
        IAuditLog? audit = null,
        ISettingsStore? store = null,
        ILogger<SettingsReader>? logger = null
    )
    {
        ISettingsStore settings = store ?? _store;
        SettingsReader reader = new(settings, _time, logger);
        return new SettingsService(
            settings,
            reader,
            audit ?? _audit,
            [],
            [],
            _time,
            SettingsServiceFacts.WiredAlarmCatalog,
            SubscribedPeople.CheckOver(reader, _time)
        );
    }

    private static SettingsEdit Edit(
        string key,
        string? etag,
        bool confirm = false
    ) => new("actor-1", _owner, key, etag) { Confirm = confirm };

    private static async Task<string> ETagAsync(
        SettingsService service,
        string key
    ) =>
        (await service.GetAsync(_owner, key, CancellationToken.None))
            .Value
            .ETag;

    private static async Task<SettingState> SaveAsync(
        SettingsService service,
        string key,
        JsonNode? value,
        bool confirm = false
    )
    {
        Result<SettingState> saved = await service.SaveAsync(
            Edit(key, await ETagAsync(service, key), confirm),
            value,
            CancellationToken.None
        );
        Assert.True(saved.IsSuccess, saved.ToString());
        return saved.Value;
    }

    private static JsonObject Zone(
        string name,
        double lat,
        double lon,
        decimal radius = 25m
    ) =>
        new()
        {
            ["name"] = name,
            ["lat"] = lat,
            ["lon"] = lon,
            ["radiusNm"] = radius,
        };

    private async Task<JsonObject?> StoredAsync(string area) =>
        (
            await _store.ReadAsync(
                Vessels.Nasha,
                SettingDocuments.IdOf(area),
                CancellationToken.None
            )
        ).Value;

    // ---- Finding 2: audit before the write

    private sealed class ThrowingAudit(int succeedFirst = 0) : IAuditLog
    {
        private int _calls;

        public Task AppendAsync(
            AuditEntry entry,
            CancellationToken cancellationToken
        ) =>
            ++_calls > succeedFirst
                ? throw new IOException("the audit store is down")
                : Task.CompletedTask;
    }

    [Fact]
    public async Task AnAlarmEditIsNotAppliedWhenItsAuditCannotBeWritten()
    {
        SettingsService service = Service(new ThrowingAudit());
        string etag = await ETagAsync(service, SettingKeys.AlertWindKnots);

        await Assert.ThrowsAsync<IOException>(() =>
            service.SaveAsync(
                Edit(SettingKeys.AlertWindKnots, etag, confirm: true),
                JsonValue.Create(25),
                CancellationToken.None
            )
        );

        Assert.Null(await StoredAsync("alerts"));
        Assert.Equal(
            30,
            (
                await Service()
                    .GetAsync(
                        _owner,
                        SettingKeys.AlertWindKnots,
                        CancellationToken.None
                    )
            ).Value.Value!.GetValue<decimal>()
        );
    }

    [Fact]
    public async Task AZoneRemovalIsNotAppliedWhenItsAuditCannotBeWritten()
    {
        SettingsService working = Service();
        await SaveAsync(
            working,
            SettingKeys.PublicPrivacyZones,
            new JsonArray(Zone("Test one", 10, 20))
        );
        SettingsService broken = Service(new ThrowingAudit());
        string etag = await ETagAsync(broken, SettingKeys.PublicPrivacyZones);

        await Assert.ThrowsAsync<IOException>(() =>
            broken.SaveAsync(
                Edit(SettingKeys.PublicPrivacyZones, etag, confirm: true),
                new JsonArray(),
                CancellationToken.None
            )
        );

        JsonArray stored = (JsonArray)
            (await StoredAsync("public"))!["values"]![
                SettingKeys.PublicPrivacyZones
            ]!;
        Assert.Single(stored);
    }

    [Fact]
    public async Task AFailedCompletionEntryLeavesTheIntentAsTheRecordOfAnEditThatWasApplied()
    {
        ThrowingAudit audit = new(succeedFirst: 1);
        SettingsService service = Service(audit);
        string etag = await ETagAsync(service, SettingKeys.PublicDelayMinutes);

        await Assert.ThrowsAsync<IOException>(() =>
            service.SaveAsync(
                Edit(SettingKeys.PublicDelayMinutes, etag),
                JsonValue.Create(2160),
                CancellationToken.None
            )
        );

        // The request fails loudly, and the intent entry already named the
        // change.
        Assert.Equal(
            2160,
            (
                await Service()
                    .GetAsync(
                        _owner,
                        SettingKeys.PublicDelayMinutes,
                        CancellationToken.None
                    )
            ).Value.Value!.GetValue<int>()
        );
    }

    private sealed class RacingStore(
        InMemorySettingsStore inner,
        string racedDocument,
        Func<Task> race
    ) : ISettingsStore
    {
        private bool _raced;

        public Task<Result<JsonObject?>> ReadAsync(
            string vesselId,
            string documentId,
            CancellationToken cancellationToken
        ) => inner.ReadAsync(vesselId, documentId, cancellationToken);

        public async Task<Result> UpdateAsync(
            string vesselId,
            string documentId,
            Func<JsonObject, Result> mutate,
            CancellationToken cancellationToken
        )
        {
            if (!_raced && documentId == racedDocument)
            {
                _raced = true;
                await race();
            }

            return await inner.UpdateAsync(
                vesselId,
                documentId,
                mutate,
                cancellationToken
            );
        }
    }

    [Fact]
    public async Task ARacingWriterTurnsTheSaveIntoAConflictAndTheTrailSaysTheIntentWasAborted()
    {
        RacingStore racing = new(
            _store,
            SettingDocuments.IdOf("public"),
            async () =>
                await _store.UpdateAsync(
                    Vessels.Nasha,
                    SettingDocuments.IdOf("public"),
                    body =>
                    {
                        body["values"] = new JsonObject
                        {
                            [SettingKeys.PublicDelayMinutes] = 2400,
                        };
                        return Result.Success();
                    },
                    CancellationToken.None
                )
        );
        SettingsService service = Service(store: racing);
        string etag = await ETagAsync(service, SettingKeys.PublicDelayMinutes);

        Result<SettingState> result = await service.SaveAsync(
            Edit(SettingKeys.PublicDelayMinutes, etag),
            JsonValue.Create(2160),
            CancellationToken.None
        );

        Assert.Equal(ErrorKind.Conflict, result.Error!.Kind);
        Assert.Equal(
            [AuditActions.SettingIntent, AuditActions.SettingAborted],
            _audit.Entries.Select(entry => entry.Action).ToArray()
        );
        Assert.Equal(
            2400,
            ((JsonObject)(await StoredAsync("public"))!["values"]!)[
                SettingKeys.PublicDelayMinutes
            ]!.GetValue<int>()
        );
    }

    // ---- Finding 3: alarm rows and recipients

    [Fact]
    public async Task TheRealCatalogRefusesToSaveAnAlarmRowBecauseNothingReadsItYet()
    {
        SettingsService real = new(
            _store,
            new SettingsReader(_store, _time),
            _audit,
            [],
            [],
            _time
        );

        Result<SettingState> result = await real.SaveAsync(
            Edit(
                SettingKeys.AlertWindKnots,
                SettingsCodec.DefaultETag,
                confirm: true
            ),
            JsonValue.Create(25),
            CancellationToken.None
        );

        Assert.Equal(ErrorKind.Validation, result.Error!.Kind);
        Assert.Contains(
            "coming soon",
            result.Error.Message,
            StringComparison.OrdinalIgnoreCase
        );
        Assert.Empty(_audit.Entries);
    }

    [Fact]
    public async Task RecipientsNeedAtLeastOneEntryAndAnUnsetListThrowsWhenRead()
    {
        SettingsService service = Service();
        Result<SettingState> empty = await service.SaveAsync(
            Edit(
                SettingKeys.AlertRecipients,
                SettingsCodec.DefaultETag,
                confirm: true
            ),
            new JsonArray(),
            CancellationToken.None
        );
        Assert.Equal(ErrorKind.Validation, empty.Error!.Kind);

        SettingsSnapshot snapshot = await new SettingsReader(
            _store,
            _time
        ).GetAsync(CancellationToken.None);
        Assert.Throws<InvalidOperationException>(() =>
            snapshot.Get<string[]>(SettingKeys.AlertRecipients)
        );

        await SaveAsync(
            service,
            SettingKeys.AlertRecipients,
            new JsonArray("00000000-0000-4000-8000-000000000001"),
            confirm: true
        );
        SettingsSnapshot after = await new SettingsReader(
            _store,
            _time
        ).GetAsync(CancellationToken.None);
        Assert.Equal(
            ["00000000-0000-4000-8000-000000000001"],
            after.Get<string[]>(SettingKeys.AlertRecipients)!
        );
    }

    [Fact]
    public async Task TheRecipientAuditEntryHasACountAndAHashButNoAddress()
    {
        SettingsService service = Service();
        await SaveAsync(
            service,
            SettingKeys.AlertRecipients,
            new JsonArray(
                "00000000-0000-4000-8000-000000000002",
                "00000000-0000-4000-8000-000000000003"
            ),
            confirm: true
        );
        await SaveAsync(
            service,
            SettingKeys.AlertRecipients,
            new JsonArray("00000000-0000-4000-8000-000000000002"),
            confirm: true
        );

        List<string> fields = _audit
            .Entries.SelectMany(entry => entry.ChangedFields)
            .ToList();
        Assert.Contains(fields, field =>
            field.StartsWith(
                "recipients before: 2, hash ",
                StringComparison.Ordinal
            )
        );
        Assert.Contains(fields, field =>
            field.StartsWith(
                "recipients after: 1, hash ",
                StringComparison.Ordinal
            )
        );
        Assert.DoesNotContain(fields, field =>
            field.Contains('@', StringComparison.Ordinal)
        );
        Assert.DoesNotContain(
            (await service.ChangesAsync(_owner, CancellationToken.None)).Value,
            change => change.Summary.Contains('@', StringComparison.Ordinal)
        );
    }

    // ---- Finding 4: the reader

    private sealed class FailingStore : ISettingsStore
    {
        public bool Fail { get; set; } = true;

        public InMemorySettingsStore Inner { get; } = new();

        public Task<Result<JsonObject?>> ReadAsync(
            string vesselId,
            string documentId,
            CancellationToken cancellationToken
        ) =>
            Fail
                ? throw new IOException("the store is down")
                : Inner.ReadAsync(vesselId, documentId, cancellationToken);

        public Task<Result> UpdateAsync(
            string vesselId,
            string documentId,
            Func<JsonObject, Result> mutate,
            CancellationToken cancellationToken
        ) => Inner.UpdateAsync(vesselId, documentId, mutate, cancellationToken);
    }

    [Fact]
    public async Task ASnapshotThatNeverLoadedSaysSoAndGetAsyncThrowsInsteadOfHandingBackDefaults()
    {
        FailingStore store = new();
        SettingsReader reader = new(store, _time);

        Assert.False(reader.Current.HasLoaded);
        Assert.False(SettingsSnapshot.Empty.HasLoaded);
        await Assert.ThrowsAsync<IOException>(() =>
            reader.GetAsync(CancellationToken.None)
        );
        Assert.False(reader.Current.HasLoaded);

        store.Fail = false;
        Assert.True((await reader.GetAsync(CancellationToken.None)).HasLoaded);
        Assert.True(reader.Current.HasLoaded);
    }

    private sealed class CapturingLogger : ILogger<SettingsReader>
    {
        public List<string> Lines { get; } = [];

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter
        ) => Lines.Add(formatter(state, exception));
    }

    [Fact]
    public async Task ABadStoredKeyIsSkippedAndNamedInTheLogWhileTheRestStillLoads()
    {
        await _store.UpdateAsync(
            Vessels.Nasha,
            SettingDocuments.IdOf("map"),
            body =>
            {
                body["values"] = new JsonObject
                {
                    [SettingKeys.StatsSince] = "not a number",
                };
                return Result.Success();
            },
            CancellationToken.None
        );
        await _store.UpdateAsync(
            Vessels.Nasha,
            SettingDocuments.IdOf("public"),
            body =>
            {
                body["values"] = new JsonObject
                {
                    [SettingKeys.PublicDelayMinutes] = 2880,
                    [SettingKeys.PublicHoldBackNm] = "secret-looking text",
                };
                return Result.Success();
            },
            CancellationToken.None
        );
        CapturingLogger logger = new();

        SettingsSnapshot snapshot = await new SettingsReader(
            _store,
            _time,
            logger
        ).GetAsync(CancellationToken.None);

        Assert.Equal(2880, snapshot.Get<int>(SettingKeys.PublicDelayMinutes));
        Assert.False(snapshot.IsSet(SettingKeys.StatsSince));
        Assert.False(snapshot.IsSet(SettingKeys.PublicHoldBackNm));
        Assert.Contains(logger.Lines, line =>
            line.Contains(SettingKeys.StatsSince, StringComparison.Ordinal)
        );
        Assert.DoesNotContain(logger.Lines, line =>
            line.Contains("secret-looking", StringComparison.Ordinal)
            || line.Contains("not a number", StringComparison.Ordinal)
        );
    }

    // ---- Reading the alarm recipients: unset or unusable fails loudly, with
    // a fixed message that names the key and no address

    private async Task StoreRecipientsAsync(JsonNode? recipients)
    {
        await _store.UpdateAsync(
            Vessels.Nasha,
            SettingDocuments.IdOf("alerts"),
            body =>
            {
                body["values"] = new JsonObject
                {
                    [SettingKeys.AlertRecipients] = recipients,
                };
                return Result.Success();
            },
            CancellationToken.None
        );
    }

    [Fact]
    public async Task UnsetRecipientsThrowAFixedMessageThatNamesTheKeyOnly()
    {
        SettingsSnapshot snapshot = await new SettingsReader(
            _store,
            _time
        ).GetAsync(CancellationToken.None);

        InvalidOperationException problem =
            Assert.Throws<InvalidOperationException>(() =>
                snapshot.Effective(SettingKeys.AlertRecipients)
            );
        Assert.Equal(
            $"Setting '{SettingKeys.AlertRecipients}' needs at least 1 entries and has fewer.",
            problem.Message
        );
    }

    [Fact]
    public async Task AnEmptyStoredRecipientListIsSkippedAndLoggedWithoutItsValueAndReadingStillThrows()
    {
        await StoreRecipientsAsync(new JsonArray());
        CapturingLogger logger = new();

        SettingsSnapshot snapshot = await new SettingsReader(
            _store,
            _time,
            logger
        ).GetAsync(CancellationToken.None);

        Assert.False(snapshot.IsSet(SettingKeys.AlertRecipients));
        Assert.Contains(logger.Lines, line =>
            line.Contains(SettingKeys.AlertRecipients, StringComparison.Ordinal)
        );
        Assert.Throws<InvalidOperationException>(() =>
            snapshot.Get<string[]>(SettingKeys.AlertRecipients)
        );
    }

    [Fact]
    public async Task OneStoredRecipientIsReturned()
    {
        await StoreRecipientsAsync(
            new JsonArray("00000000-0000-4000-8000-000000000004")
        );

        SettingsSnapshot snapshot = await new SettingsReader(
            _store,
            _time
        ).GetAsync(CancellationToken.None);

        Assert.Equal(
            ["00000000-0000-4000-8000-000000000004"],
            snapshot.Get<string[]>(SettingKeys.AlertRecipients)!
        );
    }

    [Fact]
    public async Task SeveralStoredRecipientsKeepTheirOrder()
    {
        await StoreRecipientsAsync(
            new JsonArray(
                "00000000-0000-4000-8000-000000000005",
                "00000000-0000-4000-8000-000000000002",
                "00000000-0000-4000-8000-000000000003"
            )
        );

        SettingsSnapshot snapshot = await new SettingsReader(
            _store,
            _time
        ).GetAsync(CancellationToken.None);

        Assert.Equal(
            [
                "00000000-0000-4000-8000-000000000005",
                "00000000-0000-4000-8000-000000000002",
                "00000000-0000-4000-8000-000000000003",
            ],
            snapshot.Get<string[]>(SettingKeys.AlertRecipients)!
        );
    }

    [Fact]
    public async Task AListWithAnInvalidItemIsSkippedAndLoggedWithoutAnyAddressAndReadingStillThrows()
    {
        await StoreRecipientsAsync(
            new JsonArray(
                "00000000-0000-4000-8000-000000000006",
                "not-an-address-secret"
            )
        );
        CapturingLogger logger = new();

        SettingsSnapshot snapshot = await new SettingsReader(
            _store,
            _time,
            logger
        ).GetAsync(CancellationToken.None);

        Assert.Throws<InvalidOperationException>(() =>
            snapshot.Get<string[]>(SettingKeys.AlertRecipients)
        );
        Assert.Contains(logger.Lines, line =>
            line.Contains(SettingKeys.AlertRecipients, StringComparison.Ordinal)
        );
        Assert.DoesNotContain(logger.Lines, line =>
            line.Contains("not-an-address-secret", StringComparison.Ordinal)
            || line.Contains(
                "00000000-0000-4000-8000-000000000006",
                StringComparison.Ordinal
            )
        );
    }

    [Fact]
    public async Task AfterAStoreFailureTheRecipientsAreNeverHandedBackFromDefaults()
    {
        FailingStore store = new();
        SettingsReader reader = new(store, _time);

        await Assert.ThrowsAsync<IOException>(() =>
            reader.GetAsync(CancellationToken.None)
        );
        Assert.Throws<InvalidOperationException>(() =>
            reader.Current.Get<string[]>(SettingKeys.AlertRecipients)
        );

        store.Fail = false;
        await store.Inner.UpdateAsync(
            Vessels.Nasha,
            SettingDocuments.IdOf("alerts"),
            body =>
            {
                body["values"] = new JsonObject
                {
                    [SettingKeys.AlertRecipients] = new JsonArray(
                        "00000000-0000-4000-8000-000000000007"
                    ),
                };
                return Result.Success();
            },
            CancellationToken.None
        );
        Assert.Equal(
            ["00000000-0000-4000-8000-000000000007"],
            (await reader.GetAsync(CancellationToken.None)).Get<string[]>(
                SettingKeys.AlertRecipients
            )!
        );
    }

    // ---- Finding 5: floors on load, confirmations

    [Theory]
    [InlineData(-1)]
    [InlineData(4321)]
    [InlineData(100000)]
    public async Task AStoredDelayOutsideZeroTo72HoursIsRefusedOnLoadSoTheDefaultApplies(
        int stored
    )
    {
        await _store.UpdateAsync(
            Vessels.Nasha,
            SettingDocuments.IdOf("public"),
            body =>
            {
                body["values"] = new JsonObject
                {
                    [SettingKeys.PublicDelayMinutes] = stored,
                };
                return Result.Success();
            },
            CancellationToken.None
        );

        SettingsSnapshot snapshot = await new SettingsReader(
            _store,
            _time
        ).GetAsync(CancellationToken.None);

        Assert.False(snapshot.IsSet(SettingKeys.PublicDelayMinutes));
        Assert.Equal(1440, snapshot.Get<int>(SettingKeys.PublicDelayMinutes));
    }

    [Fact]
    public async Task AStoredDelayOfZeroOrTheMaximumIsAcceptedAndAnOldDelayInHoursIsIgnored()
    {
        foreach (int minutes in new[] { 0, 1, 4320 })
        {
            await _store.UpdateAsync(
                Vessels.Nasha,
                SettingDocuments.IdOf("public"),
                body =>
                {
                    body["values"] = new JsonObject
                    {
                        [SettingKeys.PublicDelayMinutes] = minutes,
                    };
                    return Result.Success();
                },
                CancellationToken.None
            );

            SettingsSnapshot snapshot = await new SettingsReader(
                _store,
                _time
            ).GetAsync(CancellationToken.None);
            Assert.True(snapshot.IsSet(SettingKeys.PublicDelayMinutes));
            Assert.Equal(
                minutes,
                snapshot.Get<int>(SettingKeys.PublicDelayMinutes)
            );
        }

        // The retired hours key (written by an older build) is left alone: the
        // page and the processors fall back to the default.
        await _store.UpdateAsync(
            Vessels.Nasha,
            SettingDocuments.IdOf("public"),
            body =>
            {
                body["values"] = new JsonObject
                {
                    ["Nasha:Public:DelayHours"] = 48,
                };
                return Result.Success();
            },
            CancellationToken.None
        );

        SettingsSnapshot old = await new SettingsReader(_store, _time).GetAsync(
            CancellationToken.None
        );
        Assert.False(old.IsSet(SettingKeys.PublicDelayMinutes));
        Assert.Equal(1440, old.Get<int>(SettingKeys.PublicDelayMinutes));
    }

    [Fact]
    public async Task SettingTheDelayToZeroNeedsConfirmAndSaysThePrivacyRulesAreOff()
    {
        SettingsService service = Service();

        Result<SettingState> refused = await service.SaveAsync(
            Edit(
                SettingKeys.PublicDelayMinutes,
                await ETagAsync(service, SettingKeys.PublicDelayMinutes)
            ),
            JsonValue.Create(0),
            CancellationToken.None
        );

        Assert.Equal("confirm", refused.Error!.FieldErrors!.Keys.Single());
        Assert.Contains(
            "This switches off the public privacy rules: everyone can see every passage, including the one in progress, and privacy zones and the hold-back are ignored.",
            refused.Error.FieldErrors["confirm"][0],
            StringComparison.Ordinal
        );
        await SaveAsync(
            service,
            SettingKeys.PublicDelayMinutes,
            JsonValue.Create(0),
            confirm: true
        );
        Assert.Contains("confirmed", _audit.Entries.Last().ChangedFields);
        Assert.True(
            (
                await service.SaveAsync(
                    Edit(
                        SettingKeys.PublicDelayMinutes,
                        await ETagAsync(service, SettingKeys.PublicDelayMinutes)
                    ),
                    JsonValue.Create(1440),
                    CancellationToken.None
                )
            ).IsSuccess
        );
    }

    [Fact]
    public async Task LoweringTheDelayNeedsConfirmButRaisingItDoesNot()
    {
        SettingsService service = Service();
        await SaveAsync(
            service,
            SettingKeys.PublicDelayMinutes,
            JsonValue.Create(4320)
        );

        Result<SettingState> lower = await service.SaveAsync(
            Edit(
                SettingKeys.PublicDelayMinutes,
                await ETagAsync(service, SettingKeys.PublicDelayMinutes)
            ),
            JsonValue.Create(2880),
            CancellationToken.None
        );
        Assert.Equal("confirm", lower.Error!.FieldErrors!.Keys.Single());

        await SaveAsync(
            service,
            SettingKeys.PublicDelayMinutes,
            JsonValue.Create(2880),
            confirm: true
        );
        Assert.Contains("confirmed", _audit.Entries.Last().ChangedFields);

        Assert.True(
            (
                await service.SaveAsync(
                    Edit(
                        SettingKeys.PublicDelayMinutes,
                        await ETagAsync(service, SettingKeys.PublicDelayMinutes)
                    ),
                    JsonValue.Create(3000),
                    CancellationToken.None
                )
            ).IsSuccess
        );
        Assert.True(
            (
                await service.SaveAsync(
                    Edit(
                        SettingKeys.PublicDelayMinutes,
                        await ETagAsync(service, SettingKeys.PublicDelayMinutes)
                    ),
                    JsonValue.Create(3000),
                    CancellationToken.None
                )
            ).IsSuccess
        );
    }

    [Fact]
    public async Task SettingTheHoldBackToZeroNeedsConfirmAndOtherValuesDoNot()
    {
        SettingsService service = Service();
        Result<SettingState> zero = await service.SaveAsync(
            Edit(
                SettingKeys.PublicHoldBackNm,
                await ETagAsync(service, SettingKeys.PublicHoldBackNm)
            ),
            JsonValue.Create(0m),
            CancellationToken.None
        );
        Assert.Equal("confirm", zero.Error!.FieldErrors!.Keys.Single());

        await SaveAsync(
            service,
            SettingKeys.PublicHoldBackNm,
            JsonValue.Create(10m)
        );
        await SaveAsync(
            service,
            SettingKeys.PublicHoldBackNm,
            JsonValue.Create(0m),
            confirm: true
        );

        // Already off: raising it needs nothing.
        await SaveAsync(
            service,
            SettingKeys.PublicHoldBackNm,
            JsonValue.Create(5m)
        );
    }

    [Fact]
    public async Task AStoredZoneListThatCannotBeReadIsReplacedOnlyWithConfirm()
    {
        await _store.UpdateAsync(
            Vessels.Nasha,
            SettingDocuments.IdOf("public"),
            body =>
            {
                body["values"] = new JsonObject
                {
                    [SettingKeys.PublicPrivacyZones] = "garbled",
                };
                return Result.Success();
            },
            CancellationToken.None
        );
        SettingsService service = Service();

        // The reader skips the unreadable list, so the page saw the default's
        // ETag.
        string etag = await ETagAsync(service, SettingKeys.PublicPrivacyZones);
        Assert.Equal(SettingsCodec.DefaultETag, etag);

        Result<SettingState> refused = await service.SaveAsync(
            Edit(SettingKeys.PublicPrivacyZones, etag),
            new JsonArray(),
            CancellationToken.None
        );
        Assert.Equal("confirm", refused.Error!.FieldErrors!.Keys.Single());

        Assert.True(
            (
                await service.SaveAsync(
                    Edit(SettingKeys.PublicPrivacyZones, etag, confirm: true),
                    new JsonArray(),
                    CancellationToken.None
                )
            ).IsSuccess
        );
        Assert.Contains(
            "zone list replaced: the stored list could not be read",
            _audit.Entries.SelectMany(entry => entry.ChangedFields)
        );
    }

    // ---- Finding 7: no address or zone name in a validation message (they
    // reach the logs)

    [Fact]
    public async Task ValidationMessagesForSensitiveSettingsCarryNoAddressAndNoZoneName()
    {
        SettingsService service = Service();
        List<string> messages = new()
        {
            (
                await service.SaveAsync(
                    Edit(
                        SettingKeys.AlertRecipients,
                        SettingsCodec.DefaultETag,
                        true
                    ),
                    new JsonArray("not-an-address-secret"),
                    CancellationToken.None
                )
            )
                .Error!
                .Message,
            (
                await service.SaveAsync(
                    Edit(
                        SettingKeys.AlertRecipients,
                        SettingsCodec.DefaultETag,
                        true
                    ),
                    new JsonArray(
                        "00000000-0000-4000-8000-000000000008",
                        "00000000-0000-4000-8000-000000000008"
                    ),
                    CancellationToken.None
                )
            )
                .Error!
                .Message,
            (
                await service.SaveAsync(
                    Edit(
                        SettingKeys.PublicPrivacyZones,
                        SettingsCodec.DefaultETag,
                        true
                    ),
                    new JsonArray(Zone("Secret Marina", 95, 20)),
                    CancellationToken.None
                )
            )
                .Error!
                .Message,
            (
                await service.SaveAsync(
                    Edit(
                        SettingKeys.PublicPrivacyZones,
                        SettingsCodec.DefaultETag,
                        true
                    ),
                    new JsonArray(
                        Zone("Secret Marina", 10, 20),
                        Zone("secret marina", 11, 21)
                    ),
                    CancellationToken.None
                )
            )
                .Error!
                .Message,
            (
                await service.SaveAsync(
                    Edit(
                        SettingKeys.PublicPrivacyZones,
                        SettingsCodec.DefaultETag,
                        true
                    ),
                    new JsonArray(Zone("Secret Marina", 10, 20, 900m)),
                    CancellationToken.None
                )
            )
                .Error!
                .Message,
        };

        Assert.All(messages, message =>
        {
            Assert.DoesNotContain(
                "secret",
                message,
                StringComparison.OrdinalIgnoreCase
            );
            Assert.DoesNotContain(
                "dup@",
                message,
                StringComparison.OrdinalIgnoreCase
            );
            Assert.DoesNotContain(
                "example.com",
                message,
                StringComparison.OrdinalIgnoreCase
            );
        });
    }
}
