// A seeded random gate: made-up tracks of 6 to 15 phases, processed in two steps, give what a Rebuild gives; late GPS fixes are left to the Rebuild. Positions are synthetic.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

using NashaLib.Tracking;

using Xunit;


namespace NashaLib.Tests;

internal static class RandomTracks
{
    public static List<GpsFix> Make(int seed)
    {
        Random random = new(seed);
        SyntheticTrack track = new SyntheticTrack(random.Next(2) == 0).Start();
        int phases = random.Next(6, 16);
        for (int phaseIdx = 0; phaseIdx < phases; phaseIdx++)
        {
            int step = random.Next(1, 46);
            switch (random.Next(6))
            {
                case 0:
                case 1:
                    track.Stay(random.Next(step * 3, 600), step, 5 + random.NextDouble() * 445, random.Next(2) == 0 ? 0 : null);
                    break;
                case 2:
                    track.Sail(random.Next(step * 3, 400), 0.2 + random.NextDouble() * 7.8, step, random.Next(2) == 0);
                    break;
                case 3:
                    // Speeds alternating around the 0.5 knot threshold.
                    for (int subIdx = 0; subIdx < random.Next(2, 5); subIdx++)
                    {
                        track.Sail(random.Next(step * 2, 120), subIdx % 2 == 0 ? 0.3 : 0.8, step, false);
                    }

                    break;
                case 4:
                    track.Silence(TimeSpan.FromHours(random.Next(1, 11)), new[] { 0, 100, 5000, 40000 }[random.Next(4)]);
                    track.Ping(TimeSpan.FromMinutes(step), 3, 0, 0);
                    break;
                default:
                    track.Ping(TimeSpan.FromMinutes(step), 5, 60_000, 0);
                    track.Ping(TimeSpan.FromMinutes(step), 0, 0, 0);
                    break;
            }
        }

        return track.GpsFixes;
    }
}

public sealed class RandomEquivalenceFacts
{
    private const int Seeds = 100;

    private static readonly Func<PassageLogRig, Task>[] _choices =
    [
        _ => Task.CompletedTask,
        async rig =>
        {
            await rig.HideLegAsync(0);
            await rig.KindOfStayAsync(0, StayKind.Anchor);
        },
        async rig =>
        {
            await rig.HideLegAsync(int.MaxValue);
            await rig.KindOfStayAsync(int.MaxValue, StayKind.Mooring);
        },
    ];

    [Fact]
    public async Task ARandomTrackCutAtTheTailGivesWhatARebuildGivesWhateverTheCutAndTheChunks()
    {
        for (int seed = 0; seed < Seeds; seed++)
        {
            List<GpsFix> all = RandomTracks.Make(seed);
            Random random = new(seed + 1000);
            int cut = random.Next(5, Math.Max(6, all.Count));
            TimeSpan? chunk = seed % 4 == 0 ? TimeSpan.FromHours(random.Next(2, 30)) : null;
            await IncrementalPassageLogFacts.AssertSameAsRebuildAsync([.. all.Take(cut)], [.. all.Skip(cut)], _choices[seed % 3], $"seed {seed}, cut {cut}", chunk);
        }
    }

    [Fact]
    public async Task LateGpsFixesOneToThreeInARowOrScatteredAreLeftToTheRebuildAndTheRebuildTakesThemIn()
    {
        for (int seed = 0; seed < Seeds / 2; seed++)
        {
            List<GpsFix> all = RandomTracks.Make(seed);
            Random random = new(seed + 5000);
            int first = random.Next(2, Math.Max(3, all.Count - 8));
            List<GpsFix> late = seed % 2 == 0
                ? [.. all.Skip(first).Take(random.Next(1, 4))]
                : [.. new[] { first, first + 2, first + 5 }.Where(idx => idx < all.Count - 1).Select(idx => all[idx])];
            PassageLogRig rig = new();
            PassageLogRig reference = new();
            await rig.WriteAsync(all.Except(late));
            await rig.ProcessAsync();
            Segment? newest = (await rig.StoredAsync()).LastOrDefault();
            List<Segment> before = await rig.StoredAsync();
            await rig.WriteAsync(late);

            SegmentsRun run = await rig.ProcessAsync();

            if (newest is not null && late.All(gpsFix => gpsFix.Time <= newest.End))
            {
                Assert.True(run.NothingToProcess, $"seed {seed}");
                Assert.Equal(before, await rig.StoredAsync());
            }

            await reference.WriteAsync(all);
            await reference.RebuildAsync();
            await rig.RebuildAsync();
            Assert.True((await reference.StoredAsync()).SequenceEqual(await rig.StoredAsync()), $"seed {seed}: the Rebuild differs");
        }
    }
}
