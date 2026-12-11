/*
 * Module Name
 *
 *      PublicPassagesStamp.cs
 *
 * Abstract
 *
 *      What a stored public-passages record was built with: the delay, the hold-back, a hash of the privacy zones (never the
 *      zones), the leg splitter's version, a hash of the stored segment set, a hash of the Owner's hidden set (spans only) and the builder's rule version. The API serves a record only while the
 *      current settings and segments give the same stamp, so changing a setting or rebuilding the log retracts what was
 *      published until the record is rebuilt. Never part of any API response.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Globalization;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Serialization;

namespace NashaLib.Tracking;

// What the stamp needs besides the options: the splitter version, the hash of the closed Legs and the hash of the hidden set (S5).
public sealed record PublicPassagesStampInputs(string SplitterVersion, string SegmentsHash, string HiddenHash);

// Every field is required when read: a stored stamp that lacks one must never default (a missing delay would read as 0, rules off).
public sealed record PublicPassagesStamp(
    [property: JsonRequired] int DelayMinutes,
    [property: JsonRequired] double HoldBackNm,
    [property: JsonRequired] string ZonesHash,
    [property: JsonRequired] string SplitterVersion,
    [property: JsonRequired] string SegmentsHash,
    [property: JsonRequired] string HiddenHash,
    [property: JsonRequired] string RuleVersion)
{
    public static PublicPassagesStamp Of(PublicTrackingOptions options, PublicPassagesStampInputs inputs)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(inputs);
        ArgumentException.ThrowIfNullOrEmpty(inputs.SplitterVersion);
        ArgumentException.ThrowIfNullOrEmpty(inputs.SegmentsHash);
        ArgumentException.ThrowIfNullOrEmpty(inputs.HiddenHash);

        // Position and radius only, in a fixed order, so the zone names and their order do not matter.
        IOrderedEnumerable<string> zones = options.PrivacyZones
            .Select(zone => string.Create(CultureInfo.InvariantCulture, $"{zone.Lat:R}|{zone.Lon:R}|{zone.RadiusNm:R}"))
            .Order(StringComparer.Ordinal);
        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(string.Join('\n', zones)));
        return new PublicPassagesStamp(options.DelayMinutes, options.HoldBackNm, Convert.ToHexString(hash), inputs.SplitterVersion, inputs.SegmentsHash, inputs.HiddenHash, PublicPassagesBuilder.RuleVersion);
    }
}
