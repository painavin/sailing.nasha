/*
 * Module Name
 *
 *      SplitterLegFingerprintFacts.cs
 *
 * Abstract
 *
 *      A Leg out of the splitter is byte for byte what it was before a Stay lost its speeds (open item #75): the Legs of a made-up
 *      track are hashed with SHA-256 (the splitter version aside, which changed on purpose). The expected hash was recorded first.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using NashaLib.Common;
using NashaLib.Tracking;
using Xunit;

namespace NashaLib.Tests;

public sealed class SplitterLegFingerprintFacts
{
    private static string LegFingerprint(LegStaySplit split)
    {
        // The zones came later (open item #87); the fingerprint is of what a Leg was before them.
        string json = JsonSerializer.Serialize(split.Segments.Where(segment => segment.Kind == SegmentKind.Leg).Select(segment => segment with { SplitterVersion = string.Empty, StartTimeZone = null, EndTimeZone = null, StartCountry = null, EndCountry = null, Checkpoint = null }).ToList())
            .Replace(",\"StartTimeZone\":null,\"EndTimeZone\":null,\"StartCountry\":null,\"EndCountry\":null,\"Checkpoint\":null", string.Empty, StringComparison.Ordinal);
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(json)));
    }

    [Fact]
    public void TheLegsOfTheMadeUpTrackAreWhatTheyWereBeforeAStayLostItsSpeeds()
    {
        SyntheticTrack track = new SyntheticTrack().Start().Stay(840).Sail(120).Stay(1320).Sail(200).Stay(900);

        LegStaySplit split = new LegStaySplitter(FakeZones.Always("UTC")).Split(Vessels.Nasha, track.GpsFixes, new SplitRules(new SegmentOptions(), "UTC"));

        Assert.Equal(2, split.Legs);
        Assert.Equal("00BE9EFB03B72CEDE925EEC1EA0A52D7AF08EEDE8153830557F6ABCF124EAB41", LegFingerprint(split));
    }

    [Fact]
    public void AStayHasNoSpeedsAndNoCourseAndALegKeepsItsSpeeds()
    {
        SyntheticTrack track = new SyntheticTrack().Start().Stay(840).Sail(120).Stay(1320);

        LegStaySplit split = new LegStaySplitter(FakeZones.Always("UTC")).Split(Vessels.Nasha, track.GpsFixes, new SplitRules(new SegmentOptions(), "UTC"));

        Assert.Equal(2, split.Stays);
        Assert.All(split.Segments.Where(segment => segment.Kind == SegmentKind.Stay), stay => Assert.Equal((null, null, null), (stay.AvgSogMps, stay.MaxSogMps, stay.AvgCourseDegTrue)));
        Segment leg = Assert.Single(split.Segments, segment => segment.Kind == SegmentKind.Leg);
        Assert.True(leg.AvgSogMps > 0 && leg.MaxSogMps > 0);
    }

    [Fact]
    public void TheSplitterRulesVersionChangedSoOneRebuildCoversTheSpeedsAndTheKind()
    {
        Assert.Equal("4", LegStaySplitter.RulesVersion);
        Assert.Contains($";stay-kind={StayKindDetector.Version}", new SplitRules(new SegmentOptions(), "UTC").SplitterVersion, StringComparison.Ordinal);
    }
}
