/*
 * Module Name
 *
 *      ReprocessWithAnotherZoneFacts.cs
 *
 * Abstract
 *
 *      Tests: reprocess with another zone.
 *
 * Author
 *
 *      Navin Pai
 *
 */
// A reprocess may derive a Stay's zone differently from the stored one: what
// survives of the Owner's choices (open item #87). Positions are made up.
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NashaLib.Common;
using NashaLib.Tracking;
using Xunit;

namespace NashaLib.Tests;

public sealed class ReprocessWithAnotherZoneFacts
{
    private static CancellationToken None => CancellationToken.None;

    private static async Task<PassageLogRig> StoredUnderAsync(
        IPositionZones zones,
        IEnumerable<GpsFix> gpsFixes
    )
    {
        PassageLogRig rig = new(zones: zones);
        await rig.WriteAsync(gpsFixes);
        await rig.ProcessAsync();
        return rig;
    }

    [Fact]
    public async Task AReprocessThatKeepsTheStayKeepsItsHiddenFlagAndKindAndOnlyTheZoneIsDerivedAgain()
    {
        List<GpsFix> track = new SyntheticTrack()
            .Start()
            .Stay(840)
            .Sail(120)
            .Stay(1320)
            .GpsFixes;
        PassageLogRig rig = await StoredUnderAsync(
            FakeZones.Always("UTC"),
            track
        );
        Segment stay = (await rig.StoredAsync()).First(segment =>
            segment.Kind == SegmentKind.Stay
        );
        await rig.Inner.SetPublicVisibleAsync(
            Vessels.Nasha,
            stay.Id,
            false,
            None
        );
        await rig.Inner.SetStayKindAsync(
            Vessels.Nasha,
            stay.Id,
            StayKind.Mooring,
            None
        );
        rig.Upgrade(FakeZones.Always("Europe/Paris"));

        SegmentsRun run = await rig.ReprocessAsync();

        Segment after = (await rig.StoredAsync()).First(segment =>
            segment.Id == stay.Id
        );
        Assert.Equal(
            (false, StayKind.Mooring, ValueSource.Owner, "Europe/Paris"),
            (
                after.PublicVisible,
                after.StayKind,
                after.StayKindSource,
                after.StartTimeZone
            )
        );
        Assert.Equal(
            (1, 1, 0, 0),
            (
                run.HiddenStaysKept,
                run.StayKindsKept,
                run.HiddenStaysLost,
                run.StayKindsLost
            )
        );
    }

    [Fact]
    public async Task AReprocessInAZoneThatEndsTheStayReportsTheLossAndWillNotApplyWithoutConfirmation()
    {
        List<GpsFix> track = new SyntheticTrack().Start().Stay(840).GpsFixes;
        PassageLogRig rig = await StoredUnderAsync(
            FakeZones.Always("UTC"),
            track
        );
        Segment stay = Assert.Single(await rig.StoredAsync());
        await rig.Inner.SetStayKindAsync(
            Vessels.Nasha,
            stay.Id,
            StayKind.Anchor,
            None
        );

        // At UTC+14 the local midnight is outside the stop, so the Stay is gone
        // and its kind has nothing to carry to.
        rig.Upgrade(FakeZones.Always("Pacific/Kiritimati"));
        SegmentsRun dry = (
            await rig.Processor.RunAsync(
                new SegmentRunRequest(Vessels.Nasha) { Reprocess = true },
                None
            )
        ).Value;
        Result<SegmentsRun> refused = await rig.Processor.RunAsync(
            new SegmentRunRequest(Vessels.Nasha)
            {
                Apply = true,
                Reprocess = true,
            },
            None
        );

        Assert.Equal(1, dry.StayKindsLost);
        Assert.Equal(ErrorKind.Validation, refused.Error!.Kind);
        Assert.Equal(stay.Id, Assert.Single(await rig.StoredAsync()).Id);
    }

    [Fact]
    public async Task AReprocessThatMovesTheStaysStartCarriesTheHiddenFlagAndKindByOverlap()
    {
        // The boat drifts slowly, so a stop is a run of overlapping candidates;
        // a zone an hour east picks the candidate that spans its midnight an
        // hour earlier.
        List<GpsFix> track = new SyntheticTrack()
            .Start()
            .Sail(960, knots: 0.1)
            .GpsFixes;
        PassageLogRig rig = await StoredUnderAsync(
            FakeZones.Always("UTC"),
            track
        );
        List<Segment> before =
        [
            .. (await rig.StoredAsync()).Where(segment =>
                segment.Kind == SegmentKind.Stay
            ),
        ];
        Assert.NotEmpty(before);
        foreach (Segment stay in before)
        {
            await rig.Inner.SetPublicVisibleAsync(
                Vessels.Nasha,
                stay.Id,
                false,
                None
            );
            await rig.Inner.SetStayKindAsync(
                Vessels.Nasha,
                stay.Id,
                StayKind.Anchor,
                None
            );
        }

        rig.Upgrade(FakeZones.Always("Europe/Paris"));
        await rig.ReprocessAsync();

        List<Segment> after =
        [
            .. (await rig.StoredAsync()).Where(segment =>
                segment.Kind == SegmentKind.Stay
            ),
        ];
        Assert.NotEmpty(after);
        Assert.NotEqual(
            before.Select(segment => segment.Id),
            after.Select(segment => segment.Id)
        );
        Assert.All(after, stay =>
            Assert.Equal(
                (false, StayKind.Anchor, ValueSource.Owner),
                (stay.PublicVisible, stay.StayKind, stay.StayKindSource)
            )
        );
    }
}
