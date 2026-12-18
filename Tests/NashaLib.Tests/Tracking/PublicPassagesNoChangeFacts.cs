/*
 * Module Name
 *
 *      PublicPassagesNoChangeFacts.cs
 *
 * Abstract
 *
 *      Open item #75: adding Stays to the public answer must leave the Leg
 *      output byte for byte as it was. Each scenario's whole builder result
 *      (counts included) is hashed with SHA-256; the expected hashes were
 *      recorded before the Stay change. A Leg output that changes needs these
 *      hashes re-recorded on purpose, never loosened.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using NashaLib.Common;
using NashaLib.Tracking;
using Xunit;

namespace NashaLib.Tests;

public class PublicPassagesNoChangeFacts
{
    private static readonly DateTimeOffset _t0 = new(
        2026,
        1,
        1,
        0,
        0,
        0,
        TimeSpan.Zero
    );

    private static readonly DateTimeOffset _since = new(
        2025,
        1,
        1,
        0,
        0,
        0,
        TimeSpan.Zero
    );

    private static readonly DateTimeOffset _far = new(
        2030,
        1,
        1,
        0,
        0,
        0,
        TimeSpan.Zero
    );

    private static int _id;

    private static GpsFix GpsPoint(
        DateTimeOffset time,
        double lat,
        double lon
    ) =>
        new(
            Vessels.Nasha,
            "sample",
            GpsFixSourceKind.Import,
            $"n{++_id}",
            time,
            lat,
            lon,
            true
        );

    private static List<GpsFix> Leg(
        DateTimeOffset start,
        double lat,
        double lon,
        int count = 5
    ) =>
        [
            .. Enumerable
                .Range(0, count)
                .Select(stepIdx =>
                    GpsPoint(start.AddHours(stepIdx), lat + stepIdx * 0.05, lon)
                ),
        ];

    private static List<GpsFix> Legs(int count) =>
        [
            .. Enumerable
                .Range(0, count)
                .SelectMany(legIdx =>
                    Leg(_t0.AddDays(legIdx), 0, -30 + legIdx * 2)
                ),
        ];

    // Everything the builder returns, in a fixed order, so one changed number
    // anywhere changes the hash.
    internal static string Fingerprint(PublicPassagesResult result)
    {
        string json = JsonSerializer.Serialize(
            new
            {
                Passages = result.Passages.Select(passage => new
                {
                    passage.StartedAt,
                    passage.EndedAt,
                    passage.DistanceM,
                    passage.Points,
                }), // The title (open item #122) depends on the Stays by design; LegTitleFacts covers it.
                result.LegsFound,
                result.WithheldTooRecent,
                result.WithheldLatest,
                result.WithheldNearLatestGpsFix,
                result.DroppedTooShort,
                result.DroppedOldest,
                result.ZoneGpsFixesRemoved,
                result.ZonePiecesDropped,
                result.ZoneSegmentSplits,
                result.IgnoredFutureGpsFixes,
                result.ImplausibleSplits,
                result.HiddenByOwner,
            }
        );
        return Convert.ToHexString(
            SHA256.HashData(Encoding.UTF8.GetBytes(json))
        );
    }

    public static TheoryData<string> Scenarios =>
        new()
        {
            "plain",
            "cutoff",
            "zones",
            "rulesOff",
            "hidden",
            "openLast",
            "future",
            "holdBack",
        };

    internal static PublicPassagesResult Run(
        string name,
        Func<PublicPassagesRequest, PublicPassagesRequest>? shape = null
    )
    {
        List<GpsFix> five = Legs(5);
        PublicPassagesRequest request = name switch
        {
            "plain" => PublicPassagesInput.Request(
                five,
                _since,
                _far,
                holdBackNm: 25
            ),
            "cutoff" => PublicPassagesInput.Request(
                five,
                _since,
                _t0.AddDays(2).AddHours(4),
                holdBackNm: 25
            ),
            "zones" => PublicPassagesInput.Request(
                five,
                _since,
                _far,
                holdBackNm: 25,
                zones:
                [
                    new PrivacyZoneArea(0.1, -26, 5),
                    new PrivacyZoneArea(0.2, -28, 1),
                ]
            ),
            "rulesOff" => PublicPassagesInput.Request(
                five,
                _since,
                _far,
                now: _t0.AddDays(10),
                rulesOff: true,
                openLast: true
            ),
            "hidden" => PublicPassagesInput.Request(
                five,
                _since,
                _far,
                hiddenLegs: [1, 3]
            ),
            "openLast" => PublicPassagesInput.Request(
                five,
                _since,
                _far,
                openLast: true
            ),
            "future" => PublicPassagesInput.Request(
                [.. five, .. Leg(_t0.AddDays(60), 5, 10)],
                _since,
                _far,
                now: _t0.AddDays(5)
            ),
            "holdBack" => PublicPassagesInput.Request(
                [
                    .. Leg(_t0, 0, -30),
                    .. Leg(_t0.AddDays(1), 0.3, -30),
                    .. Leg(_t0.AddDays(2), 3, -10),
                ],
                _since,
                _far,
                holdBackNm: 25
            ),
            _ => throw new ArgumentOutOfRangeException(nameof(name)),
        };
        return PublicPassagesBuilder.Build(
            shape is null ? request : shape(request)
        );
    }

    [Theory]
    [MemberData(nameof(Scenarios))]
    public void TheLegOutputIsByteForByteWhatItWasBeforeStaysExisted(
        string name
    )
    {
        Assert.Equal(Expected[name], Fingerprint(Run(name)));
    }

    // Recorded from the code before open item #75.
    internal static readonly Dictionary<string, string> Expected = new()
    {
        ["plain"] =
            "B7AEF64ACF76D11276AD883565388740ADDC9752FD51774CD4BB31BC8EFA1833",
        ["cutoff"] =
            "005A75DA16F6B3F53FE5B0BE97CD7363F3D1FDF78602262521FAFC81F3EED8FE",
        ["zones"] =
            "072CD2B6D5F1E4AE920BBAFDE0A14C9E096FF030421E055CDAB4B680D5273E32",
        ["rulesOff"] =
            "27931730966BDBFE26C89930E4140E74CA4D6BBC1A525A682D741728F7444138",
        ["hidden"] =
            "43726F86122AC92090DC8C53856819884812EB3A0DC7855ADE701E9D7B147BD3",
        ["openLast"] =
            "B7AEF64ACF76D11276AD883565388740ADDC9752FD51774CD4BB31BC8EFA1833",
        ["future"] =
            "C91770725FDE071B2C7C6245CE67AEA5008D9DC49D6DCF93952BE9E2CE0123B0",
        ["holdBack"] =
            "9E6B9632413AD5DB07B3C7C1E4BB4E56DD4B81AD2BDBEAB652E6B47EB284E48C",
    };
}
