/*
 * Module Name
 *
 *      PublicTrackingOptions.cs
 *
 * Abstract
 *
 *      The public delay (S3): public figures count only fixes older than now minus this. Bound from Nasha:Public and
 *      validated at startup: the delay (docs/guides/lifetime-stats.md), the hold-back and the privacy zones (docs/guides/public-passages.md).
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.Linq;

using Microsoft.Extensions.Options;

using NashaLib.Common;


namespace NashaLib.Tracking;

public sealed class PublicTrackingOptions
{
    public const string SectionName = NashaOptions.SectionName + ":Public";

    public const int DefaultDelayHours = 24;

    public const int MaxDelayHours = 24 * 30;

    // The floor: a shorter delay would publish legs while the boat is still near them (S3). docs/guides/public-passages.md.
    public const int MinDelayHours = 24;

    // The public passages keep this far from the newest fix (docs/guides/public-passages.md owns the value).
    public const double DefaultHoldBackNm = 25;

    public const double MaxHoldBackNm = 500;

    public const int MaxPrivacyZones = 50;

    public int DelayHours { get; set; } = DefaultDelayHours;

    // S4: places that never appear. Empty by default; the real ones come from configuration, never from a file in the repository.
    public List<PrivacyZoneOptions> PrivacyZones { get; set; } = [];

    public double HoldBackNm { get; set; } = DefaultHoldBackNm;

    public TimeSpan Delay => TimeSpan.FromHours(DelayHours);

    public IReadOnlyList<PrivacyZoneArea> ZoneAreas() =>
        [.. PrivacyZones.Select(zone => new PrivacyZoneArea(zone.Lat, zone.Lon, zone.RadiusNm))];
}

public sealed class PrivacyZoneOptions
{
    public const double DefaultRadiusNm = 25;

    public const double MinRadiusNm = 0.1;

    public const double MaxRadiusNm = 500;

    public string Name { get; set; } = string.Empty;

    public double Lat { get; set; }

    public double Lon { get; set; }

    public double RadiusNm { get; set; } = DefaultRadiusNm;
}

public sealed class PublicTrackingOptionsValidator : IValidateOptions<PublicTrackingOptions>
{
    public ValidateOptionsResult Validate(string? name, PublicTrackingOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        if (options.DelayHours is < PublicTrackingOptions.MinDelayHours or > PublicTrackingOptions.MaxDelayHours)
        {
            return ValidateOptionsResult.Fail($"{PublicTrackingOptions.SectionName}:DelayHours must be from {PublicTrackingOptions.MinDelayHours} to {PublicTrackingOptions.MaxDelayHours} hours.");
        }

        // NaN fails every range comparison below, so it is refused too.
        if (!(options.HoldBackNm is >= 0 and <= PublicTrackingOptions.MaxHoldBackNm))
        {
            return ValidateOptionsResult.Fail($"{PublicTrackingOptions.SectionName}:HoldBackNm must be from 0 to {PublicTrackingOptions.MaxHoldBackNm} nautical miles.");
        }

        var zones = options.PrivacyZones;
        var zonesPath = $"{PublicTrackingOptions.SectionName}:PrivacyZones";
        if (zones.Count > PublicTrackingOptions.MaxPrivacyZones)
        {
            return ValidateOptionsResult.Fail($"{zonesPath} can hold at most {PublicTrackingOptions.MaxPrivacyZones} zones.");
        }

        // The messages name the zone's index, never its name or position.
        for (var zoneIdx = 0; zoneIdx < zones.Count; zoneIdx++)
        {
            var zone = zones[zoneIdx];
            var at = $"{zonesPath}:{zoneIdx}";
            if (string.IsNullOrWhiteSpace(zone.Name))
            {
                return ValidateOptionsResult.Fail($"{at}:Name must not be empty.");
            }

            if (!(zone.Lat is >= -90 and <= 90))
            {
                return ValidateOptionsResult.Fail($"{at}:Lat must be from -90 to 90.");
            }

            if (!(zone.Lon is >= -180 and <= 180))
            {
                return ValidateOptionsResult.Fail($"{at}:Lon must be from -180 to 180.");
            }

            if (!(zone.RadiusNm is >= PrivacyZoneOptions.MinRadiusNm and <= PrivacyZoneOptions.MaxRadiusNm))
            {
                return ValidateOptionsResult.Fail($"{at}:RadiusNm must be from {PrivacyZoneOptions.MinRadiusNm} to {PrivacyZoneOptions.MaxRadiusNm} nautical miles.");
            }
        }

        return zones.Select(zone => zone.Name.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).Count() != zones.Count
            ? ValidateOptionsResult.Fail($"{zonesPath} names must be unique.")
            : ValidateOptionsResult.Success;
    }
}
