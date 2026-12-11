/*
 * Module Name
 *
 *      PublicPassagesStamp.cs
 *
 * Abstract
 *
 *      The settings a stored public-passages record was built with: the delay, the hold-back and a hash of the privacy zones
 *      (never the zones). The API serves a record only while the current settings give the same stamp, so changing a
 *      setting retracts what was published until the record is rebuilt. Never part of any API response.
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

namespace NashaLib.Tracking;

public sealed record PublicPassagesStamp(int DelayHours, double HoldBackNm, string ZonesHash)
{
    public static PublicPassagesStamp Of(PublicTrackingOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        // Position and radius only, in a fixed order, so the zone names and their order do not matter.
        var zones = options.PrivacyZones
            .Select(zone => string.Create(CultureInfo.InvariantCulture, $"{zone.Lat:R}|{zone.Lon:R}|{zone.RadiusNm:R}"))
            .Order(StringComparer.Ordinal);
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(string.Join('\n', zones)));
        return new PublicPassagesStamp(options.DelayHours, options.HoldBackNm, Convert.ToHexString(hash));
    }
}
