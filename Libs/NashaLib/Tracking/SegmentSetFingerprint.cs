/*
 * Module Name
 *
 *      SegmentSetFingerprint.cs
 *
 * Abstract
 *
 *      A hash of the stored Leg segments a public record is built from: ids, end times and the Owner's public flag (S5) only, never a position. The open
 *      segment is left out because its end moves with every GPS fix and the public record never uses it. The public passages
 *      API holds this and nothing else of the segment store.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

using NashaLib.Common;


namespace NashaLib.Tracking;

public sealed class SegmentSetFingerprint(ISegmentStore segments)
{
    public async Task<Result<string>> ComputeAsync(string vesselId, CancellationToken cancellationToken)
    {
        Result<IReadOnlyList<Segment>> listed = await segments.ListAsync(vesselId, new SegmentRange(), cancellationToken);
        return listed.IsFailure ? listed.Error : Of(listed.Value);
    }

    public static string Of(IEnumerable<Segment> segments)
    {
        ArgumentNullException.ThrowIfNull(segments);

        IOrderedEnumerable<string> lines = segments
            .Where(segment => segment.Kind == SegmentKind.Leg && !segment.Open)
            .Select(segment => string.Create(CultureInfo.InvariantCulture, $"{segment.Id}|{segment.End.ToUnixTimeMilliseconds()}|{(segment.PublicVisible ? 1 : 0)}"))
            .Order(StringComparer.Ordinal);
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join('\n', lines))));
    }
}
