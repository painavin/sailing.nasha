/*
 * Module Name
 *
 *      SegmentDiffFacts.cs
 *
 * Abstract
 *
 *      Tests: segment diff.
 *
 * Author
 *
 *      Navin Pai
 *
 */
// Facts about the segment diff the splitter analyzer shows: matched by kind and
// start, then by overlap; a growing open segment is no change when asked.
using System;
using System.Collections.Generic;
using System.Linq;
using NashaLib.Common;
using NashaLib.Tracking;
using NashaWeb.Local;
using Xunit;

namespace NashaLib.Tests;

public sealed class SegmentDiffFacts
{
    private static readonly DateTimeOffset _t0 = new(
        2030,
        1,
        1,
        0,
        0,
        0,
        TimeSpan.Zero
    );

    private static SpanRef Span(
        SegmentKind kind,
        int startHours,
        int endHours,
        bool open = false
    ) =>
        new(
            $"{kind}{startHours}",
            kind,
            _t0.AddHours(startHours),
            _t0.AddHours(endHours),
            open
        );

    [Fact]
    public void IdenticalListsHaveNoChanges()
    {
        List<SpanRef> list =
        [
            Span(SegmentKind.Stay, 0, 10),
            Span(SegmentKind.Leg, 10, 20),
        ];

        SegmentComparison comparison = SegmentDiff.Compare(list, list);

        Assert.Empty(comparison.Changes);
        Assert.Equal(2, comparison.Unchanged);
    }

    [Fact]
    public void AnEndThatMovedIsReportedWithBy()
    {
        SegmentComparison comparison = SegmentDiff.Compare(
            [Span(SegmentKind.Leg, 10, 20)],
            [Span(SegmentKind.Leg, 10, 22)]
        );

        SegmentChange change = Assert.Single(comparison.Changes);
        Assert.Equal(SegmentChangeKind.EndMoved, change.Change);
        Assert.Equal(7200, change.EndMovedSeconds);
        Assert.Equal(0, change.StartMovedSeconds);
    }

    [Fact]
    public void AStartThatMovedIsAMoveAndNotARemovalPlusAnAddition()
    {
        SegmentComparison comparison = SegmentDiff.Compare(
            [Span(SegmentKind.Leg, 10, 20)],
            [Span(SegmentKind.Leg, 9, 20)]
        );

        SegmentChange change = Assert.Single(comparison.Changes);
        Assert.Equal(SegmentChangeKind.StartMoved, change.Change);
        Assert.Equal(-3600, change.StartMovedSeconds);
    }

    [Fact]
    public void BothEndsMovedIsBothMoved()
    {
        SegmentComparison comparison = SegmentDiff.Compare(
            [Span(SegmentKind.Stay, 10, 20)],
            [Span(SegmentKind.Stay, 11, 19)]
        );

        Assert.Equal(
            SegmentChangeKind.BothMoved,
            Assert.Single(comparison.Changes).Change
        );
    }

    [Fact]
    public void ASegmentOnlyOnOneSideIsAddedOrRemoved()
    {
        SegmentComparison comparison = SegmentDiff.Compare(
            [Span(SegmentKind.Leg, 0, 5)],
            [Span(SegmentKind.Stay, 50, 60)]
        );

        Assert.Equal(
            [SegmentChangeKind.Removed, SegmentChangeKind.Added],
            comparison.Changes.Select(change => change.Change)
        );
    }

    [Fact]
    public void ADifferentKindOverTheSameTimeIsNotAMove()
    {
        SegmentComparison comparison = SegmentDiff.Compare(
            [Span(SegmentKind.Stay, 0, 10)],
            [Span(SegmentKind.Leg, 0, 10)]
        );

        Assert.Equal(
            [SegmentChangeKind.Removed, SegmentChangeKind.Added],
            comparison.Changes.Select(change => change.Change)
        );
    }

    [Fact]
    public void AnOpenSegmentThatOnlyGrewIsNoChangeWhenAskedAndAChangeOtherwise()
    {
        List<SpanRef> prefix = [Span(SegmentKind.Leg, 10, 12, open: true)];
        List<SpanRef> final = [Span(SegmentKind.Leg, 10, 20)];

        Assert.Empty(
            SegmentDiff.Compare(prefix, final, growingIsSame: true).Changes
        );
        Assert.Single(SegmentDiff.Compare(prefix, final).Changes);
    }

    [Fact]
    public void AnOpenSegmentThatEndsLaterThanTheFinalOneIsAChangeEvenWhenGrowingIsTheSame()
    {
        // A live run that kept a Stay open past where the final run ends it:
        // the departure limit.
        SegmentComparison comparison = SegmentDiff.Compare(
            [Span(SegmentKind.Stay, 0, 12, open: true)],
            [Span(SegmentKind.Stay, 0, 10)],
            growingIsSame: true
        );

        Assert.Equal(
            SegmentChangeKind.EndMoved,
            Assert.Single(comparison.Changes).Change
        );
    }

    [Fact]
    public void TwoMovedSegmentsOfTheSameKindPairWithTheirOwnNeighbours()
    {
        SegmentComparison comparison = SegmentDiff.Compare(
            [Span(SegmentKind.Leg, 0, 10), Span(SegmentKind.Leg, 20, 30)],
            [Span(SegmentKind.Leg, 1, 10), Span(SegmentKind.Leg, 21, 30)]
        );

        Assert.Equal(2, comparison.Changes.Count);
        Assert.All(comparison.Changes, change =>
            Assert.Equal(3600, change.StartMovedSeconds)
        );
    }

    [Fact]
    public void OverridesApplyToACopyAndAnOutOfRangeValueIsRefused()
    {
        SegmentOptions settings = new();
        ThresholdOverrides overrides = new()
        {
            MovingSpeedKn = 1.5,
            MinLegGpsFixes = 5,
        };

        Result<SegmentOptions> applied = overrides.ApplyTo(settings);

        Assert.True(applied.IsSuccess);
        Assert.Equal(1.5, applied.Value.MovingSpeedKn);
        Assert.Equal(5, applied.Value.MinLegGpsFixes);
        Assert.Equal(
            new SegmentOptions().MovingSpeedKn,
            settings.MovingSpeedKn
        );
        Assert.Equal(settings.StayDiameterM, applied.Value.StayDiameterM);
        Assert.Equal(["movingSpeedKn", "minLegGpsFixes"], overrides.Names());
        Assert.Equal(
            ErrorKind.Validation,
            new ThresholdOverrides
            {
                MovingSpeedKn = SegmentOptions.MaxMovingSpeedKn + 1,
            }
                .ApplyTo(settings)
                .Error?.Kind
        );
        Assert.Equal(
            ErrorKind.Validation,
            new ThresholdOverrides { GapHours = double.NaN }
                .ApplyTo(settings)
                .Error?.Kind
        );
    }
}
