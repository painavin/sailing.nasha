/*
 * Module Name
 *
 *      PublicTrackingOptions.cs
 *
 * Reference
 *
 *      docs/architecture/tracking/gps-fix-privacy.md section 5
 *      docs/architecture/tracking/gps-fix-privacy.md section 6
 *
 * Abstract
 *
 *      The public delay: public figures count only GPS fixes older than now
 *      minus this. Bound from Nasha:Public and validated at startup: the delay,
 *      the hold-back and the privacy zones.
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
using NashaLib.Settings;

namespace NashaLib.Tracking;

public sealed class PublicTrackingOptions
{
    public const string SectionName = NashaOptions.SectionName + ":Public";

    // 24:00. Any whole minute from 0 to MaxDelayMinutes (72:00) is valid; 0
    // switches the public privacy rules off (gps-fix-privacy owns the rules).
    public const int DefaultDelayMinutes = 24 * 60;

    public const int MaxDelayMinutes = 72 * 60;

    // The public passages keep this far from the newest GPS fix
    // (docs/guides/settings-reference.md owns the value).
    public const double DefaultHoldBackNm = 25;

    public const double MaxHoldBackNm = 500;

    [FixedLimit(
        FixedLimitArea.Privacy,
        "Most privacy zones the public tracking options accept; must equal PrivacyZones.MaxZones",
        "zones"
    )]
    public const int MaxPrivacyZones = 50;

    public int DelayMinutes { get; set; } = DefaultDelayMinutes;

    // Places that never appear. Empty by default; the real ones come from
    // configuration, never from a file in the repository.
    public List<PrivacyZoneOptions> PrivacyZones { get; set; } = [];

    public double HoldBackNm { get; set; } = DefaultHoldBackNm;

    public bool RulesOff => DelayMinutes == 0;

    public TimeSpan Delay => TimeSpan.FromMinutes(DelayMinutes);

    public IReadOnlyList<PrivacyZoneArea> ZoneAreas() =>
        [
            .. PrivacyZones.Select(zone => new PrivacyZoneArea(
                zone.Lat,
                zone.Lon,
                zone.RadiusNm
            )),
        ];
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

public sealed class PublicTrackingOptionsValidator
    : IValidateOptions<PublicTrackingOptions>
{
    public ValidateOptionsResult Validate(
        string? name,
        PublicTrackingOptions options
    )
    {
        ArgumentNullException.ThrowIfNull(options);

        if (
            options.DelayMinutes
            is < 0
                or > PublicTrackingOptions.MaxDelayMinutes
        )
        {
            return ValidateOptionsResult.Fail(
                $"{PublicTrackingOptions.SectionName}:DelayMinutes: Use a time from 00:00 to 72:00."
            );
        }

        // NaN fails every range comparison below, so it is refused too.
        if (
            !(
                options.HoldBackNm
                is >= 0
                    and <= PublicTrackingOptions.MaxHoldBackNm
            )
        )
        {
            return ValidateOptionsResult.Fail(
                $"{PublicTrackingOptions.SectionName}:HoldBackNm must be from 0 to {PublicTrackingOptions.MaxHoldBackNm} nautical miles."
            );
        }

        List<PrivacyZoneOptions> zones = options.PrivacyZones;
        string zonesPath = $"{PublicTrackingOptions.SectionName}:PrivacyZones";
        if (zones.Count > PublicTrackingOptions.MaxPrivacyZones)
        {
            return ValidateOptionsResult.Fail(
                $"{zonesPath} can hold at most {PublicTrackingOptions.MaxPrivacyZones} zones."
            );
        }

        // The messages name the zone's index, never its name or position.
        for (int zoneIdx = 0; zoneIdx < zones.Count; zoneIdx++)
        {
            PrivacyZoneOptions zone = zones[zoneIdx];
            string at = $"{zonesPath}:{zoneIdx}";
            if (string.IsNullOrWhiteSpace(zone.Name))
            {
                return ValidateOptionsResult.Fail(
                    $"{at}:Name must not be empty."
                );
            }

            if (!(zone.Lat is >= -90 and <= 90))
            {
                return ValidateOptionsResult.Fail(
                    $"{at}:Lat must be from -90 to 90."
                );
            }

            if (!(zone.Lon is >= -180 and <= 180))
            {
                return ValidateOptionsResult.Fail(
                    $"{at}:Lon must be from -180 to 180."
                );
            }

            if (
                !(
                    zone.RadiusNm
                    is >= PrivacyZoneOptions.MinRadiusNm
                        and <= PrivacyZoneOptions.MaxRadiusNm
                )
            )
            {
                return ValidateOptionsResult.Fail(
                    $"{at}:RadiusNm must be from {PrivacyZoneOptions.MinRadiusNm} to {PrivacyZoneOptions.MaxRadiusNm} nautical miles."
                );
            }
        }

        return
            zones
                .Select(zone => zone.Name.Trim())
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Count() != zones.Count
            ? ValidateOptionsResult.Fail($"{zonesPath} names must be unique.")
            : ValidateOptionsResult.Success;
    }
}
