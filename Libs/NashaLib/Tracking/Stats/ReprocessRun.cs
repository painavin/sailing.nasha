/*
 * Module Name
 *
 *      ReprocessRun.cs
 *
 * Reference
 *
 *      docs/architecture/tracking/gps-fix-processing.md section 5.4
 *      docs/architecture/tracking/gps-fix-privacy.md section 9
 *
 * Abstract
 *
 *      What one Reprocess carries from chunk to chunk: the listing of the
 *      stored segments taken when it started (ids, flags and spans, read
 *      tolerantly), the segments it wrote itself, and the GPS fixes it read.
 *      It holds no copy of the Owner's choices to write back: the store keeps
 *      them (RefreshDerived).
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.Linq;

namespace NashaLib.Tracking;

internal sealed class ReprocessRun
{
    private readonly Dictionary<string, DateTimeOffset> _written = new(
        StringComparer.Ordinal
    );

    private readonly HashSet<string> _superseded = new(StringComparer.Ordinal);

    public ReprocessRun(IReadOnlyList<StoredLegVisibility> listing)
    {
        ArgumentNullException.ThrowIfNull(listing);

        foreach (StoredLegVisibility item in listing)
        {
            Stored[item.Id] = StoredChoice.Of(item);
        }

        HiddenLegSpans =
        [
            .. listing
                .Where(item =>
                    !item.PublicVisible
                    && item.Start is not null
                    && item.End is not null
                    && Segment.KindOfId(item.Id) != SegmentKind.Stay
                )
                .Select(item => (item.Start!.Value, item.End!.Value)),
        ];
        Choices = StayChoices.FromListing(listing);
        OwnerCuts =
        [
            .. listing
                .Where(item => item.OwnerEndAt is not null)
                .Select(item => item.OwnerEndAt!.Value),
        ];
    }

    // The Owner's end-of-Leg marks of the stored Legs, as listed at the start
    // of the run: the splitter's cuts for every chunk.
    public IReadOnlyList<DateTimeOffset> OwnerCuts { get; }

    // The stored set as it was when the run started.
    public Dictionary<string, StoredChoice> Stored { get; } =
        new(StringComparer.Ordinal);

    public List<(
        DateTimeOffset Start,
        DateTimeOffset End
    )> HiddenLegSpans { get; }

    public StayChoices Choices { get; }

    // The newest segment this run wrote, and the one before it: the restart of
    // the next chunk (the store still holds old segments past it).
    public Segment? Newest { get; private set; }

    public Segment? Before { get; private set; }

    // GPS fixes read, each counted once (a chunk re-reads a little context).
    public int GpsFixesRead { get; private set; }

    // Ids this run wrote and then no longer produced; they go with the stale
    // ones at the end.
    public IReadOnlyCollection<string> SupersededIds => _superseded;

    public IReadOnlyCollection<string> WrittenIds => _written.Keys;

    public bool Wrote(string id) => _written.ContainsKey(id);

    // newSince: the end of the chunks before this one; null for a repeat of
    // the last chunk.
    public void Took(
        SegmentsRun run,
        Chunk chunk,
        DateTimeOffset? newSince = null
    )
    {
        ArgumentNullException.ThrowIfNull(run);
        ArgumentNullException.ThrowIfNull(chunk);

        List<Segment> segments =
        [
            .. run.Split.Segments.Select(SegmentChecks.ToStoredPrecision),
        ];
        HashSet<string> ids = segments
            .Select(segment => segment.Id)
            .ToHashSet(StringComparer.Ordinal);
        DateTimeOffset? from = chunk.Restart?.RestartAt;
        foreach (
            string gone in _written
                .Where(entry =>
                    (from is null || entry.Value >= from)
                    && !ids.Contains(entry.Key)
                )
                .Select(entry => entry.Key)
                .ToList()
        )
        {
            _written.Remove(gone);
            _superseded.Add(gone);
        }

        foreach (Segment segment in segments)
        {
            _written[segment.Id] = segment.Start;
            _superseded.Remove(segment.Id);
        }

        if (segments.Count > 0)
        {
            Newest = segments[^1];
            Before = segments.Count > 1 ? segments[^2] : Before;
        }

        if (newSince is { } since)
        {
            GpsFixesRead += chunk.GpsFixes.Count(gpsFix =>
                gpsFix.Time >= since
            );
        }
    }
}
