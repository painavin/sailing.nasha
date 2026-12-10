/*
 * Module Name
 *
 *      PositionFixFacts.cs
 *
 * Abstract
 *
 *      PositionFix and its stored document (decision #82): the deterministic id, the day taken from the fix time and
 *      never the clock, the time as epoch milliseconds, the checks, and nothing about the device on the document.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;

using NashaLib.Domain;
using NashaLib.Domain.Tracking;
using NashaLib.Storage;

using Xunit;

namespace NashaLib.Tests;

public class PositionFixFacts
{
    private static readonly DateTimeOffset _time = new(2025, 6, 15, 22, 8, 45, TimeSpan.Zero);

    internal static PositionFix Fix(string fixId = "1001", DateTimeOffset? time = null, string source = "inreach-1", string vessel = Vessels.Nasha) =>
        new(vessel, source, FixSourceKind.Import, fixId, time ?? _time, -41.5, 83.25, Valid: true)
        {
            AltitudeM = 12.5,
            SogMps = 2.0,
            CogDegTrue = 270.0,
        };

    [Fact]
    public void TheIdIsTheSourceAndTheSourceFixIdSoItIsTheSameEveryTime()
    {
        Assert.Equal("inreach-1:1001", Fix().Id);
        Assert.Equal(Fix().Id, Fix(time: _time.AddDays(1)).Id);
        Assert.NotEqual(Fix().Id, Fix(source: "inreach-2").Id);
        Assert.Equal("inreach-1:1001", FixDocument.From(Fix()).Id);
    }

    [Theory]
    [InlineData("2025-06-15T23:59:59Z", "2025-06-15")]
    [InlineData("2025-06-16T00:00:00Z", "2025-06-16")]
    [InlineData("2025-12-31T23:59:59.999Z", "2025-12-31")]
    [InlineData("2026-01-01T00:00:00Z", "2026-01-01")]
    public void TheDayIsTheUtcDateOfTheFixAtTheMidnightBoundary(string time, string day)
    {
        Assert.Equal(day, Fix(time: DateTimeOffset.Parse(time, null, System.Globalization.DateTimeStyles.AssumeUniversal)).Day);
    }

    [Fact]
    public void ALocalOffsetTimeIsConvertedToTheUtcDay()
    {
        var late = new DateTimeOffset(2025, 6, 15, 23, 30, 0, TimeSpan.FromHours(-5));
        var early = new DateTimeOffset(2025, 6, 16, 0, 30, 0, TimeSpan.FromHours(5));

        Assert.Equal("2025-06-16", Fix(time: late).Day);
        Assert.Equal("2025-06-15", Fix(time: early).Day);
    }

    [Fact]
    public void TheDayComesFromTheFixTimeNotTheClock()
    {
        var old = Fix(time: new DateTimeOffset(2018, 11, 17, 0, 52, 15, TimeSpan.Zero));

        Assert.Equal("2018-11-17", FixDocument.From(old).Day);
        Assert.NotEqual(DateTimeOffset.UtcNow.ToString("yyyy-MM-dd"), old.Day);
    }

    [Fact]
    public void TheTimeIsStoredAsAnIntegerOfEpochMilliseconds()
    {
        var document = FixDocument.From(Fix(time: new DateTimeOffset(2025, 6, 15, 22, 8, 45, 250, TimeSpan.Zero)));

        var node = JsonNode.Parse(document.ToJson())!.AsObject();

        Assert.Equal(JsonValueKind.Number, node["time"]!.GetValueKind());
        Assert.Equal(1750025325250L, node["time"]!.GetValue<long>());
        Assert.Equal(1750025325250L, document.Time);
    }

    [Fact]
    public void TheDocumentHasTheAgreedCamelCaseShapeAndNothingAboutTheDevice()
    {
        var node = JsonNode.Parse(FixDocument.From(Fix()).ToJson())!.AsObject();

        Assert.Equal(
            ["altM", "cogDegTrue", "day", "id", "lat", "lon", "rawRef", "sogMps", "source", "sourceFixId", "sourceKind", "time", "type", "valid", "vesselId"],
            node.Select(property => property.Key).Order(StringComparer.Ordinal));
        Assert.Equal("fix", node["type"]!.GetValue<string>());
        Assert.Equal("import", node["sourceKind"]!.GetValue<string>());
        Assert.Equal("2025-06-15", node["day"]!.GetValue<string>());
        Assert.Null(node["rawRef"]);
    }

    [Fact]
    public void ADocumentRoundTripsToTheSameFixToTheMillisecond()
    {
        var fix = Fix(time: new DateTimeOffset(2025, 6, 15, 22, 8, 45, 123, TimeSpan.Zero));

        var back = FixDocument.FromJson(FixDocument.From(fix).ToJson()).ToFix();

        Assert.Equal(fix, back);
    }

    [Fact]
    public void AFixWithNoOptionalMeasurementsRoundTripsWithNulls()
    {
        var fix = new PositionFix(Vessels.Sim, "sim-boat", FixSourceKind.Push, "a:b", _time, 0, 0, Valid: false);

        var back = FixDocument.FromJson(FixDocument.From(fix).ToJson()).ToFix();

        Assert.Equal(fix, back);
        Assert.Null(back.AltitudeM);
        Assert.False(back.Valid);
    }

    [Fact]
    public void TheEpochItselfIsValidAndEarlierIsNot()
    {
        var epoch = Fix(time: DateTimeOffset.UnixEpoch);

        Assert.Null(epoch.Check());
        Assert.Equal("1970-01-01", epoch.Day);
        Assert.Equal(0L, FixDocument.From(epoch).Time);
        Assert.NotNull(Fix(time: DateTimeOffset.UnixEpoch.AddMilliseconds(-1)).Check());
        Assert.Throws<ArgumentException>(() => FixDocument.From(Fix(time: new DateTimeOffset(1969, 12, 31, 0, 0, 0, TimeSpan.Zero))));
    }

    [Fact]
    public void AFixMoreThanADayAheadOfTheClockIsInTheFuture()
    {
        var now = new DateTimeOffset(2026, 12, 10, 12, 0, 0, TimeSpan.Zero);

        Assert.False(Fix(time: now.AddHours(23)).IsInFuture(now));
        Assert.False(Fix(time: now + PositionFix.MaxFutureSkew).IsInFuture(now));
        Assert.True(Fix(time: now + PositionFix.MaxFutureSkew + TimeSpan.FromMilliseconds(1)).IsInFuture(now));
        Assert.False(Fix(time: now.AddYears(-8)).IsInFuture(now));
    }

    [Theory]
    [InlineData(90, 0, true)]
    [InlineData(-90, 180, true)]
    [InlineData(90.0001, 0, false)]
    [InlineData(0, -180.0001, false)]
    [InlineData(double.NaN, 0, false)]
    [InlineData(0, double.PositiveInfinity, false)]
    public void CoordinatesMustBeFiniteAndInRange(double latitude, double longitude, bool valid)
    {
        var fix = Fix() with { Latitude = latitude, Longitude = longitude };

        Assert.Equal(valid, fix.Check() is null);
    }

    [Theory]
    [InlineData("nasha", "Inreach", "1")]
    [InlineData("nasha", "in reach", "1")]
    [InlineData("nasha", "in:reach", "1")]
    [InlineData("nasha", "", "1")]
    [InlineData("nasha", "inreach-1", "")]
    [InlineData("nasha", "inreach-1", "a/b")]
    [InlineData("nasha", "inreach-1", "a\\b")]
    [InlineData("nasha", "inreach-1", "a?b")]
    [InlineData("nasha", "inreach-1", "a#b")]
    [InlineData("nasha", "inreach-1", "a\nb")]
    [InlineData("pirate", "inreach-1", "1")]
    public void BadIdPartsAndUnknownVesselsAreRefused(string vessel, string source, string fixId)
    {
        Assert.NotNull(Fix(fixId, source: source, vessel: vessel).Check());
    }

    [Fact]
    public void AnIdPartIsLimitedToOneHundredCharacters()
    {
        Assert.Null(Fix(new string('1', PositionFix.MaxIdPartLength)).Check());
        Assert.NotNull(Fix(new string('1', PositionFix.MaxIdPartLength + 1)).Check());
    }

    [Theory]
    [InlineData(-0.1, null, null)]
    [InlineData(null, -1.0, null)]
    [InlineData(null, 360.1, null)]
    [InlineData(null, null, double.NaN)]
    public void SpeedCourseAndAltitudeMustBeSensible(double? sog, double? cog, double? altitude)
    {
        var fix = Fix() with { SogMps = sog, CogDegTrue = cog, AltitudeM = altitude };

        Assert.NotNull(fix.Check());
    }
}
