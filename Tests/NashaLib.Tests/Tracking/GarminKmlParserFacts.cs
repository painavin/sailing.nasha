/*
 * Module Name
 *
 *      GarminKmlParserFacts.cs
 *
 * Reference
 *
 *      docs/architecture/tracking/position-data.md section 1
 *      docs/architecture/tracking/position-data.md section 9
 *
 * Abstract
 *
 *      The Garmin KML parser: unit conversions, the ISO time over the 12-hour
 *      text, every skip reason counted, events counted by kind, and no device
 *      id or message text in what comes out. All input is synthetic.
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
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using NashaLib.Common;
using NashaLib.Tracking;
using NashaLib.Tracking.Sources.Garmin;
using Xunit;
using M = NashaLib.Tests.GarminKmlFixtures.Mark;

namespace NashaLib.Tests;

public class GarminKmlParserFacts
{
    private static async Task<Result<GarminKmlResult>> ParseAsync(
        string kml,
        GpsFixSourceKind kind = GpsFixSourceKind.Import
    )
    {
        await using MemoryStream stream = new(Encoding.UTF8.GetBytes(kml));
        return await GarminKmlParser.ParseAsync(
            stream,
            new GarminKmlOptions(Vessels.Nasha, "inreach-1")
            {
                SourceKind = kind,
            },
            CancellationToken.None
        );
    }

    private static Task<Result<GarminKmlResult>> ParseMarksAsync(
        params M[] marks
    ) =>
        ParseAsync(
            GarminKmlFixtures.Kml(marks.Select(GarminKmlFixtures.Placemark))
        );

    private static int Skipped(
        GarminKmlResult result,
        GarminSkipReason reason
    ) => result.Skipped.TryGetValue(reason, out int count) ? count : 0;

    [Fact]
    public async Task AGpsFixKeepsItsIdentityAndConvertsEveryUnitToSi()
    {
        GarminKmlResult parsed = (
            await ParseMarksAsync(
                new M
                {
                    Velocity = "36.0 km/h",
                    Course = "123.40 ° True",
                    Elevation = "51.08 m from MSL",
                }
            )
        ).Value;

        GpsFix gpsFix = Assert.Single(parsed.GpsFixes);
        Assert.Equal(
            ("nasha", "inreach-1", GpsFixSourceKind.Import, "1001"),
            (
                gpsFix.VesselId,
                gpsFix.Source,
                gpsFix.SourceKind,
                gpsFix.SourceGpsFixId
            )
        );
        Assert.Equal(
            new DateTimeOffset(2025, 6, 15, 22, 8, 45, TimeSpan.Zero),
            gpsFix.Time
        );
        Assert.Equal(-41.234567, gpsFix.Latitude);
        Assert.Equal(83.765432, gpsFix.Longitude);
        Assert.Equal(10.0, gpsFix.SogMps!.Value, precision: 9);
        Assert.Equal(123.4, gpsFix.CogDegTrue);
        Assert.Equal(51.08, gpsFix.AltitudeM);
        Assert.True(gpsFix.Valid);
    }

    [Theory]
    [InlineData("0.0 km/h", 0.0)]
    [InlineData("1.8 km/h", 0.5)]
    [InlineData("18 km/h", 5.0)]
    [InlineData("7.2km/h", 2.0)]
    public async Task SpeedIsKilometresPerHourConvertedToMetresPerSecond(
        string text,
        double expected
    )
    {
        GpsFix gpsFix = Assert.Single(
            (await ParseMarksAsync(new M { Velocity = text })).Value.GpsFixes
        );

        Assert.Equal(expected, gpsFix.SogMps!.Value, precision: 9);
    }

    [Theory]
    [InlineData("0.00 ° True", 0.0)]
    [InlineData("359.99 ° True", 359.99)]
    [InlineData("360.00 ° True", 360.0)]
    public async Task CourseIsDegreesTrue(string text, double expected)
    {
        GpsFix gpsFix = Assert.Single(
            (await ParseMarksAsync(new M { Course = text })).Value.GpsFixes
        );

        Assert.Equal(expected, gpsFix.CogDegTrue);
    }

    [Theory]
    [InlineData("-12.5 m from MSL", -12.5)]
    [InlineData("0 m from MSL", 0.0)]
    [InlineData("100 m", 100.0)]
    public async Task ElevationIsMetres(string text, double expected)
    {
        GpsFix gpsFix = Assert.Single(
            (await ParseMarksAsync(new M { Elevation = text })).Value.GpsFixes
        );

        Assert.Equal(expected, gpsFix.AltitudeM);
    }

    [Fact]
    public async Task EmptyOrMissingMeasurementsAreNullNotAnError()
    {
        GarminKmlResult parsed = (
            await ParseMarksAsync(
                new M
                {
                    Velocity = "",
                    Course = null,
                    Elevation = "  ",
                }
            )
        ).Value;

        GpsFix gpsFix = Assert.Single(parsed.GpsFixes);
        Assert.Null(gpsFix.SogMps);
        Assert.Null(gpsFix.CogDegTrue);
        Assert.Null(gpsFix.AltitudeM);
        Assert.Equal(0, parsed.SkippedTotal);
    }

    [Fact]
    public async Task TheIsoTimeIsUsedAndTheTwelveHourTextIsIgnored()
    {
        GpsFix gpsFix = Assert.Single(
            (
                await ParseMarksAsync(
                    new M
                    {
                        When = "2025-12-31T23:59:59Z",
                        TimeUtcText = "1/1/2000 12:00:00 AM",
                    }
                )
            )
                .Value
                .GpsFixes
        );

        Assert.Equal(
            new DateTimeOffset(2025, 12, 31, 23, 59, 59, TimeSpan.Zero),
            gpsFix.Time
        );
        Assert.Equal(TimeSpan.Zero, gpsFix.Time.Offset);
    }

    [Fact]
    public async Task AFractionalSecondIsKept()
    {
        GpsFix gpsFix = Assert.Single(
            (await ParseMarksAsync(new M { When = "2025-06-15T22:08:45.250Z" }))
                .Value
                .GpsFixes
        );

        Assert.Equal(250, gpsFix.Time.Millisecond);
    }

    [Theory]
    [InlineData("False")]
    [InlineData("")]
    [InlineData("maybe")]
    public async Task AGpsFixThatIsNotValidIsSkippedAndCounted(string valid)
    {
        GarminKmlResult parsed = (
            await ParseMarksAsync(
                new M { ValidGpsFix = valid },
                new M { Id = "1002" }
            )
        ).Value;

        Assert.Equal("1002", Assert.Single(parsed.GpsFixes).SourceGpsFixId);
        Assert.Equal(1, Skipped(parsed, GarminSkipReason.InvalidGpsFix));
        Assert.Equal(2, parsed.PlacemarksRead);
    }

    [Fact]
    public async Task ASkippedPlacemarkStillCountsAsAnEvent()
    {
        GarminKmlResult parsed = (
            await ParseMarksAsync(
                new M
                {
                    ValidGpsFix = "False",
                    Event = "Tracking turned on from device.",
                }
            )
        ).Value;

        Assert.Empty(parsed.GpsFixes);
        Assert.Equal(
            GarminEventKind.TrackingTurnedOn,
            Assert.Single(parsed.Events).Kind
        );
    }

    [Fact]
    public async Task APlacemarkWithoutATimestampIsSkippedAndCounted()
    {
        GarminKmlResult parsed = (
            await ParseMarksAsync(new M { When = null })
        ).Value;

        Assert.Empty(parsed.GpsFixes);
        Assert.Equal(1, Skipped(parsed, GarminSkipReason.NoTimestamp));
        Assert.Empty(parsed.Events);
    }

    [Theory]
    [InlineData("11/17/2018 12:52:15 AM")]
    [InlineData("2025-06-15 22:08:45")]
    [InlineData("2025-06-15T22:08:45+02:00")]
    [InlineData("yesterday")]
    public async Task ATimestampThatIsNotUtcIsoIsSkippedAndCounted(string when)
    {
        GarminKmlResult parsed = (
            await ParseMarksAsync(new M { When = when })
        ).Value;

        Assert.Empty(parsed.GpsFixes);
        Assert.Equal(1, Skipped(parsed, GarminSkipReason.BadTimestamp));
    }

    [Fact]
    public async Task TheTrailingTrackLineIsSkippedAndCountedAsATrackLine()
    {
        string kml = GarminKmlFixtures.Kml([
            GarminKmlFixtures.Placemark(new M()),
            GarminKmlFixtures.TrackLine,
        ]);

        GarminKmlResult parsed = (await ParseAsync(kml)).Value;

        Assert.Single(parsed.GpsFixes);
        Assert.Equal(1, Skipped(parsed, GarminSkipReason.TrackLine));
        Assert.Equal(0, Skipped(parsed, GarminSkipReason.NoTimestamp));
        Assert.Equal(2, parsed.PlacemarksRead);
    }

    [Theory]
    [InlineData("83.7,-90.0001,0")]
    [InlineData("83.7,90.5,0")]
    [InlineData("180.0001,-41.2,0")]
    [InlineData("-181,-41.2,0")]
    public async Task CoordinatesOutOfRangeAreSkippedAndCounted(
        string coordinates
    )
    {
        GarminKmlResult parsed = (
            await ParseMarksAsync(new M { Coordinates = coordinates })
        ).Value;

        Assert.Empty(parsed.GpsFixes);
        Assert.Equal(
            1,
            Skipped(parsed, GarminSkipReason.CoordinatesOutOfRange)
        );
    }

    [Theory]
    [InlineData("")]
    [InlineData("83.7")]
    [InlineData("abc,def,0")]
    [InlineData("NaN,-41.2,0")]
    [InlineData("83.7,Infinity,0")]
    public async Task CoordinatesThatAreNotFiniteNumbersAreSkippedAndCounted(
        string coordinates
    )
    {
        GarminKmlResult parsed = (
            await ParseMarksAsync(new M { Coordinates = coordinates })
        ).Value;

        Assert.Empty(parsed.GpsFixes);
        Assert.Equal(1, Skipped(parsed, GarminSkipReason.BadCoordinates));
    }

    [Fact]
    public async Task CoordinatesOnTheEdgesAreKept()
    {
        GarminKmlResult parsed = (
            await ParseMarksAsync(
                new M { Id = "1", Coordinates = "180,90,0" },
                new M { Id = "2", Coordinates = "-180,-90,0" }
            )
        ).Value;

        Assert.Equal(2, parsed.GpsFixes.Count);
    }

    [Theory]
    [InlineData("fast", null, null)]
    [InlineData("5 mph", null, null)]
    [InlineData("-1.0 km/h", null, null)]
    [InlineData("1,5 km/h", null, null)]
    [InlineData(null, "400.00 ° True", null)]
    [InlineData(null, "-1 ° True", null)]
    [InlineData(null, "90 degrees", null)]
    [InlineData(null, null, "high")]
    [InlineData(null, null, "51 ft from MSL")]
    public async Task MalformedNumbersSkipTheGpsFixAndAreCounted(
        string? velocity,
        string? course,
        string? elevation
    )
    {
        GarminKmlResult parsed = (
            await ParseMarksAsync(
                new M
                {
                    Velocity = velocity ?? "1 km/h",
                    Course = course ?? "1 ° True",
                    Elevation = elevation ?? "1 m",
                }
            )
        ).Value;

        Assert.Empty(parsed.GpsFixes);
        Assert.Equal(1, Skipped(parsed, GarminSkipReason.BadNumber));
    }

    [Fact]
    public async Task APlacemarkWithoutAnIdAndARepeatedIdAreSkippedAndCounted()
    {
        GarminKmlResult parsed = (
            await ParseMarksAsync(
                new M { Id = null },
                new M { Id = "7" },
                new M { Id = "7", When = "2025-06-15T23:00:00Z" }
            )
        ).Value;

        Assert.Equal("7", Assert.Single(parsed.GpsFixes).SourceGpsFixId);
        Assert.Equal(1, Skipped(parsed, GarminSkipReason.MissingId));
        Assert.Equal(1, Skipped(parsed, GarminSkipReason.DuplicateInFile));
    }

    [Fact]
    public async Task EveryPlacemarkIsAGpsFixOrCountedUnderAReason()
    {
        string kml = GarminKmlFixtures.Kml(
            new[]
            {
                GarminKmlFixtures.Placemark(new M { Id = "1" }),
                GarminKmlFixtures.Placemark(
                    new M { Id = "2", ValidGpsFix = "False" }
                ),
                GarminKmlFixtures.Placemark(new M { Id = "3", When = null }),
                GarminKmlFixtures.Placemark(
                    new M { Id = "4", Coordinates = "x,y" }
                ),
                GarminKmlFixtures.Placemark(new M { Id = "5", Velocity = "?" }),
                GarminKmlFixtures.TrackLine,
            }
        );

        GarminKmlResult parsed = (await ParseAsync(kml)).Value;

        Assert.Equal(6, parsed.PlacemarksRead);
        Assert.Equal(
            parsed.PlacemarksRead,
            parsed.GpsFixes.Count + parsed.SkippedTotal
        );
    }

    [Fact]
    public async Task EventsAreCountedByKind()
    {
        string[] events = new[]
        {
            "Tracking message received.",
            "Tracking message received.",
            "Tracking interval received.",
            "Tracking turned on from device.",
            "Tracking turned off from device.",
            "Location received.",
            "Quick Text to MapShare received",
            "Something new",
        };
        M[] marks = events
            .Select(
                (text, markIdx) =>
                    new M { Id = markIdx.ToString(), Event = text }
            )
            .ToArray();

        GarminKmlResult parsed = (await ParseMarksAsync(marks)).Value;

        Dictionary<GarminEventKind, int> byKind = parsed
            .Events.GroupBy(sourceEvent => sourceEvent.Kind)
            .ToDictionary(group => group.Key, group => group.Count());
        Assert.Equal(2, byKind[GarminEventKind.TrackingMessage]);
        Assert.Equal(1, byKind[GarminEventKind.TrackingInterval]);
        Assert.Equal(1, byKind[GarminEventKind.TrackingTurnedOn]);
        Assert.Equal(1, byKind[GarminEventKind.TrackingTurnedOff]);
        Assert.Equal(1, byKind[GarminEventKind.LocationReceived]);
        Assert.Equal(1, byKind[GarminEventKind.QuickText]);
        Assert.Equal(1, byKind[GarminEventKind.Other]);
        Assert.Equal(
            new DateTimeOffset(2025, 6, 15, 22, 8, 45, TimeSpan.Zero),
            parsed.Events[0].Time
        );
    }

    [Fact]
    public async Task TheDeviceIdAndMessageTextNeverReachTheResult()
    {
        GarminKmlResult parsed = (
            await ParseMarksAsync(
                new M(),
                new M { Id = "2", ValidGpsFix = "False" }
            )
        ).Value;

        string everything = JsonSerializer.Serialize(
            parsed,
            new JsonSerializerOptions { IncludeFields = true }
        );

        Assert.DoesNotContain(
            GarminKmlFixtures.FakeImei,
            everything,
            StringComparison.Ordinal
        );
        Assert.DoesNotContain(
            GarminKmlFixtures.FakeText,
            everything,
            StringComparison.Ordinal
        );
        Assert.DoesNotContain(
            "Synthetic Name",
            everything,
            StringComparison.Ordinal
        );
    }

    [Fact]
    public async Task ThePushAndPullKindsAreCarriedThrough()
    {
        string kml = GarminKmlFixtures.Kml([
            GarminKmlFixtures.Placemark(new M()),
        ]);

        GpsFix gpsFix = Assert.Single(
            (await ParseAsync(kml, GpsFixSourceKind.Pull)).Value.GpsFixes
        );

        Assert.Equal(GpsFixSourceKind.Pull, gpsFix.SourceKind);
    }

    [Fact]
    public async Task AFileWithoutTheKmlNamespaceStillParses()
    {
        string kml = GarminKmlFixtures.Kml(
            [GarminKmlFixtures.Placemark(new M())],
            namespaced: false
        );

        Assert.Single((await ParseAsync(kml)).Value.GpsFixes);
    }

    [Theory]
    [InlineData("this is not xml")]
    [InlineData("<kml><Document><Placemark></Document></kml>")]
    [InlineData(
        "<?xml version=\"1.0\"?><!DOCTYPE kml [<!ENTITY x \"y\">]><kml/>"
    )]
    [InlineData("<html><body/></html>")]
    [InlineData("")]
    public async Task AFileThatIsNotKmlIsRefusedWithoutQuotingIt(string text)
    {
        Result<GarminKmlResult> result = await ParseAsync(text);

        Assert.True(result.IsFailure);
        Assert.Equal(ErrorKind.Validation, result.Error.Kind);
        Assert.DoesNotContain(
            "this is not xml",
            result.Error.Message,
            StringComparison.Ordinal
        );
    }

    [Fact]
    public async Task ACancelledParseStops()
    {
        using CancellationTokenSource cancellation = new();
        await cancellation.CancelAsync();
        await using MemoryStream stream = new(
            Encoding.UTF8.GetBytes(
                GarminKmlFixtures.Kml([GarminKmlFixtures.Placemark(new M())])
            )
        );

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            GarminKmlParser.ParseAsync(
                stream,
                new GarminKmlOptions(Vessels.Nasha, "inreach-1"),
                cancellation.Token
            )
        );
    }
}
