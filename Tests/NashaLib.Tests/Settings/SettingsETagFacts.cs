/*
 * Module Name
 *
 *      SettingsETagFacts.cs
 *
 * Reference
 *
 *      docs/architecture/tracking/gps-fix-processing.md section 3.5
 *
 * Abstract
 *
 *      Facts for gps-fix-processing section 3.5's ETag rule: the ETag the page
 *      gets, the one a save checks and the one a save returns are all hashed
 *      from the same normalised form, even when the stored value was written in
 *      some other spelling.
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
using Microsoft.Extensions.Time.Testing;
using NashaLib.Common;
using NashaLib.Logbook;
using NashaLib.Settings;
using NashaLib.Tracking;
using Xunit;

namespace NashaLib.Tests;

public sealed class SettingsETagFacts
{
    private const string Region = "Nasha:General:CruisingRegion";

    private static readonly string _categories =
        LogbookOptions.SectionName + ":Categories";

    private static readonly IReadOnlySet<Role> _owner = new HashSet<Role>
    {
        Role.Owner,
    };

    private readonly InMemorySettingsStore _store = new();

    private readonly FakeTimeProvider _time = new(
        new DateTimeOffset(2026, 12, 10, 12, 0, 0, TimeSpan.Zero)
    );

    private readonly SettingsService _service;

    public SettingsETagFacts()
    {
        SettingsReader reader = new(_store, _time);
        _service = new SettingsService(
            _store,
            reader,
            new InMemoryAuditLog(),
            [],
            [],
            _time
        );
    }

    // Written straight to the store, the way an import or an older build would
    // have, with no validation.
    private async Task SeedAsync(string key, JsonNode raw)
    {
        Assert.True(
            SettingsCatalog.TryGet(key, out SettingDefinition definition)
        );
        Result written = await _store.UpdateAsync(
            Vessels.Nasha,
            SettingDocuments.IdOf(definition.Area),
            body =>
            {
                JsonObject values =
                    body["values"] as JsonObject ?? new JsonObject();
                values[key] = raw;
                body["values"] = values;
                return Result.Success();
            },
            CancellationToken.None
        );
        Assert.True(written.IsSuccess);
    }

    private async Task<SettingState> ListedAsync(string key) =>
        (await _service.ListAsync(_owner, CancellationToken.None)).Value.Single(
            state => state.Definition.Key == key
        );

    private Task<Result<SettingState>> SaveAsync(
        string key,
        JsonNode? value,
        string etag,
        bool confirm = false
    ) =>
        _service.SaveAsync(
            new SettingsEdit("actor-1", _owner, key, etag)
            {
                Confirm = confirm,
            },
            value,
            CancellationToken.None
        );

    // Reordered properties, a padded name and no radius: all three are spelled
    // differently once normalised.
    private static JsonArray RawZones() =>
        new(
            new JsonObject
            {
                ["radiusNm"] = 5.0,
                ["lon"] = 20.0,
                ["lat"] = 10.0,
                ["name"] = "  Test one  ",
            },
            new JsonObject
            {
                ["lon"] = 21.0,
                ["lat"] = 11.0,
                ["name"] = "Test two",
            }
        );

    private static JsonArray Zones(decimal firstRadius, bool second = true)
    {
        JsonArray zones = new(
            new JsonObject
            {
                ["name"] = "Test one",
                ["lat"] = 10.0,
                ["lon"] = 20.0,
                ["radiusNm"] = firstRadius,
            }
        );
        if (second)
        {
            zones.Add(
                new JsonObject
                {
                    ["name"] = "Test two",
                    ["lat"] = 11.0,
                    ["lon"] = 21.0,
                    ["radiusNm"] = 25m,
                }
            );
        }

        return zones;
    }

    private static JsonArray BadZones() =>
        new(
            new JsonObject
            {
                ["name"] = "Test one",
                ["lat"] = 999.0,
                ["lon"] = 20.0,
            }
        );

    [Fact]
    public async Task AZoneListStoredInAnotherSpellingCanBeSavedWithTheETagTheListGaveAndAgainWithTheOneTheSaveReturned()
    {
        await SeedAsync(SettingKeys.PublicPrivacyZones, RawZones());
        SettingState listed = await ListedAsync(SettingKeys.PublicPrivacyZones);
        Assert.False(listed.IsDefault);

        Result<SettingState> first = await SaveAsync(
            SettingKeys.PublicPrivacyZones,
            Zones(30m),
            listed.ETag
        );
        Assert.True(first.IsSuccess, first.ToString());
        Result<SettingState> second = await SaveAsync(
            SettingKeys.PublicPrivacyZones,
            Zones(40m),
            first.Value.ETag
        );
        Assert.True(second.IsSuccess, second.ToString());
        Assert.Equal(
            (await ListedAsync(SettingKeys.PublicPrivacyZones)).ETag,
            second.Value.ETag
        );
    }

    [Fact]
    public async Task AStaleETagOnAZoneListStoredInAnotherSpellingIsStillAConflictCarryingTheCurrentValue()
    {
        await SeedAsync(SettingKeys.PublicPrivacyZones, RawZones());
        string stale = (await ListedAsync(SettingKeys.PublicPrivacyZones)).ETag;
        Assert.True(
            (
                await SaveAsync(
                    SettingKeys.PublicPrivacyZones,
                    Zones(30m),
                    stale
                )
            ).IsSuccess
        );

        Result<SettingState> result = await SaveAsync(
            SettingKeys.PublicPrivacyZones,
            Zones(40m),
            stale
        );

        Assert.Equal(ErrorKind.Conflict, result.Error!.Kind);
        SettingState current = Assert.IsType<SettingState>(
            result.Error.Details
        );
        Assert.Equal(
            "Test one",
            current.Value![0]!["name"]!.GetValue<string>()
        );
        Assert.Equal(
            (await ListedAsync(SettingKeys.PublicPrivacyZones)).ETag,
            current.ETag
        );
    }

    [Fact]
    public async Task RemovingOrShrinkingAZoneStoredInAnotherSpellingStillNeedsTheConfirmation()
    {
        await SeedAsync(SettingKeys.PublicPrivacyZones, RawZones());
        string etag = (await ListedAsync(SettingKeys.PublicPrivacyZones)).ETag;

        Result<SettingState> removed = await SaveAsync(
            SettingKeys.PublicPrivacyZones,
            Zones(5m, second: false),
            etag
        );
        Assert.Equal(ErrorKind.Validation, removed.Error!.Kind);
        Result<SettingState> shrunk = await SaveAsync(
            SettingKeys.PublicPrivacyZones,
            Zones(2m),
            etag
        );
        Assert.Equal(ErrorKind.Validation, shrunk.Error!.Kind);

        Assert.True(
            (
                await SaveAsync(
                    SettingKeys.PublicPrivacyZones,
                    Zones(2m),
                    etag,
                    confirm: true
                )
            ).IsSuccess
        );
    }

    [Fact]
    public async Task AZoneListThatFailsValidationActsAsTheDefaultWithTheDefaultETagAndTakesASaveWithIt()
    {
        await SeedAsync(SettingKeys.PublicPrivacyZones, BadZones());
        SettingState listed = await ListedAsync(SettingKeys.PublicPrivacyZones);
        Assert.True(listed.IsDefault);
        Assert.Equal(SettingsCodec.DefaultETag, listed.ETag);

        // Replacing an unreadable stored list keeps its confirmation: it may
        // hold zones the Owner meant to keep.
        Result<SettingState> unconfirmed = await SaveAsync(
            SettingKeys.PublicPrivacyZones,
            Zones(30m),
            SettingsCodec.DefaultETag
        );
        Assert.Equal(ErrorKind.Validation, unconfirmed.Error!.Kind);
        Result<SettingState> saved = await SaveAsync(
            SettingKeys.PublicPrivacyZones,
            Zones(30m),
            SettingsCodec.DefaultETag,
            confirm: true
        );

        Assert.True(saved.IsSuccess, saved.ToString());
        Assert.False(saved.Value.IsDefault);
    }

    [Fact]
    public async Task AnInvalidZoneListIsStillRefusedOnSave()
    {
        Result<SettingState> refused = await SaveAsync(
            SettingKeys.PublicPrivacyZones,
            BadZones(),
            SettingsCodec.DefaultETag
        );

        Assert.Equal(ErrorKind.Validation, refused.Error!.Kind);
    }

    [Fact]
    public async Task AScalarStoredWithPaddingCanBeSavedWithTheETagTheListGaveAndAgainWithTheReturnedOne()
    {
        await SeedAsync(Region, JsonValue.Create("  Gulf Coast  ")!);
        SettingState listed = await ListedAsync(Region);
        Assert.Equal("Gulf Coast", listed.Value!.GetValue<string>());

        Result<SettingState> first = await SaveAsync(
            Region,
            JsonValue.Create("Keys"),
            listed.ETag
        );
        Assert.True(first.IsSuccess, first.ToString());
        Result<SettingState> second = await SaveAsync(
            Region,
            JsonValue.Create("Bahamas"),
            first.Value.ETag
        );
        Assert.True(second.IsSuccess, second.ToString());
    }

    [Fact]
    public async Task AStaleETagOnAPaddedScalarIsAConflictCarryingTheCurrentValue()
    {
        await SeedAsync(Region, JsonValue.Create("  Gulf Coast  ")!);
        string stale = (await ListedAsync(Region)).ETag;
        Assert.True(
            (await SaveAsync(Region, JsonValue.Create("Keys"), stale)).IsSuccess
        );

        Result<SettingState> result = await SaveAsync(
            Region,
            JsonValue.Create("Bahamas"),
            stale
        );

        Assert.Equal(ErrorKind.Conflict, result.Error!.Kind);
        Assert.Equal(
            "Keys",
            Assert
                .IsType<SettingState>(result.Error.Details)
                .Value!.GetValue<string>()
        );
    }

    [Fact]
    public async Task AScalarThatFailsValidationActsAsTheDefaultWithTheDefaultETag()
    {
        await SeedAsync(Region, JsonValue.Create("Zone 51")!);
        SettingState listed = await ListedAsync(Region);
        Assert.True(listed.IsDefault);
        Assert.Equal(SettingsCodec.DefaultETag, listed.ETag);

        Result<SettingState> saved = await SaveAsync(
            Region,
            JsonValue.Create("Keys"),
            SettingsCodec.DefaultETag
        );

        Assert.True(saved.IsSuccess, saved.ToString());
    }

    [Fact]
    public async Task AStringListStoredWithPaddingCanBeSavedWithTheETagTheListGaveAndAgainWithTheReturnedOne()
    {
        await SeedAsync(_categories, new JsonArray("  Rigging ", "Engine"));
        SettingState listed = await ListedAsync(_categories);
        Assert.Equal("Rigging", listed.Value![0]!.GetValue<string>());

        Result<SettingState> first = await SaveAsync(
            _categories,
            new JsonArray("Rigging", "Engine", "Sails"),
            listed.ETag
        );
        Assert.True(first.IsSuccess, first.ToString());
        Result<SettingState> second = await SaveAsync(
            _categories,
            new JsonArray("Rigging", "Sails"),
            first.Value.ETag
        );
        Assert.True(second.IsSuccess, second.ToString());
    }

    [Fact]
    public async Task AStaleETagOnAPaddedStringListIsAConflictCarryingTheCurrentValue()
    {
        await SeedAsync(_categories, new JsonArray("  Rigging ", "Engine"));
        string stale = (await ListedAsync(_categories)).ETag;
        Assert.True(
            (
                await SaveAsync(_categories, new JsonArray("Rigging"), stale)
            ).IsSuccess
        );

        Result<SettingState> result = await SaveAsync(
            _categories,
            new JsonArray("Engine"),
            stale
        );

        Assert.Equal(ErrorKind.Conflict, result.Error!.Kind);
        Assert.Single(
            Assert.IsType<SettingState>(result.Error.Details).Value!.AsArray()
        );
    }

    [Fact]
    public async Task AStringListThatFailsValidationActsAsTheDefaultWithTheDefaultETag()
    {
        await SeedAsync(_categories, new JsonArray("Rigging", "rigging"));
        SettingState listed = await ListedAsync(_categories);
        Assert.True(listed.IsDefault);
        Assert.Equal(SettingsCodec.DefaultETag, listed.ETag);

        Result<SettingState> saved = await SaveAsync(
            _categories,
            new JsonArray("Rigging"),
            SettingsCodec.DefaultETag
        );

        Assert.True(saved.IsSuccess, saved.ToString());
    }
}
