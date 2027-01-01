/*
 * Module Name
 *
 *      GpsFixFacts.cs
 *
 * Reference
 *
 *      docs/architecture/tracking/position-data.md section 3
 *
 * Abstract
 *
 *      GpsFix and its stored document: the deterministic id, the day taken from
 *      the GPS fix time and never the clock, the time as epoch milliseconds,
 *      the checks, and nothing about the device on the document.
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
using NashaLib.Common;
using NashaLib.Tracking;
using Xunit;

namespace NashaLib.Tests;

public class GpsFixFacts
{
    private static readonly DateTimeOffset _time = new(
        2025,
        6,
        15,
        22,
        8,
        45,
        TimeSpan.Zero
    );

    internal static GpsFix MakeGpsFix(
        string gpsFixId = "1001",
        DateTimeOffset? time = null,
        string source = "inreach-1",
        string vessel = Vessels.Nasha
    ) =>
        new(
            vessel,
            source,
            GpsFixSourceKind.Import,
            gpsFixId,
            time ?? _time,
            -41.5,
            83.25,
            Valid: true
        )
        {
            AltitudeM = 12.5,
            SogMps = 2.0,
            CogDegTrue = 270.0,
        };

    [Fact]
    public void TheIdIsTheSourceAndTheSourceGpsFixIdSoItIsTheSameEveryTime()
    {
        Assert.Equal("inreach-1:1001", MakeGpsFix().Id);
        Assert.Equal(MakeGpsFix().Id, MakeGpsFix(time: _time.AddDays(1)).Id);
        Assert.NotEqual(MakeGpsFix().Id, MakeGpsFix(source: "inreach-2").Id);
        Assert.Equal("inreach-1:1001", GpsFixDocument.From(MakeGpsFix()).Id);
    }

    [Theory]
    [InlineData("2025-06-15T23:59:59Z", "2025-06-15")]
    [InlineData("2025-06-16T00:00:00Z", "2025-06-16")]
    [InlineData("2025-12-31T23:59:59.999Z", "2025-12-31")]
    [InlineData("2026-01-01T00:00:00Z", "2026-01-01")]
    public void TheDayIsTheUtcDateOfTheGpsFixAtTheMidnightBoundary(
        string time,
        string day
    )
    {
        Assert.Equal(
            day,
            MakeGpsFix(
                time: DateTimeOffset.Parse(
                    time,
                    null,
                    System.Globalization.DateTimeStyles.AssumeUniversal
                )
            ).Day
        );
    }

    [Fact]
    public void ALocalOffsetTimeIsConvertedToTheUtcDay()
    {
        DateTimeOffset late = new(
            2025,
            6,
            15,
            23,
            30,
            0,
            TimeSpan.FromHours(-5)
        );
        DateTimeOffset early = new(
            2025,
            6,
            16,
            0,
            30,
            0,
            TimeSpan.FromHours(5)
        );

        Assert.Equal("2025-06-16", MakeGpsFix(time: late).Day);
        Assert.Equal("2025-06-15", MakeGpsFix(time: early).Day);
    }

    [Fact]
    public void TheDayComesFromTheGpsFixTimeNotTheClock()
    {
        GpsFix old = MakeGpsFix(
            time: new DateTimeOffset(2018, 11, 17, 0, 52, 15, TimeSpan.Zero)
        );

        Assert.Equal("2018-11-17", GpsFixDocument.From(old).Day);
        Assert.NotEqual(DateTimeOffset.UtcNow.ToString("yyyy-MM-dd"), old.Day);
    }

    [Fact]
    public void TheTimeIsStoredAsAnIntegerOfEpochMilliseconds()
    {
        GpsFixDocument document = GpsFixDocument.From(
            MakeGpsFix(
                time: new DateTimeOffset(
                    2025,
                    6,
                    15,
                    22,
                    8,
                    45,
                    250,
                    TimeSpan.Zero
                )
            )
        );

        JsonObject node = JsonNode.Parse(document.ToJson())!.AsObject();

        Assert.Equal(JsonValueKind.Number, node["time"]!.GetValueKind());
        Assert.Equal(1750025325250L, node["time"]!.GetValue<long>());
        Assert.Equal(1750025325250L, document.Time);
    }

    [Fact]
    public void TheDocumentHasTheAgreedCamelCaseShapeAndNothingAboutTheDevice()
    {
        JsonObject node = JsonNode
            .Parse(GpsFixDocument.From(MakeGpsFix()).ToJson())!
            .AsObject();

        Assert.Equal(
            [
                "altM",
                "cogDegTrue",
                "day",
                "id",
                "lat",
                "lon",
                "rawRef",
                "sogMps",
                "source",
                "sourceGpsFixId",
                "sourceKind",
                "time",
                "type",
                "valid",
                "vesselId",
            ],
            node.Select(property => property.Key).Order(StringComparer.Ordinal)
        );
        Assert.Equal("gpsFix", node["type"]!.GetValue<string>());
        Assert.Equal("import", node["sourceKind"]!.GetValue<string>());
        Assert.Equal("2025-06-15", node["day"]!.GetValue<string>());
        Assert.Null(node["rawRef"]);
    }

    [Fact]
    public void ADocumentRoundTripsToTheSameGpsFixToTheMillisecond()
    {
        GpsFix gpsFix = MakeGpsFix(
            time: new DateTimeOffset(2025, 6, 15, 22, 8, 45, 123, TimeSpan.Zero)
        );

        GpsFix back = GpsFixDocument
            .FromJson(GpsFixDocument.From(gpsFix).ToJson())
            .ToGpsFix();

        Assert.Equal(gpsFix, back);
    }

    [Fact]
    public void AGpsFixWithNoOptionalMeasurementsRoundTripsWithNulls()
    {
        GpsFix gpsFix = new(
            Vessels.Sim,
            "sim-boat",
            GpsFixSourceKind.Push,
            "a:b",
            _time,
            0,
            0,
            Valid: false
        );

        GpsFix back = GpsFixDocument
            .FromJson(GpsFixDocument.From(gpsFix).ToJson())
            .ToGpsFix();

        Assert.Equal(gpsFix, back);
        Assert.Null(back.AltitudeM);
        Assert.False(back.Valid);
    }

    [Fact]
    public void TheEpochItselfIsValidAndEarlierIsNot()
    {
        GpsFix epoch = MakeGpsFix(time: DateTimeOffset.UnixEpoch);

        Assert.Null(epoch.Check());
        Assert.Equal("1970-01-01", epoch.Day);
        Assert.Equal(0L, GpsFixDocument.From(epoch).Time);
        Assert.NotNull(
            MakeGpsFix(time: DateTimeOffset.UnixEpoch.AddMilliseconds(-1))
                .Check()
        );
        Assert.Throws<ArgumentException>(() =>
            GpsFixDocument.From(
                MakeGpsFix(
                    time: new DateTimeOffset(
                        1969,
                        12,
                        31,
                        0,
                        0,
                        0,
                        TimeSpan.Zero
                    )
                )
            )
        );
    }

    [Fact]
    public void AGpsFixMoreThan15MinutesAheadOfTheClockIsInTheFuture()
    {
        DateTimeOffset now = new(2026, 12, 10, 12, 0, 0, TimeSpan.Zero);

        Assert.False(MakeGpsFix(time: now.AddMinutes(14)).IsInFuture(now));
        Assert.False(
            MakeGpsFix(time: now + GpsFix.MaxFutureSkew).IsInFuture(now)
        );
        Assert.True(
            MakeGpsFix(
                    time: now + GpsFix.MaxFutureSkew + TimeSpan.FromSeconds(1)
                )
                .IsInFuture(now)
        );
        Assert.Equal(TimeSpan.FromMinutes(15), GpsFix.MaxFutureSkew);
        Assert.False(MakeGpsFix(time: now.AddYears(-8)).IsInFuture(now));
    }

    [Theory]
    [InlineData(90, 0, true)]
    [InlineData(-90, 180, true)]
    [InlineData(90.0001, 0, false)]
    [InlineData(0, -180.0001, false)]
    [InlineData(double.NaN, 0, false)]
    [InlineData(0, double.PositiveInfinity, false)]
    public void CoordinatesMustBeFiniteAndInRange(
        double latitude,
        double longitude,
        bool valid
    )
    {
        GpsFix gpsFix = MakeGpsFix() with
        {
            Latitude = latitude,
            Longitude = longitude,
        };

        Assert.Equal(valid, gpsFix.Check() is null);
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
    public void BadIdPartsAndUnknownVesselsAreRefused(
        string vessel,
        string source,
        string gpsFixId
    )
    {
        Assert.NotNull(
            MakeGpsFix(gpsFixId, source: source, vessel: vessel).Check()
        );
    }

    [Fact]
    public void AnIdPartIsLimitedToOneHundredCharacters()
    {
        Assert.Null(
            MakeGpsFix(new string('1', GpsFix.MaxIdPartLength)).Check()
        );
        Assert.NotNull(
            MakeGpsFix(new string('1', GpsFix.MaxIdPartLength + 1)).Check()
        );
    }

    [Theory]
    [InlineData(-0.1, null, null)]
    [InlineData(null, -1.0, null)]
    [InlineData(null, 360.1, null)]
    [InlineData(null, null, double.NaN)]
    public void SpeedCourseAndAltitudeMustBeSensible(
        double? sog,
        double? cog,
        double? altitude
    )
    {
        GpsFix gpsFix = MakeGpsFix() with
        {
            SogMps = sog,
            CogDegTrue = cog,
            AltitudeM = altitude,
        };

        Assert.NotNull(gpsFix.Check());
    }
}
