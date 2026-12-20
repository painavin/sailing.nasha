/*
 * Module Name
 *
 *      SettingValidatorFacts.cs
 *
 * Abstract
 *
 *      Tests: setting validator.
 *
 * Author
 *
 *      Navin Pai
 *
 */
// Facts about SettingValidator and the privacy-zone rules: types, ranges right
// on the limits, choices and list shapes.
using System;
using System.Linq;
using System.Text.Json.Nodes;
using NashaLib.Common;
using NashaLib.Settings;
using Xunit;

namespace NashaLib.Tests;

public sealed class SettingValidatorFacts
{
    private static SettingDefinition Of(string key) =>
        SettingsCatalog.TryGet(key, out SettingDefinition? setting)
            ? setting
            : throw new InvalidOperationException(key);

    private static JsonNode? Num(decimal value) => JsonValue.Create(value);

    [Theory]
    [InlineData(-1, false)]
    [InlineData(0, true)]
    [InlineData(1, true)]
    [InlineData(1440, true)]
    [InlineData(4320, true)]
    [InlineData(4321, false)]
    public void TheDelayIsAnyWholeMinuteFromZeroTo72Hours(
        int minutes,
        bool accepted
    )
    {
        Result<JsonNode?> result = SettingValidator.Validate(
            Of(SettingKeys.PublicDelayMinutes),
            JsonValue.Create(minutes)
        );
        Assert.Equal(accepted, result.IsSuccess);
    }

    [Fact]
    public void TheDelayRefusalNamesTheRangeAsATime()
    {
        Result<JsonNode?> result = SettingValidator.Validate(
            Of(SettingKeys.PublicDelayMinutes),
            JsonValue.Create(4321)
        );

        Assert.Contains(
            "Use a time from 00:00 to 72:00.",
            result.Error!.Message,
            StringComparison.Ordinal
        );
    }

    [Fact]
    public void AWholeNumberSettingRefusesAFractionAndText()
    {
        SettingDefinition delay = Of(SettingKeys.PublicDelayMinutes);
        Assert.True(
            SettingValidator.Validate(delay, JsonValue.Create(1.5)).IsFailure
        );
        Assert.True(
            SettingValidator.Validate(delay, JsonValue.Create("24")).IsFailure
        );
        Assert.True(SettingValidator.Validate(delay, null).IsFailure);
    }

    [Theory]
    [InlineData("0", true)]
    [InlineData("25", true)]
    [InlineData("500", true)]
    [InlineData("500.1", false)]
    [InlineData("-0.1", false)]
    public void HoldBackNmIsADecimalFromZeroToFiveHundred(
        string text,
        bool accepted
    )
    {
        Assert.Equal(
            accepted,
            SettingValidator
                .Validate(
                    Of(SettingKeys.PublicHoldBackNm),
                    JsonNode.Parse(text)
                )
                .IsSuccess
        );
    }

    [Fact]
    public void ATextSettingIsTrimmedAndBoundedAndMatchesItsPattern()
    {
        SettingDefinition region = Of("Nasha:General:CruisingRegion");
        Assert.Equal(
            "Florida",
            SettingValidator
                .Validate(region, JsonValue.Create("  Florida "))
                .Value!.GetValue<string>()
        );
        Assert.True(
            SettingValidator.Validate(region, JsonValue.Create("   ")).IsFailure
        );
        Assert.True(
            SettingValidator
                .Validate(region, JsonValue.Create("26.1N 80.1W"))
                .IsFailure
        );
        Assert.True(
            SettingValidator
                .Validate(region, JsonValue.Create(new string('a', 41)))
                .IsFailure
        );
        Assert.True(
            SettingValidator
                .Validate(region, JsonValue.Create(new string('a', 40)))
                .IsSuccess
        );
        Assert.True(
            SettingValidator
                .Validate(region, JsonValue.Create("Flor\u0007ida"))
                .IsFailure
        );
    }

    [Fact]
    public void AChoiceMustBeOneOfTheChoicesIncludingRunTimeOnes()
    {
        SettingDefinition tiles = Of(SettingKeys.BasemapTilesFile);
        Assert.True(
            SettingValidator
                .Validate(
                    tiles,
                    JsonValue.Create("maptiles-20261209.pmtiles"),
                    ["maptiles-20261209.pmtiles"]
                )
                .IsSuccess
        );
        Assert.True(
            SettingValidator
                .Validate(
                    tiles,
                    JsonValue.Create("../secrets.pmtiles"),
                    ["maptiles-20261209.pmtiles"]
                )
                .IsFailure
        );
        Assert.True(
            SettingValidator
                .Validate(tiles, JsonValue.Create(string.Empty), [])
                .IsSuccess
        );
        Assert.True(
            SettingValidator
                .Validate(
                    Of("Nasha:Cameras:PublicResolution"),
                    JsonValue.Create("Purple")
                )
                .IsFailure
        );
    }

    [Fact]
    public void AnInstantIsUtcFromNineteenSeventy()
    {
        SettingDefinition since = Of(SettingKeys.StatsSince);
        Assert.Equal(
            "2025-03-01T00:00:00Z",
            SettingValidator
                .Validate(since, JsonValue.Create("2025-03-01T00:00:00Z"))
                .Value!.GetValue<string>()
        );
        Assert.True(
            SettingValidator
                .Validate(since, JsonValue.Create("2025-03-01T00:00:00+02:00"))
                .IsFailure
        );
        Assert.True(
            SettingValidator
                .Validate(since, JsonValue.Create("1969-12-31T23:59:59Z"))
                .IsFailure
        );
        Assert.True(
            SettingValidator
                .Validate(since, JsonValue.Create("2025-03-01"))
                .IsFailure
        );
    }

    [Fact]
    public void AStringListRefusesDuplicatesBadEntriesAndTooMany()
    {
        SettingDefinition recipients = Of(SettingKeys.AlertRecipients);
        Assert.True(
            SettingValidator
                .Validate(
                    recipients,
                    new JsonArray(
                        "00000000-0000-4000-8000-000000000001",
                        "00000000-0000-4000-8000-000000000002"
                    )
                )
                .IsSuccess
        );
        Assert.True(
            SettingValidator
                .Validate(
                    recipients,
                    new JsonArray(
                        "00000000-0000-4000-8000-000000000001",
                        "00000000-0000-4000-8000-000000000001"
                    )
                )
                .IsFailure
        );
        Assert.True(
            SettingValidator
                .Validate(recipients, new JsonArray("person@example.com"))
                .IsFailure
        );
        Assert.True(
            SettingValidator
                .Validate(
                    recipients,
                    new JsonArray(
                        "00000000-0000-4000-8000-000000000001",
                        "00000000-0000-4000-8000-000000000002",
                        "00000000-0000-4000-8000-000000000003",
                        "00000000-0000-4000-8000-000000000004",
                        "00000000-0000-4000-8000-000000000005"
                    )
                )
                .IsSuccess
        );
        Assert.True(
            SettingValidator
                .Validate(
                    recipients,
                    new JsonArray(
                        "00000000-0000-4000-8000-000000000001",
                        "00000000-0000-4000-8000-000000000002",
                        "00000000-0000-4000-8000-000000000003",
                        "00000000-0000-4000-8000-000000000004",
                        "00000000-0000-4000-8000-000000000005",
                        "00000000-0000-4000-8000-000000000006"
                    )
                )
                .IsFailure
        );
    }

    [Fact]
    public void AFactAnActionAndALinkCannotBeValidatedForSaving()
    {
        Assert.True(
            SettingValidator
                .Validate(Of("Nasha:About:Version"), JsonValue.Create("1"))
                .IsFailure
        );
    }

    private static JsonObject Zone(
        string name,
        double lat,
        double lon,
        decimal? radius = 25m
    )
    {
        JsonObject zone = new()
        {
            ["name"] = name,
            ["lat"] = lat,
            ["lon"] = lon,
        };
        if (radius is { } value)
        {
            zone["radiusNm"] = value;
        }

        return zone;
    }

    // Made-up places only: no real coordinate is ever committed.
    [Theory]
    [InlineData(-90, -180, true)]
    [InlineData(90, 180, true)]
    [InlineData(90.0001, 0, false)]
    [InlineData(-90.0001, 0, false)]
    [InlineData(0, 180.0001, false)]
    [InlineData(0, -180.0001, false)]
    public void AZoneLatitudeAndLongitudeAreCheckedOnTheirLimits(
        double lat,
        double lon,
        bool accepted
    )
    {
        Assert.Equal(
            accepted,
            SettingValidator
                .Validate(
                    Of(SettingKeys.PublicPrivacyZones),
                    new JsonArray(Zone("Test zone", lat, lon))
                )
                .IsSuccess
        );
    }

    [Theory]
    [InlineData("0.1", true)]
    [InlineData("25", true)]
    [InlineData("500", true)]
    [InlineData("0.09", false)]
    [InlineData("500.1", false)]
    [InlineData("0", false)]
    public void AZoneRadiusIsFromPointOneToFiveHundredNauticalMiles(
        string radius,
        bool accepted
    )
    {
        Result<JsonNode?> result = SettingValidator.Validate(
            Of(SettingKeys.PublicPrivacyZones),
            new JsonArray(
                Zone(
                    "Test zone",
                    10,
                    20,
                    decimal.Parse(
                        radius,
                        System.Globalization.CultureInfo.InvariantCulture
                    )
                )
            )
        );
        Assert.Equal(accepted, result.IsSuccess);
    }

    [Fact]
    public void AZoneWithNoRadiusGetsTwentyFiveAndTheStoredListIsComplete()
    {
        Result<JsonNode?> result = SettingValidator.Validate(
            Of(SettingKeys.PublicPrivacyZones),
            new JsonArray(Zone("  Test zone ", 10, 20, radius: null))
        );
        JsonObject stored = (JsonObject)((JsonArray)result.Value!)[0]!;
        Assert.Equal("Test zone", stored["name"]!.GetValue<string>());
        Assert.Equal(25m, stored["radiusNm"]!.GetValue<decimal>());
    }

    [Fact]
    public void ZoneNamesMustBeUniqueAndNotEmptyAndTheListIsCapped()
    {
        SettingDefinition zones = Of(SettingKeys.PublicPrivacyZones);
        Assert.True(
            SettingValidator
                .Validate(
                    zones,
                    new JsonArray(Zone("One", 1, 1), Zone("one", 2, 2))
                )
                .IsFailure
        );
        Assert.True(
            SettingValidator
                .Validate(zones, new JsonArray(Zone("  ", 1, 1)))
                .IsFailure
        );
        Assert.True(
            SettingValidator
                .Validate(zones, new JsonArray(Zone(new string('n', 61), 1, 1)))
                .IsFailure
        );
        Assert.True(
            SettingValidator.Validate(zones, new JsonArray()).IsSuccess
        );

        JsonArray Many(int count) =>
            new([
                .. Enumerable
                    .Range(0, count)
                    .Select(idx => (JsonNode?)Zone($"Zone {idx}", 1, 1)),
            ]);
        Assert.True(SettingValidator.Validate(zones, Many(50)).IsSuccess);
        Assert.True(SettingValidator.Validate(zones, Many(51)).IsFailure);
    }

    [Fact]
    public void ADiffNamesWhatChangedAndAsksForConfirmationOnlyWhenRemovingOrShrinking()
    {
        PrivacyZone[] before = new[]
        {
            new PrivacyZone("A", 1, 1, 25m),
            new PrivacyZone("B", 2, 2, 10m),
        };

        ZoneChanges added = PrivacyZones.Diff(
            before,
            [.. before, new PrivacyZone("C", 3, 3, 5m)]
        );
        Assert.Equal(["C"], added.Added);
        Assert.False(added.NeedsConfirmation);

        ZoneChanges grown = PrivacyZones.Diff(
            before,
            [before[0], before[1] with { RadiusNm = 50m }]
        );
        Assert.Equal(["B"], grown.Changed);
        Assert.False(grown.NeedsConfirmation);

        ZoneChanges shrunk = PrivacyZones.Diff(
            before,
            [before[0], before[1] with { RadiusNm = 9.9m }]
        );
        Assert.True(shrunk.NeedsConfirmation);

        ZoneChanges removed = PrivacyZones.Diff(before, [before[0]]);
        Assert.Equal(["B"], removed.Removed);
        Assert.True(removed.NeedsConfirmation);

        ZoneChanges moved = PrivacyZones.Diff(
            before,
            [before[0], before[1] with { Lat = 2.5 }]
        );
        Assert.True(moved.NeedsConfirmation);

        ZoneChanges same = PrivacyZones.Diff(before, before);
        Assert.False(same.Any);
    }
}
