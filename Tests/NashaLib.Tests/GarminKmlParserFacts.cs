/*
 * Module Name
 *
 *      GarminKmlParserFacts.cs
 *
 * Abstract
 *
 *      The Garmin KML parser (T4, T5): unit conversions, the ISO time over the 12-hour text, every skip reason counted,
 *      events counted by kind, and no device id or message text in what comes out. All input is synthetic.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using NashaLib.Domain;
using NashaLib.Domain.Tracking;
using NashaLib.Tracking.Garmin;

using Xunit;

using M = NashaLib.Tests.GarminKmlFixtures.Mark;

namespace NashaLib.Tests;

public class GarminKmlParserFacts
{
    private static async Task<Result<GarminKmlResult>> ParseAsync(string kml, FixSourceKind kind = FixSourceKind.Import)
    {
        await using var stream = new MemoryStream(Encoding.UTF8.GetBytes(kml));
        return await GarminKmlParser.ParseAsync(stream, new GarminKmlOptions(Vessels.Nasha, "inreach-1") { SourceKind = kind }, CancellationToken.None);
    }

    private static Task<Result<GarminKmlResult>> ParseMarksAsync(params M[] marks) =>
        ParseAsync(GarminKmlFixtures.Kml(marks.Select(GarminKmlFixtures.Placemark)));

    private static int Skipped(GarminKmlResult result, GarminSkipReason reason) => result.Skipped.TryGetValue(reason, out var count) ? count : 0;

    [Fact]
    public async Task AFixKeepsItsIdentityAndConvertsEveryUnitToSi()
    {
        var parsed = (await ParseMarksAsync(new M { Velocity = "36.0 km/h", Course = "123.40 ° True", Elevation = "51.08 m from MSL" })).Value;

        var fix = Assert.Single(parsed.Fixes);
        Assert.Equal(("nasha", "inreach-1", FixSourceKind.Import, "1001"), (fix.VesselId, fix.Source, fix.SourceKind, fix.SourceFixId));
        Assert.Equal(new DateTimeOffset(2025, 6, 15, 22, 8, 45, TimeSpan.Zero), fix.Time);
        Assert.Equal(-41.234567, fix.Latitude);
        Assert.Equal(83.765432, fix.Longitude);
        Assert.Equal(10.0, fix.SogMps!.Value, precision: 9);
        Assert.Equal(123.4, fix.CogDegTrue);
        Assert.Equal(51.08, fix.AltitudeM);
        Assert.True(fix.Valid);
    }

    [Theory]
    [InlineData("0.0 km/h", 0.0)]
    [InlineData("1.8 km/h", 0.5)]
    [InlineData("18 km/h", 5.0)]
    [InlineData("7.2km/h", 2.0)]
    public async Task SpeedIsKilometresPerHourConvertedToMetresPerSecond(string text, double expected)
    {
        var fix = Assert.Single((await ParseMarksAsync(new M { Velocity = text })).Value.Fixes);

        Assert.Equal(expected, fix.SogMps!.Value, precision: 9);
    }

    [Theory]
    [InlineData("0.00 ° True", 0.0)]
    [InlineData("359.99 ° True", 359.99)]
    [InlineData("360.00 ° True", 360.0)]
    public async Task CourseIsDegreesTrue(string text, double expected)
    {
        var fix = Assert.Single((await ParseMarksAsync(new M { Course = text })).Value.Fixes);

        Assert.Equal(expected, fix.CogDegTrue);
    }

    [Theory]
    [InlineData("-12.5 m from MSL", -12.5)]
    [InlineData("0 m from MSL", 0.0)]
    [InlineData("100 m", 100.0)]
    public async Task ElevationIsMetres(string text, double expected)
    {
        var fix = Assert.Single((await ParseMarksAsync(new M { Elevation = text })).Value.Fixes);

        Assert.Equal(expected, fix.AltitudeM);
    }

    [Fact]
    public async Task EmptyOrMissingMeasurementsAreNullNotAnError()
    {
        var parsed = (await ParseMarksAsync(new M { Velocity = "", Course = null, Elevation = "  " })).Value;

        var fix = Assert.Single(parsed.Fixes);
        Assert.Null(fix.SogMps);
        Assert.Null(fix.CogDegTrue);
        Assert.Null(fix.AltitudeM);
        Assert.Equal(0, parsed.SkippedTotal);
    }

    [Fact]
    public async Task TheIsoTimeIsUsedAndTheTwelveHourTextIsIgnored()
    {
        var fix = Assert.Single((await ParseMarksAsync(new M { When = "2025-12-31T23:59:59Z", TimeUtcText = "1/1/2000 12:00:00 AM" })).Value.Fixes);

        Assert.Equal(new DateTimeOffset(2025, 12, 31, 23, 59, 59, TimeSpan.Zero), fix.Time);
        Assert.Equal(TimeSpan.Zero, fix.Time.Offset);
    }

    [Fact]
    public async Task AFractionalSecondIsKept()
    {
        var fix = Assert.Single((await ParseMarksAsync(new M { When = "2025-06-15T22:08:45.250Z" })).Value.Fixes);

        Assert.Equal(250, fix.Time.Millisecond);
    }

    [Theory]
    [InlineData("False")]
    [InlineData("")]
    [InlineData("maybe")]
    public async Task AFixThatIsNotValidIsSkippedAndCounted(string valid)
    {
        var parsed = (await ParseMarksAsync(new M { ValidFix = valid }, new M { Id = "1002" })).Value;

        Assert.Equal("1002", Assert.Single(parsed.Fixes).SourceFixId);
        Assert.Equal(1, Skipped(parsed, GarminSkipReason.InvalidGpsFix));
        Assert.Equal(2, parsed.PlacemarksRead);
    }

    [Fact]
    public async Task ASkippedPlacemarkStillCountsAsAnEvent()
    {
        var parsed = (await ParseMarksAsync(new M { ValidFix = "False", Event = "Tracking turned on from device." })).Value;

        Assert.Empty(parsed.Fixes);
        Assert.Equal(GarminEventKind.TrackingTurnedOn, Assert.Single(parsed.Events).Kind);
    }

    [Fact]
    public async Task APlacemarkWithoutATimestampIsSkippedAndCounted()
    {
        var parsed = (await ParseMarksAsync(new M { When = null })).Value;

        Assert.Empty(parsed.Fixes);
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
        var parsed = (await ParseMarksAsync(new M { When = when })).Value;

        Assert.Empty(parsed.Fixes);
        Assert.Equal(1, Skipped(parsed, GarminSkipReason.BadTimestamp));
    }

    [Fact]
    public async Task TheTrailingTrackLineIsSkippedAndCountedAsATrackLine()
    {
        var kml = GarminKmlFixtures.Kml([GarminKmlFixtures.Placemark(new M()), GarminKmlFixtures.TrackLine]);

        var parsed = (await ParseAsync(kml)).Value;

        Assert.Single(parsed.Fixes);
        Assert.Equal(1, Skipped(parsed, GarminSkipReason.TrackLine));
        Assert.Equal(0, Skipped(parsed, GarminSkipReason.NoTimestamp));
        Assert.Equal(2, parsed.PlacemarksRead);
    }

    [Theory]
    [InlineData("83.7,-90.0001,0")]
    [InlineData("83.7,90.5,0")]
    [InlineData("180.0001,-41.2,0")]
    [InlineData("-181,-41.2,0")]
    public async Task CoordinatesOutOfRangeAreSkippedAndCounted(string coordinates)
    {
        var parsed = (await ParseMarksAsync(new M { Coordinates = coordinates })).Value;

        Assert.Empty(parsed.Fixes);
        Assert.Equal(1, Skipped(parsed, GarminSkipReason.CoordinatesOutOfRange));
    }

    [Theory]
    [InlineData("")]
    [InlineData("83.7")]
    [InlineData("abc,def,0")]
    [InlineData("NaN,-41.2,0")]
    [InlineData("83.7,Infinity,0")]
    public async Task CoordinatesThatAreNotFiniteNumbersAreSkippedAndCounted(string coordinates)
    {
        var parsed = (await ParseMarksAsync(new M { Coordinates = coordinates })).Value;

        Assert.Empty(parsed.Fixes);
        Assert.Equal(1, Skipped(parsed, GarminSkipReason.BadCoordinates));
    }

    [Fact]
    public async Task CoordinatesOnTheEdgesAreKept()
    {
        var parsed = (await ParseMarksAsync(
            new M { Id = "1", Coordinates = "180,90,0" }, new M { Id = "2", Coordinates = "-180,-90,0" })).Value;

        Assert.Equal(2, parsed.Fixes.Count);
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
    public async Task MalformedNumbersSkipTheFixAndAreCounted(string? velocity, string? course, string? elevation)
    {
        var parsed = (await ParseMarksAsync(new M { Velocity = velocity ?? "1 km/h", Course = course ?? "1 ° True", Elevation = elevation ?? "1 m" })).Value;

        Assert.Empty(parsed.Fixes);
        Assert.Equal(1, Skipped(parsed, GarminSkipReason.BadNumber));
    }

    [Fact]
    public async Task APlacemarkWithoutAnIdAndARepeatedIdAreSkippedAndCounted()
    {
        var parsed = (await ParseMarksAsync(new M { Id = null }, new M { Id = "7" }, new M { Id = "7", When = "2025-06-15T23:00:00Z" })).Value;

        Assert.Equal("7", Assert.Single(parsed.Fixes).SourceFixId);
        Assert.Equal(1, Skipped(parsed, GarminSkipReason.MissingId));
        Assert.Equal(1, Skipped(parsed, GarminSkipReason.DuplicateInFile));
    }

    [Fact]
    public async Task EveryPlacemarkIsAFixOrCountedUnderAReason()
    {
        var kml = GarminKmlFixtures.Kml(new[]
        {
            GarminKmlFixtures.Placemark(new M { Id = "1" }),
            GarminKmlFixtures.Placemark(new M { Id = "2", ValidFix = "False" }),
            GarminKmlFixtures.Placemark(new M { Id = "3", When = null }),
            GarminKmlFixtures.Placemark(new M { Id = "4", Coordinates = "x,y" }),
            GarminKmlFixtures.Placemark(new M { Id = "5", Velocity = "?" }),
            GarminKmlFixtures.TrackLine,
        });

        var parsed = (await ParseAsync(kml)).Value;

        Assert.Equal(6, parsed.PlacemarksRead);
        Assert.Equal(parsed.PlacemarksRead, parsed.Fixes.Count + parsed.SkippedTotal);
    }

    [Fact]
    public async Task EventsAreCountedByKind()
    {
        var events = new[]
        {
            "Tracking message received.", "Tracking message received.", "Tracking interval received.", "Tracking turned on from device.",
            "Tracking turned off from device.", "Location received.", "Quick Text to MapShare received", "Something new",
        };
        var marks = events.Select((text, markIdx) => new M { Id = markIdx.ToString(), Event = text }).ToArray();

        var parsed = (await ParseMarksAsync(marks)).Value;

        var byKind = parsed.Events.GroupBy(sourceEvent => sourceEvent.Kind).ToDictionary(group => group.Key, group => group.Count());
        Assert.Equal(2, byKind[GarminEventKind.TrackingMessage]);
        Assert.Equal(1, byKind[GarminEventKind.TrackingInterval]);
        Assert.Equal(1, byKind[GarminEventKind.TrackingTurnedOn]);
        Assert.Equal(1, byKind[GarminEventKind.TrackingTurnedOff]);
        Assert.Equal(1, byKind[GarminEventKind.LocationReceived]);
        Assert.Equal(1, byKind[GarminEventKind.QuickText]);
        Assert.Equal(1, byKind[GarminEventKind.Other]);
        Assert.Equal(new DateTimeOffset(2025, 6, 15, 22, 8, 45, TimeSpan.Zero), parsed.Events[0].Time);
    }

    [Fact]
    public async Task TheDeviceIdAndMessageTextNeverReachTheResult()
    {
        var parsed = (await ParseMarksAsync(new M(), new M { Id = "2", ValidFix = "False" })).Value;

        var everything = JsonSerializer.Serialize(parsed, new JsonSerializerOptions { IncludeFields = true });

        Assert.DoesNotContain(GarminKmlFixtures.FakeImei, everything, StringComparison.Ordinal);
        Assert.DoesNotContain(GarminKmlFixtures.FakeText, everything, StringComparison.Ordinal);
        Assert.DoesNotContain("Synthetic Name", everything, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ThePushAndPullKindsAreCarriedThrough()
    {
        var kml = GarminKmlFixtures.Kml([GarminKmlFixtures.Placemark(new M())]);

        var fix = Assert.Single((await ParseAsync(kml, FixSourceKind.Pull)).Value.Fixes);

        Assert.Equal(FixSourceKind.Pull, fix.SourceKind);
    }

    [Fact]
    public async Task AFileWithoutTheKmlNamespaceStillParses()
    {
        var kml = GarminKmlFixtures.Kml([GarminKmlFixtures.Placemark(new M())], namespaced: false);

        Assert.Single((await ParseAsync(kml)).Value.Fixes);
    }

    [Theory]
    [InlineData("this is not xml")]
    [InlineData("<kml><Document><Placemark></Document></kml>")]
    [InlineData("<?xml version=\"1.0\"?><!DOCTYPE kml [<!ENTITY x \"y\">]><kml/>")]
    [InlineData("<html><body/></html>")]
    [InlineData("")]
    public async Task AFileThatIsNotKmlIsRefusedWithoutQuotingIt(string text)
    {
        var result = await ParseAsync(text);

        Assert.True(result.IsFailure);
        Assert.Equal(ErrorKind.Validation, result.Error.Kind);
        Assert.DoesNotContain("this is not xml", result.Error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ACancelledParseStops()
    {
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();
        await using var stream = new MemoryStream(Encoding.UTF8.GetBytes(GarminKmlFixtures.Kml([GarminKmlFixtures.Placemark(new M())])));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => GarminKmlParser.ParseAsync(stream, new GarminKmlOptions(Vessels.Nasha, "inreach-1"), cancellation.Token));
    }
}
