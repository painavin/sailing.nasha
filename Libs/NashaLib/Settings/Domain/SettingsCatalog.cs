/*
 * Module Name
 *
 *      SettingsCatalog.cs
 *
 * Reference
 *
 *      docs/architecture/settings/settings.md section 4
 *      docs/architecture/people/people.md section 2
 *      docs/architecture/people/people.md section 5
 *      docs/architecture/site/public-site-values.md
 *      docs/architecture/common/time-and-dates.md section 1
 *      docs/architecture/common/time-and-dates.md section 3
 *      docs/architecture/tracking/gps-fix-privacy.md section 6
 *
 * Abstract
 *
 *      Every setting we have thought of, wired or "Coming soon". The only
 *      source of default values; SettingsCatalogFacts fails if a default here
 *      and its *Options default disagree. Values marked Provisional are the
 *      prototype's guesses, for the owner to correct.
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
using System.Text.Json.Nodes;
using NashaLib.Common;
using NashaLib.Logbook;
using NashaLib.Mapping;
using NashaLib.Notify;
using NashaLib.Tracking;

namespace NashaLib.Settings;

public static class SettingsCatalog
{
    public const string BasemapTilesChoiceSource = "basemap-tiles";

    public const string GeoNamesChoiceSource = "geonames-places";

    public const string SeamapChoiceSource = "seamap-tiles";

    private const SettingCategory General = SettingCategory.General;

    private const SettingCategory Privacy = SettingCategory.PublicAndPrivacy;

    private const SettingCategory Map = SettingCategory.MapAndTracking;

    private const SettingCategory Projects = SettingCategory.Projects;

    private const SettingCategory Media = SettingCategory.Media;

    private const SettingCategory People = SettingCategory.PeopleAndAccess;

    private const SettingCategory Alerts = SettingCategory.AlertsAndDevices;

    private const SettingCategory Advanced = SettingCategory.Advanced;

    private const SettingCategory About = SettingCategory.About;

    private const string EntraHelp =
        "Change this in the Entra admin center or with NashaApp users.";

    private const string Email = @"^[^@\s]+@[^@\s]+\.[^@\s]+$";

    private const string PersonId =
        @"^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$";

    private const string HoursMinutes = @"^([01]\d|2[0-3]):[0-5]\d$";

    // Keys whose stored value a consumer reads (SettingsCatalogFacts lists each
    // consumer). Set here so an entry's own line is untouched.
    private static readonly HashSet<string> _wiredKeys = new(
        StringComparer.Ordinal
    )
    {
        LogbookOptions.SectionName + ":BoatTimeZone",
        LogbookOptions.SectionName + ":Categories",
        LogbookOptions.SectionName + ":AssignableRoles",
        LogbookOptions.SectionName + ":PlannedPageSize",
        LogbookOptions.SectionName + ":CompletedPageSize",
        LogbookOptions.SectionName + ":OpenSectionLimit",
        LogbookOptions.SectionName + ":MaxPageSize",
        MediaOptions.SectionName + ":UploadUrlMinutes",
        MediaOptions.SectionName + ":ReadUrlMinutes",
        MediaOptions.SectionName + ":BlockSizeBytes",
        MediaOptions.SectionName + ":StalePendingHours",
        MediaOptions.SectionName + ":MaxPhotoBytes",
        MediaOptions.SectionName + ":MaxPdfMiB",
        MediaOptions.SectionName + ":PhotoLongEdgePx",
        "Nasha:PublicFiles:Containers:basemap:TokenLifetimeMinutes",
        "Nasha:PublicFiles:Containers:basemap:RenewalMarginMinutes",
        "Nasha:PublicFiles:Containers:basemap:RateLimitPerMinute",
        "Nasha:PublicFiles:Containers:site:TokenLifetimeMinutes",
        "Nasha:PublicFiles:Containers:site:RenewalMarginMinutes",
        "Nasha:PublicFiles:Containers:site:RateLimitPerMinute",
        LogbookOptions.SectionName + ":LatestNotes",
        SiteOptions.SectionName + ":PublicRateLimitPerMinute",
        "Nasha:General:GeneralPlans",
        "Nasha:General:CruisingRegion",
        SettingKeys.BasemapGeoNamesPublic,
        SettingKeys.BasemapGeoNamesPrivate,
        SettingKeys.BasemapSeamapPublic,
        SettingKeys.BasemapSeamapPrivate,
        SettingKeys.AlertRecipients,
        SettingKeys.AlertEscalateMinutes,
        "Nasha:Alerts:SendTest",
        SettingKeys.AlertPushoverSubscriptionUrl,
    };

    // The class that reads each wired key, shown in
    // docs/guides/settings-reference.md; SettingsCatalogFacts checks it against
    // the real types.
    private static readonly Dictionary<string, string> _consumers = new(
        StringComparer.Ordinal
    )
    {
        [SettingKeys.PublicDelayMinutes] = "PublicPassageSource",
        [SettingKeys.PublicHoldBackNm] = "PublicPassageSource",
        [SettingKeys.PublicPrivacyZones] = "PublicPassageSource",
        [SettingKeys.StatsSince] = "LifetimeStatsProcessor",
        [SettingKeys.BasemapTilesFile] = "BasemapProfile",
        [SettingKeys.PlacesGeoNamesFile] = "ChosenGeoNamesFile",
        [SettingKeys.BasemapSeamapFile] = "BasemapProfile",
        [SettingKeys.BasemapGeoNamesPublic] = "PublicSiteApi",
        [SettingKeys.BasemapGeoNamesPrivate] = "PublicSiteApi",
        [SettingKeys.BasemapSeamapPublic] = "PublicSiteApi",
        [SettingKeys.BasemapSeamapPrivate] = "PublicSiteApi",
        [SegmentOptions.SectionName + ":GapHours"] = "PassageLogProcessor",
        [SegmentOptions.SectionName + ":StayDiameterM"] = "PassageLogProcessor",
        [SegmentOptions.SectionName + ":StayMinMinutes"] =
            "PassageLogProcessor",
        [SegmentOptions.SectionName + ":MovingSpeedKn"] = "PassageLogProcessor",
        [SegmentOptions.SectionName + ":MovingMinutes"] = "PassageLogProcessor",
        [SegmentOptions.SectionName + ":MaxPlausibleSpeedKn"] =
            "PassageLogProcessor",
        [ProcessOptions.SectionName + ":DelayMinutes"] = "ProcessRequests",
        [ProcessOptions.SectionName + ":RunLeaseMinutes"] = "ProcessRunner",
        [ProcessOptions.SectionName + ":RunBudgetSeconds"] = "ProcessRunner",
        [ProcessOptions.SectionName + ":QueueStopMarginSeconds"] =
            "ProcessRunner",
        [SegmentOptions.SectionName + ":MinLegGpsFixes"] =
            "PassageLogProcessor",
        [SegmentOptions.SectionName + ":LaidUpNights"] = "PassageLogProcessor",
        [SegmentOptions.SectionName + ":ApiMaxRangeDays"] = "SegmentsApi",
        [SegmentOptions.SectionName + ":ApiMaxSegments"] = "SegmentsApi",
        [LogbookOptions.SectionName + ":BoatTimeZone"] = "LogbookApi",
        [LogbookOptions.SectionName + ":Categories"] = "LogbookApi",
        [LogbookOptions.SectionName + ":AssignableRoles"] = "LogbookApi",
        [LogbookOptions.SectionName + ":PlannedPageSize"] = "LogbookApi",
        [LogbookOptions.SectionName + ":CompletedPageSize"] = "LogbookApi",
        [LogbookOptions.SectionName + ":OpenSectionLimit"] = "LogbookApi",
        [LogbookOptions.SectionName + ":MaxPageSize"] = "LogbookApi",
        [LogbookOptions.SectionName + ":LatestNotes"] = "LogbookApi",
        [MediaOptions.SectionName + ":UploadUrlMinutes"] = "InMemoryMediaStore",
        [MediaOptions.SectionName + ":ReadUrlMinutes"] = "InMemoryMediaStore",
        [MediaOptions.SectionName + ":BlockSizeBytes"] = "LogbookApi",
        [MediaOptions.SectionName + ":StalePendingHours"] =
            "CleanPendingCommand",
        [MediaOptions.SectionName + ":MaxPhotoBytes"] = "LogbookApi",
        [MediaOptions.SectionName + ":MaxPdfMiB"] = "LogbookApi",
        [MediaOptions.SectionName + ":PhotoLongEdgePx"] = "LogbookApi",
        ["Nasha:PublicFiles:Containers:basemap:TokenLifetimeMinutes"] =
            "ContainerReadToken",
        ["Nasha:PublicFiles:Containers:basemap:RenewalMarginMinutes"] =
            "ContainerReadToken",
        ["Nasha:PublicFiles:Containers:basemap:RateLimitPerMinute"] =
            "ContainerReadToken",
        ["Nasha:PublicFiles:Containers:site:TokenLifetimeMinutes"] =
            "ContainerReadToken",
        ["Nasha:PublicFiles:Containers:site:RenewalMarginMinutes"] =
            "ContainerReadToken",
        ["Nasha:PublicFiles:Containers:site:RateLimitPerMinute"] =
            "ContainerReadToken",
        [SiteOptions.SectionName + ":PublicRateLimitPerMinute"] = "StatsApi",
        ["Nasha:Tracking:ProcessNow"] = "ProcessApi",
        ["Nasha:General:GeneralPlans"] = "PublicSiteApi",
        ["Nasha:General:CruisingRegion"] = "PublicSiteApi",
        [SettingKeys.AlertRecipients] = "AlertRecipients",
        [SettingKeys.AlertEscalateMinutes] = "TestAlarmService",
        ["Nasha:Alerts:SendTest"] = "TestAlarmApi",
        [SettingKeys.AlertPushoverSubscriptionUrl] = "PushoverSubscriptions",
    };

    private static readonly IReadOnlyList<SettingDefinition> _all =
    [
        .. Build()
            .Select(setting =>
                (
                    _wiredKeys.Contains(setting.Key)
                        ? setting with
                        {
                            Wired = true,
                        }
                        : setting
                ) with
                {
                    Consumer = _consumers.GetValueOrDefault(setting.Key),
                }
            ),
    ];

    private static readonly Dictionary<string, SettingDefinition> _byKey =
        _all.ToDictionary(setting => setting.Key, StringComparer.Ordinal);

    public static IReadOnlyList<SettingDefinition> All => _all;

    public static bool TryGet(string? key, out SettingDefinition definition)
    {
        definition = null!;
        return key is not null && _byKey.TryGetValue(key, out definition!);
    }

    private static IReadOnlyList<SettingDefinition> Build() =>
        [
            // ---- General
            BoatTimeZoneRow(),
            Text(
                "Nasha:General:CruisingRegion",
                General,
                "Season card",
                "Cruising region",
                "One region name, never a place. Published the moment you save.",
                "Florida",
                "boat/boat-data.md section 1 and tracking/gps-fix-privacy.md section 1",
                provisional: false,
                publishes: true,
                maxLength: 40,
                pattern: "^[^0-9]+$",
                patternMessage: "A region name has no numbers in it, so it can never be a position.",
                keywords: ["where", "public", "season"]
            ),
            Text(
                "Nasha:General:GeneralPlans",
                General,
                "Season card",
                "General plans",
                "A sentence or two about the season, shown as plain text on the Where we are page. Visitors see a new text within a few minutes of saving; every save is audited like any setting. Leave it empty to show nothing.",
                "",
                "PublicSiteApi; boat/boat-data.md section 1 and tracking/gps-fix-privacy.md section 5",
                provisional: false,
                publishes: true,
                allowEmpty: true,
                maxLength: 280
            ),
            Text(
                "Nasha:General:ContactForwardTo",
                General,
                "Site",
                "Contact form goes to",
                "Messages from the contact form are forwarded here.",
                "",
                "site/domain-and-email.md section 3",
                allowEmpty: true,
                maxLength: 120
            ) with
            {
                Sensitive = true,
            },
            // ---- Public and privacy
            Clock(
                SettingKeys.PublicDelayMinutes,
                Privacy,
                "When places become public",
                "Public delay after departure",
                "How long after we leave before an exact anchorage and track can show. 00:00 switches the public privacy rules off: everyone sees every passage, including the one in progress, and privacy zones and the hold-back are ignored.",
                PublicTrackingOptions.DefaultDelayMinutes,
                PublicTrackingOptions.MaxDelayMinutes,
                "tracking/gps-fix-privacy.md section 5; PublicTrackingOptions.DelayMinutes",
                keywords: ["location", "exact", "anchorage", "delay", "privacy"]
            ) with
            {
                Confirmation = SettingConfirmation.OnDecrease,
            },
            Num(
                SettingKeys.PublicHoldBackNm,
                Privacy,
                "When places become public",
                "Keep clear of the boat's current position",
                "A past passage is held back if any part of it comes within this distance of where the boat is now, or was in the period before it became public.",
                25m,
                "nautical miles",
                0m,
                500m,
                "tracking/gps-fix-privacy.md section 6; the public passages builder",
                provisional: false,
                wired: true
            ) with
            {
                Confirmation = SettingConfirmation.OnZero,
            },
            Zones(),
            Toggles(
                "Nasha:Public:PassageVisibility",
                Privacy,
                "Passages",
                "Public passages",
                "Every past passage is public by default. Switch one off to hide it.",
                "tracking/gps-fix-privacy.md section 5"
            ),
            Bool(
                "Nasha:Public:AisReminder",
                Privacy,
                "Reminders",
                "AIS reminder",
                "Remind me that while AIS transmits, her exact position is public on ship-tracking sites.",
                true,
                "tracking/gps-fix-privacy.md section 13"
            ),
            Duration(
                "Nasha:Share:DefaultExpiryDays",
                Privacy,
                "Share links",
                "Default expiry",
                "New share links stop working after this long.",
                30,
                "days",
                1,
                365,
                "features.md#share-links"
            ),
            Bool(
                "Nasha:Share:PasswordByDefault",
                Privacy,
                "Share links",
                "Ask for a password by default",
                "New share links start with a password field filled in.",
                true,
                "features.md#share-links"
            ),
            Toggles(
                "Nasha:Share:DefaultContent",
                Privacy,
                "Share links",
                "What a new link shows",
                "The starting choices when you make a link for a follower.",
                "features.md#share-links",
                [
                    ("Live position", false),
                    ("Track", false),
                    ("Conditions", true),
                    ("Photos", true),
                ]
            ),
            Action(
                "Nasha:Share:Manage",
                Privacy,
                "Share links",
                "Existing links",
                "See, revoke and read the use log of every link. Every use is logged.",
                "Manage links",
                "features.md#share-links"
            ),
            Bool(
                "Nasha:Cameras:OnlyUnderway",
                Privacy,
                "Cameras",
                "Public cameras only while underway",
                "Hide public streams at anchor and in marinas.",
                true,
                "features.md#cameras"
            ),
            Bool(
                "Nasha:Cameras:DelayedSnapshots",
                Privacy,
                "Cameras",
                "Delayed snapshots instead of live video",
                "Public viewers get still images, never live video.",
                true,
                "features.md#cameras"
            ),
            Int(
                "Nasha:Cameras:MaxPublicViewers",
                Privacy,
                "Cameras",
                "Most public viewers at once",
                "Above this, viewers get snapshots.",
                25,
                "viewers",
                1,
                500,
                "features.md#cameras"
            ),
            Int(
                "Nasha:Cameras:MonthlyCapGb",
                Privacy,
                "Cameras",
                "Monthly data cap for public video",
                "Once reached, public viewers get snapshots only.",
                100,
                "GB",
                1,
                2000,
                "features.md#cameras"
            ),
            Choice(
                "Nasha:Cameras:PublicResolution",
                Privacy,
                "Cameras",
                "Public resolution",
                "Lower than what the crew sees.",
                ["480p", "720p", "1080p"],
                "720p",
                "features.md#cameras"
            ),
            Duration(
                "Nasha:Cameras:SnapshotMinutes",
                Privacy,
                "Cameras",
                "Snapshot every",
                "How often the boat sends a still, even with video off.",
                10,
                "minutes",
                1,
                120,
                "features.md#cameras"
            ),
            Bool(
                "Nasha:Cameras:YouTubeLive",
                Privacy,
                "Cameras",
                "Public streams on YouTube Live",
                "Embedded with no cookies. Crew and Private streams never go there.",
                false,
                "features.md#cameras"
            ),
            // ---- Map and tracking
            Make(
                SettingKeys.BasemapTilesFile,
                Map,
                "Basemap",
                "Basemap file in use",
                "The dated map file the map loads. Pick one of the maptiles files in the basemap container.",
                SettingType.Choice,
                JsonValue.Create(string.Empty),
                "docs/architecture/mapping/basemap-and-places.md; settings/settings.md section 4",
                false,
                true,
                false,
                ["pmtiles", "maptiles", "protomaps"]
            ) with
            {
                Choices = [string.Empty],
                ChoiceSource = BasemapTilesChoiceSource,
                Pattern = DatedFiles.PatternFor(DatedFiles.MapTilesPrefix),
                PatternMessage =
                    "A map file is named maptiles-yyyymmdd.pmtiles.",
            },
            Make(
                SettingKeys.PlacesGeoNamesFile,
                Map,
                "Basemap",
                "GeoNames file in use",
                "The dated GeoNames place file used to give each stay its country. Pick one of the geonames files in the basemap container.",
                SettingType.Choice,
                JsonValue.Create(string.Empty),
                "docs/architecture/mapping/basemap-and-places.md; basemap-and-places.md#dated-map-files",
                false,
                true,
                false,
                ["pmtiles", "geonames", "places", "country"]
            ) with
            {
                Choices = [string.Empty],
                ChoiceSource = GeoNamesChoiceSource,
                Pattern = DatedFiles.PatternFor(DatedFiles.GeoNamesPrefix),
                PatternMessage =
                    "A GeoNames file is named geonames-yyyymmdd.pmtiles.",
                Companions =
                [
                    SettingKeys.BasemapGeoNamesPublic,
                    SettingKeys.BasemapGeoNamesPrivate,
                ],
            },
            Make(
                SettingKeys.BasemapSeamapFile,
                Map,
                "Basemap",
                "Seamap file in use",
                "The dated Seamap seamark file (buoys, beacons, lights, hazards). Pick one of the seamap files in the basemap container. With none chosen the seamarks are simply not available.",
                SettingType.Choice,
                JsonValue.Create(string.Empty),
                "docs/architecture/mapping/basemap-and-places.md; basemap-and-places.md#kinds",
                false,
                true,
                false,
                ["pmtiles", "seamap", "seamarks", "chart"]
            ) with
            {
                Choices = [string.Empty],
                ChoiceSource = SeamapChoiceSource,
                Pattern = DatedFiles.PatternFor(DatedFiles.SeamapPrefix),
                PatternMessage =
                    "A Seamap file is named seamap-yyyymmdd.pmtiles.",
                Companions =
                [
                    SettingKeys.BasemapSeamapPublic,
                    SettingKeys.BasemapSeamapPrivate,
                ],
            },
            MapSwitch(
                SettingKeys.BasemapGeoNamesPublic,
                "Public",
                "Draw GeoNames places on the public map",
                "Draws place dots and names on the public map from zoom 11. A display switch only: it hides and protects nothing. It does nothing until a GeoNames file is chosen above."
            ),
            MapSwitch(
                SettingKeys.BasemapGeoNamesPrivate,
                "Private",
                "Draw GeoNames places on the private map",
                "The same for the crew and Owner map. A display switch only. It does nothing until a GeoNames file is chosen above."
            ),
            MapSwitch(
                SettingKeys.BasemapSeamapPublic,
                "Public",
                "Draw Seamap seamarks on the public map",
                "Draws buoys, beacons, lights and hazards on the public map. A display switch only: it hides and protects nothing. It does nothing until a Seamap file is chosen above."
            ),
            MapSwitch(
                SettingKeys.BasemapSeamapPrivate,
                "Private",
                "Draw Seamap seamarks on the private map",
                "The same for the crew and Owner map. A display switch only. It does nothing until a Seamap file is chosen above."
            ),
            Num(
                SegmentOptions.SectionName + ":GapHours",
                Map,
                "Legs and stays",
                "Gap between GPS fixes",
                "A silence longer than this between two GPS fixes counts as a gap; a gap never ends a leg or stay by itself. Fractions are allowed. The average speed across a gap says whether the boat sat still (the GPS fix before it is stopped) or was under way untracked (it is moving); the GPS fix after the gap is judged on its own speed, and a stay's time runs to it after a sat-still gap. A leg shares its first or last GPS fix with the neighbouring stay only when no gap lies between them. A change shows in the stored legs and stays after a Rebuild; a normal run applies it only from the newest segment on.",
                (decimal)SegmentOptions.DefaultGapHours,
                "hours",
                (decimal)SegmentOptions.MinGapHours,
                (decimal)SegmentOptions.MaxGapHours,
                "tracking/gps-fix-processing.md section 5.3; SegmentOptions.GapHours",
                provisional: false,
                wired: true
            ),
            Num(
                SegmentOptions.SectionName + ":StayDiameterM",
                Map,
                "Legs and stays",
                "Stay diameter",
                "Twice the anchor scope plus margin for GPS error. A change shows in the stored legs and stays after a Rebuild; a normal run applies it only from the newest segment on.",
                (decimal)SegmentOptions.DefaultStayDiameterM,
                "metres",
                (decimal)SegmentOptions.MinStayDiameterM,
                (decimal)SegmentOptions.MaxStayDiameterM,
                "tracking/gps-fix-processing.md section 5.3; SegmentOptions.StayDiameterM",
                provisional: false,
                wired: true
            ),
            Duration(
                SegmentOptions.SectionName + ":StayMinMinutes",
                Map,
                "Legs and stays",
                "Shortest stay",
                "The least time a stop must last to be a stay candidate. It is a stay only if it also spans a midnight in the boat time zone; otherwise it is a pause inside the leg. A change shows in the stored legs and stays after a Rebuild; a normal run applies it only from the newest segment on.",
                SegmentOptions.DefaultStayMinMinutes,
                "minutes",
                SegmentOptions.MinStayMinutes,
                SegmentOptions.MaxStayMinutes,
                "tracking/gps-fix-processing.md section 5.3; SegmentOptions.StayMinMinutes",
                provisional: false,
                wired: true
            ),
            Num(
                SegmentOptions.SectionName + ":MovingSpeedKn",
                Map,
                "Legs and stays",
                "Moving speed",
                "Faster than this over ground counts as underway. A change shows in the stored legs and stays after a Rebuild; a normal run applies it only from the newest segment on.",
                (decimal)SegmentOptions.DefaultMovingSpeedKn,
                "knots",
                (decimal)SegmentOptions.MinMovingSpeedKn,
                (decimal)SegmentOptions.MaxMovingSpeedKn,
                "tracking/gps-fix-processing.md section 5.3; SegmentOptions.MovingSpeedKn",
                provisional: false,
                wired: true
            ),
            Duration(
                SegmentOptions.SectionName + ":MovingMinutes",
                Map,
                "Legs and stays",
                "Time to change state",
                "Moving or stopping must last this long before a leg starts or ends, so a brief dip or spike splits nothing. A change shows in the stored legs and stays after a Rebuild; a normal run applies it only from the newest segment on.",
                SegmentOptions.DefaultMovingMinutes,
                "minutes",
                SegmentOptions.MinMovingMinutes,
                SegmentOptions.MaxMovingMinutes,
                "tracking/gps-fix-processing.md section 5.3; SegmentOptions.MovingMinutes",
                provisional: false,
                wired: true
            ),
            Num(
                SegmentOptions.SectionName + ":MaxPlausibleSpeedKn",
                Map,
                "Legs and stays",
                "Speed gate",
                "A GPS fix that implies a faster move than this from the last good GPS fix is dropped as a GPS jump. A change shows in the stored legs and stays after a Rebuild; a normal run applies it only from the newest segment on.",
                (decimal)SegmentOptions.DefaultMaxPlausibleSpeedKn,
                "knots",
                (decimal)SegmentOptions.MinPlausibleSpeedKn,
                (decimal)SegmentOptions.MaxPlausibleSpeedKnLimit,
                "tracking/gps-fix-processing.md section 5.3; SegmentOptions.MaxPlausibleSpeedKn",
                provisional: false,
                wired: true
            ),
            Int(
                SegmentOptions.SectionName + ":MinLegGpsFixes",
                Map,
                "Legs and stays",
                "Fewest GPS fixes in a leg",
                "A leg with fewer GPS fixes is dropped and counted, not stored. A change shows in the stored legs and stays after a Rebuild; a normal run applies it only from the newest segment on.",
                SegmentOptions.DefaultMinLegGpsFixes,
                "GPS fixes",
                SegmentOptions.MinMinLegGpsFixes,
                SegmentOptions.MaxMinLegGpsFixes,
                "tracking/gps-fix-processing.md section 5.3; SegmentOptions.MinLegGpsFixes",
                provisional: false
            ) with
            {
                Wired = true,
            },
            Int(
                SegmentOptions.SectionName + ":LaidUpNights",
                Map,
                "Legs and stays",
                "Nights for a Laid up stay",
                "A stay with this many nights or more is marked Laid up and hidden from the public until you show it; its nights count in no night counter. A change shows in the stored stays after a Rebuild; a normal run applies it only from the newest segment on.",
                SegmentOptions.DefaultLaidUpNights,
                "nights",
                SegmentOptions.MinLaidUpNights,
                SegmentOptions.MaxLaidUpNights,
                "open item #123; SegmentOptions.LaidUpNights",
                provisional: false
            ) with
            {
                Wired = true,
            },
            Duration(
                SegmentOptions.SectionName + ":ApiMaxRangeDays",
                Map,
                "Legs and stays",
                "Widest segments range",
                "The longest range one request for segments may ask for; a request with no range reads the whole log and is not held to it.",
                SegmentOptions.DefaultApiMaxRangeDays,
                "days",
                SegmentOptions.MinApiRangeDays,
                SegmentOptions.MaxApiRangeDays,
                "D0; SegmentOptions.ApiMaxRangeDays",
                provisional: false,
                wired: true
            ),
            Int(
                SegmentOptions.SectionName + ":ApiMaxSegments",
                Map,
                "Legs and stays",
                "Most segments loaded in all",
                "The most segments the Where we are page loads in all, a page at a time, newest first; older ones are then not shown. A range asked for above this is refused.",
                SegmentOptions.DefaultApiMaxSegments,
                "segments",
                SegmentOptions.MinApiMaxSegments,
                SegmentOptions.MaxApiMaxSegments,
                "D0; SegmentOptions.ApiMaxSegments",
                provisional: false
            ) with
            {
                Wired = true,
            },
            Action(
                "Nasha:Tracking:ProcessNow",
                Map,
                "Processing",
                "Process positions",
                "Brings the legs and stays, the public passages and the lifetime stats up to date from the stored positions: it queues a run that starts at once, and the card shows when it is done. New positions are also processed on their own a few minutes after they arrive, so use this after fixing a track or changing a setting on this page. Rebuild throws away every stored leg and stay and works them out again with the current settings.",
                "Process positions",
                "D8; ProcessApi"
            ) with
            {
                Wired = true,
                Keywords =
                [
                    "process",
                    "rebuild",
                    "recalculate",
                    "stats",
                    "legs",
                    "stays",
                    "passages",
                    "positions",
                ],
            },
            Duration(
                ProcessOptions.SectionName + ":DelayMinutes",
                Map,
                "Processing",
                "Wait after new positions",
                "How long to wait after new positions arrive before the log is rebuilt. A longer wait means fewer runs while the boat is moving.",
                ProcessOptions.DefaultDelayMinutes,
                "minutes",
                ProcessOptions.MinDelayMinutes,
                ProcessOptions.MaxDelayMinutes,
                "D8; ProcessOptions.DelayMinutes",
                provisional: false,
                wired: true
            ),
            Duration(
                ProcessOptions.SectionName + ":RunLeaseMinutes",
                Map,
                "Processing",
                "How long a run may hold the lock",
                "A run that stops without finishing blocks the next one for this long, then the next run takes over.",
                ProcessOptions.DefaultRunLeaseMinutes,
                "minutes",
                ProcessOptions.MinRunLeaseMinutes,
                ProcessOptions.MaxRunLeaseMinutes,
                "D8; ProcessOptions.RunLeaseMinutes",
                provisional: false,
                wired: true
            ),
            Duration(
                ProcessOptions.SectionName + ":RunBudgetSeconds",
                Map,
                "Processing",
                "Time one run may use",
                "A run stops between steps when this much time has passed. The hosting limit is 10 minutes, so the most is 9 minutes; a longer run is cut off.",
                ProcessOptions.DefaultRunBudgetSeconds,
                "seconds",
                ProcessOptions.MinRunBudgetSeconds,
                ProcessOptions.MaxRunBudgetSeconds,
                "D8; ProcessOptions.RunBudgetSeconds",
                provisional: false,
                wired: true
            ),
            Duration(
                ProcessOptions.SectionName + ":QueueStopMarginSeconds",
                Map,
                "Processing",
                "Stop this long before the time limit",
                "Processing works through the GPS fixes in pieces and stops this many seconds before the time one run may use, after writing what it has finished. A run from new GPS fixes then queues the rest by itself; the Process button asks you to press it again.",
                ProcessOptions.DefaultQueueStopMarginSeconds,
                "seconds",
                ProcessOptions.MinQueueStopMarginSeconds,
                ProcessOptions.MaxQueueStopMarginSeconds,
                "D8; ProcessOptions.QueueStopMarginSeconds",
                provisional: false,
                wired: true
            ),
            Duration(
                "Nasha:Tracking:PollMinutes",
                Map,
                "Tracks",
                "Check the Garmin feed every",
                "How often the server asks for new GPS fixes.",
                10,
                "minutes",
                1,
                60,
                "tracking/position-data.md section 10 (inReach poller)"
            ),
            Duration(
                "Nasha:Tracking:FastStoreDays",
                Map,
                "Tracks",
                "Keep GPS fixes in the fast store for",
                "Not used yet. GPS fixes are kept in the fast store without an expiry until the daily archive exists; this will then say how long they stay there before only the archive holds them.",
                60,
                "days",
                30,
                90,
                "tracking/position-data.md section 4; tracking/position-data.md section 10 (archive)"
            ),
            Make(
                SettingKeys.StatsSince,
                Map,
                "Lifetime stats",
                "Count lifetime stats from",
                "Miles, nights and countries start on this date.",
                SettingType.Instant,
                JsonValue.Create(
                    LifetimeStatsOptions.DefaultSince.UtcDateTime.ToString(
                        "yyyy-MM-dd'T'HH:mm:ss'Z'",
                        CultureInfo.InvariantCulture
                    )
                ),
                "tracking/gps-fix-processing.md section 7 and tracking/gps-fix-serving.md section 6; LifetimeStatsOptions.Since",
                false,
                true,
                false,
                null
            ),
            Bool(
                "Nasha:Map:TimelapseOverlays",
                Map,
                "Lifetime stats",
                "Timelapse overlays",
                "Show boat speed and wind on timelapse by default.",
                false,
                "tracking/timelapse.md section 1"
            ),
            // ---- Projects
            Strings(
                LogbookOptions.SectionName + ":Categories",
                Projects,
                "Categories",
                "Project categories",
                "The list people pick from. \"Imported\" is kept for imported projects.",
                LogbookOptions.DefaultCategories,
                "LogbookOptions.Categories; logbook/logbook.md section 1",
                provisional: false
            ),
            Toggles(
                LogbookOptions.SectionName + ":AssignableRoles",
                Projects,
                "People",
                "Who can be assigned tasks",
                "Roles whose members appear in the assignee list.",
                "LogbookOptions.AssignableRoles; people/people.md section 1",
                LogbookOptions
                    .DefaultAssignableRoles.Select(role => (role, true))
                    .ToArray(),
                provisional: false
            ),
            Int(
                LogbookOptions.SectionName + ":PlannedPageSize",
                Projects,
                "List sizes",
                "Planned section page size",
                "Projects shown before \"Load more\".",
                LogbookOptions.DefaultPageSize,
                "projects",
                1,
                100,
                "LogbookOptions.PlannedPageSize",
                provisional: false
            ),
            Int(
                LogbookOptions.SectionName + ":CompletedPageSize",
                Projects,
                "List sizes",
                "Completed section page size",
                "Projects shown before \"Load more\".",
                LogbookOptions.DefaultPageSize,
                "projects",
                1,
                100,
                "LogbookOptions.CompletedPageSize",
                provisional: false
            ),
            Int(
                LogbookOptions.SectionName + ":OpenSectionLimit",
                Projects,
                "List sizes",
                "Open section limit",
                "The most open projects shown in one pane.",
                200,
                "projects",
                10,
                1000,
                "LogbookOptions.OpenSectionLimit",
                provisional: false
            ),
            Int(
                LogbookOptions.SectionName + ":MaxPageSize",
                Projects,
                "List sizes",
                "Largest page a request can ask for",
                "A safety cap on any page of projects.",
                100,
                "projects",
                10,
                1000,
                "LogbookOptions.MaxPageSize",
                provisional: false
            ),
            Choice(
                "Nasha:Maintenance:DueBy",
                Projects,
                "Maintenance",
                "A task is due",
                "By date, by engine hours, or whichever comes first. Tracked per engine.",
                ["Date", "Engine hours", "Whichever first"],
                "Whichever first",
                "features.md#maintenance-and-safety-expiry"
            ),
            Duration(
                "Nasha:Maintenance:RemindDays",
                Projects,
                "Maintenance",
                "Remind me before a task is due",
                "How far ahead the Records alert fires.",
                14,
                "days",
                1,
                90,
                "features.md#maintenance-and-safety-expiry; notify/alarms.md section 4 Records"
            ),
            // ---- Media
            Duration(
                MediaOptions.SectionName + ":UploadUrlMinutes",
                Media,
                "Links",
                "Upload link lifetime",
                "How long a photo or PDF upload link works. A dropped upload resumes within it.",
                30,
                "minutes",
                1,
                120,
                "MediaOptions.UploadUrlMinutes; docs/architecture/common/storage.md section 2",
                provisional: false
            ),
            Duration(
                MediaOptions.SectionName + ":ReadUrlMinutes",
                Media,
                "Links",
                "Read link lifetime",
                "How long a link to view a photo or PDF works.",
                3,
                "minutes",
                1,
                60,
                "MediaOptions.ReadUrlMinutes",
                provisional: false
            ),
            Int(
                MediaOptions.SectionName + ":BlockSizeBytes",
                Media,
                "Uploads",
                "Upload block size",
                "The size of each piece a large file goes up in.",
                4 * 1024 * 1024,
                "bytes",
                256 * 1024,
                16 * 1024 * 1024,
                "MediaOptions.BlockSizeBytes",
                provisional: false
            ),
            Duration(
                MediaOptions.SectionName + ":StalePendingHours",
                Media,
                "Uploads",
                "Clean up unfinished uploads after",
                "A started upload older than this is removed.",
                24,
                "hours",
                1,
                168,
                "MediaOptions.StalePendingHours",
                provisional: false
            ),
            Int(
                MediaOptions.SectionName + ":MaxPhotoBytes",
                Media,
                "Limits",
                "Largest photo",
                "The largest photo the server accepts for a new upload. Photos already attached stay valid. The browser shrinks every photo under this before it goes up.",
                1_000_000,
                "bytes",
                200_000,
                5_000_000,
                "MediaOptions.MaxPhotoBytes",
                provisional: false
            ),
            Int(
                MediaOptions.SectionName + ":MaxPdfMiB",
                Media,
                "Limits",
                "Largest PDF",
                "The largest PDF the server accepts for a new upload. PDFs already attached stay valid. Manuals can run to tens of MiB.",
                50,
                "MiB",
                5,
                200,
                "MediaOptions.MaxPdfMiB",
                provisional: false
            ),
            Int(
                MediaOptions.SectionName + ":PhotoLongEdgePx",
                Media,
                "Limits",
                "Photo long edge",
                "The first size the browser tries when it shrinks a photo: its longest side is scaled to this many pixels, and it steps down to smaller sizes until the photo is under the largest photo. The browser reads it when a note form opens. The server does no image processing and does not check it.",
                MediaLimits.DefaultPhotoLongEdgePx,
                "px",
                MediaLimits.MinPhotoLongEdgePx,
                MediaLimits.CeilingPhotoLongEdgePx,
                "MediaOptions.PhotoLongEdgePx; logbook/photos-and-attachments.md sections 1 and 2",
                provisional: false
            ),
            // ---- People and access
            // Roles and sign-up stay in Entra: read-only here, no write path, no
            // "Coming soon" toggle.
            EntraRow(
                Link(
                    "Nasha:People:Roles",
                    People,
                    "Roles",
                    "Roles",
                    EntraHelp,
                    "Open Entra admin center",
                    "common/security.md section 1 and people/people.md section 2"
                )
            ),
            EntraRow(
                Make(
                    SettingKeys.PeopleRoleList,
                    People,
                    "Roles",
                    "Who has which role",
                    EntraHelp,
                    SettingType.List,
                    new JsonArray(),
                    "people/people.md sections 1 and 2; common/security.md section 1",
                    false,
                    false,
                    false,
                    ["people", "roles", "owner", "editor", "crew"]
                ) with
                {
                    Kind = SettingKind.Fact,
                }
            ),
            EntraRow(
                Fact(
                    "Nasha:People:SignupWindow",
                    People,
                    "Sign-up",
                    "Sign-up window",
                    EntraHelp,
                    "Managed in Entra",
                    "people/people.md section 2"
                )
            ),
            Strings(
                "Nasha:People:Invitations",
                People,
                "Invitations",
                "Invitations",
                "Invite a person and choose their role.",
                [],
                "settings/settings.md section 1; features.md#crew-onboarding-and-sensitive-data",
                itemPattern: Email
            ),
            Bool(
                "Nasha:People:CrewAccessByDates",
                People,
                "Crew",
                "Crew access follows dates aboard",
                "Crew access switches on for their dates and off afterwards.",
                true,
                "features.md#crew-onboarding-and-sensitive-data"
            ),
            Action(
                "Nasha:People:AuditLog",
                People,
                "Audit",
                "Audit log",
                "Every edit, command, device change and role change.",
                "Open audit log",
                "common/storage.md section 2"
            ),
            // ---- Alerts and devices
            Alarm(
                Strings(
                    SettingKeys.AlertRecipients,
                    Alerts,
                    "Who is alerted",
                    "Alarm recipients, in order",
                    "People who have subscribed to Pushover alarms, first to last. Change the list on the Who is alerted card. Every change is confirmed and written to the audit log.",
                    [],
                    "notify/alarms.md section 3; open question 8",
                    provisional: false,
                    itemPattern: PersonId
                ) with
                {
                    MaxItems = 5,
                    MinItems = 1,
                }
            ),
            Alarm(
                Text(
                    SettingKeys.AlertPushoverSubscriptionUrl,
                    Alerts,
                    "Who is alerted",
                    "Pushover subscription address",
                    "The address Pushover gave this site's alarm app, which people use to subscribe. Without it nobody can subscribe. Every change is confirmed and written to the audit log.",
                    string.Empty,
                    "notify/alarm-delivery.md section 6; open item 40",
                    provisional: false,
                    maxLength: 120,
                    allowEmpty: true,
                    pattern: PushoverSubscriptions.UrlPattern,
                    patternMessage: "Use the address Pushover gave you, like https://pushover.net/subscribe/NameAbc-123xyz.",
                    keywords: ["pushover", "subscribe", "subscription"]
                )
            ),
            Alarm(
                Duration(
                    SettingKeys.AlertEscalateMinutes,
                    Alerts,
                    "Who is alerted",
                    "Escalate if not acknowledged within",
                    "Then the next person on the list is alerted.",
                    10,
                    "minutes",
                    1,
                    60,
                    "notify/alarms.md section 3"
                )
            ),
            Fact(
                "Nasha:Alerts:Delivery",
                Alerts,
                "Who is alerted",
                "Delivery",
                "Alarms go out by Pushover at emergency priority, to the phones of the people on the list. An informational email also goes to anyone with an alert email. Browser notifications are never relied on.",
                "Pushover, emergency",
                "CLAUDE.md alarms"
            ),
            Bool(
                "Nasha:Alerts:WeeklyTest",
                Alerts,
                "Test alarm",
                "Weekly test alarm",
                "A test goes to everyone and must be acknowledged. If nobody does, that is its own alert.",
                true,
                "notify/alarm-delivery.md section 10"
            ),
            Action(
                "Nasha:Alerts:SendTest",
                Alerts,
                "Test alarm",
                "Send a test alarm now",
                "Goes to every recipient.",
                "Send test",
                "notify/alarm-delivery.md section 10"
            ),
            Bool(
                "Nasha:Alerts:QuietHours",
                Alerts,
                "Quiet hours",
                "Quiet hours for low-priority alarms",
                "Never applies to safety alarms.",
                true,
                "notify/alarms.md section 3"
            ),
            Text(
                "Nasha:Alerts:QuietFrom",
                Alerts,
                "Quiet hours",
                "Quiet from",
                "In the boat's time zone (HH:mm).",
                "22:00",
                "notify/alarms.md section 3",
                pattern: HoursMinutes,
                patternMessage: "Use 24-hour HH:mm.",
                maxLength: 5
            ),
            Text(
                "Nasha:Alerts:QuietUntil",
                Alerts,
                "Quiet hours",
                "Quiet until",
                "In the boat's time zone (HH:mm).",
                "07:00",
                "notify/alarms.md section 3",
                pattern: HoursMinutes,
                patternMessage: "Use 24-hour HH:mm.",
                maxLength: 5
            ),
            Alarm(
                Duration(
                    SettingKeys.AlertSilentMinutes,
                    Alerts,
                    "Thresholds",
                    "Boat gone silent after",
                    "No check-in for this long raises the Link alarm.",
                    30,
                    "minutes",
                    5,
                    240,
                    "notify/alarms.md section 4 Link"
                )
            ),
            Alarm(
                Num(
                    SettingKeys.AlertWindKnots,
                    Alerts,
                    "Thresholds",
                    "Wind above",
                    "Conditions alarm.",
                    30m,
                    "knots",
                    5m,
                    80m,
                    "notify/alarms.md section 4 Conditions"
                )
            ),
            Alarm(
                Num(
                    SettingKeys.AlertHeelDegrees,
                    Alerts,
                    "Thresholds",
                    "Heel above",
                    "Conditions alarm.",
                    20m,
                    "degrees",
                    5m,
                    45m,
                    "notify/alarms.md section 4 Conditions"
                )
            ),
            Alarm(
                Int(
                    SettingKeys.AlertBilgeRunsPerHour,
                    Alerts,
                    "Thresholds",
                    "Bilge pump runs more than",
                    "Runs per hour before the Bilge alarm.",
                    6,
                    "per hour",
                    1,
                    60,
                    "notify/alarms.md section 4 Bilge"
                )
            ),
            Alarm(
                Int(
                    SettingKeys.AlertBatteryLowPercent,
                    Alerts,
                    "Thresholds",
                    "Battery low below",
                    "House bank charge.",
                    30,
                    "%",
                    5,
                    80,
                    "notify/alarms.md section 4 Power"
                )
            ),
            Alarm(
                Num(
                    SettingKeys.AlertFridgeMaxCelsius,
                    Alerts,
                    "Thresholds",
                    "Fridge warmer than",
                    "Fridge or freezer temperature alarm.",
                    8m,
                    "°C",
                    0m,
                    20m,
                    "notify/alarms.md section 4 Conditions"
                )
            ),
            Alarm(
                Duration(
                    SettingKeys.AlertClearGapMinutes,
                    Alerts,
                    "Thresholds",
                    "Gap before an alarm can clear",
                    "Stops an alarm flickering on and off.",
                    5,
                    "minutes",
                    1,
                    60,
                    "notify/alarms.md section 3"
                )
            ),
            Fact(
                "Nasha:Alerts:AnchorRadius",
                Alerts,
                "Thresholds",
                "Anchor watch radius",
                "Set on the boat's own screen, shown here for reference.",
                "Set on the boat",
                "boat/boat-checkin.md section 1; notify/alarms.md section 5"
            ),
            Choice(
                "Nasha:Alerts:FloatPlanLookout",
                Alerts,
                "Passages",
                "Float plan Lookout",
                "Who is alerted if the boat has not arrived by the plan plus the margin.",
                ["Second recipient", "Third recipient"],
                "Second recipient",
                "notify/alarms.md section 5; open question 8"
            ),
            Duration(
                "Nasha:Alerts:FloatPlanMarginMinutes",
                Alerts,
                "Passages",
                "Float plan margin",
                "Extra time after the expected arrival.",
                60,
                "minutes",
                15,
                720,
                "notify/alarms.md section 5"
            ),
            Duration(
                "Nasha:Alerts:OfflineOnPurposeHours",
                Alerts,
                "Passages",
                "Offline on purpose, default",
                "How long \"offline on purpose\" hushes the silent alarm. Can be snoozed.",
                8,
                "hours",
                1,
                24,
                "notify/alarms.md section 4"
            ),
            Strings(
                "Nasha:Alerts:Devices",
                Alerts,
                "Boat devices",
                "Devices allowed to check in",
                "Only these can send data and receive commands. Revoking one takes effect at once.",
                [],
                "boat/boat-checkin.md section 2; boat/boat-checkin.md section 2; settings/settings.md section 1"
            ),
            // ---- Advanced
            Duration(
                "Nasha:PublicFiles:Containers:basemap:TokenLifetimeMinutes",
                Advanced,
                "Map tokens",
                "Token lifetime",
                "How long a map token works. Longer means fewer renewals; it must be longer than the renewal margin.",
                60,
                "minutes",
                5,
                1440,
                "docs/architecture/site/public-files.md section 3",
                provisional: false
            ),
            Duration(
                "Nasha:PublicFiles:Containers:basemap:RenewalMarginMinutes",
                Advanced,
                "Map tokens",
                "Renewal margin",
                "The page renews its map token this long before it ends.",
                15,
                "minutes",
                1,
                60,
                "docs/architecture/site/public-files.md section 3",
                provisional: false
            ),
            Int(
                "Nasha:PublicFiles:Containers:basemap:RateLimitPerMinute",
                Advanced,
                "Map tokens",
                "Token rate limit",
                "Requests per minute from one address before it is refused.",
                60,
                "per minute per IP",
                5,
                600,
                "docs/architecture/site/public-files.md section 3",
                provisional: false
            ),
            Duration(
                "Nasha:PublicFiles:Containers:site:TokenLifetimeMinutes",
                Advanced,
                "Site files tokens",
                "Token lifetime",
                "How long a site files token works. Longer means fewer renewals; it must be longer than the renewal margin.",
                60,
                "minutes",
                5,
                1440,
                "docs/architecture/site/public-files.md section 3",
                provisional: false
            ),
            Duration(
                "Nasha:PublicFiles:Containers:site:RenewalMarginMinutes",
                Advanced,
                "Site files tokens",
                "Renewal margin",
                "The page renews its site files token this long before it ends.",
                15,
                "minutes",
                1,
                60,
                "docs/architecture/site/public-files.md section 3",
                provisional: false
            ),
            Int(
                "Nasha:PublicFiles:Containers:site:RateLimitPerMinute",
                Advanced,
                "Site files tokens",
                "Token rate limit",
                "Requests per minute from one address before it is refused.",
                60,
                "per minute per IP",
                5,
                600,
                "docs/architecture/site/public-files.md section 3",
                provisional: false
            ),
            Int(
                "Nasha:Logbook:LatestNotes",
                Advanced,
                "Site limits",
                "Newest notes on a project",
                "Notes shown before \"Show older notes\".",
                LogbookOptions.DefaultLatestNotes,
                "notes",
                LogbookOptions.MinLatestNotes,
                LogbookOptions.MaxLatestNotes,
                "docs/architecture/logbook/logbook.md section 9 latestNotes",
                provisional: false
            ),
            Int(
                "Nasha:Site:PublicRateLimitPerMinute",
                Advanced,
                "Site limits",
                "Rate limit on public pages",
                "Protects the site from floods of requests.",
                SiteOptions.DefaultPublicRateLimitPerMinute,
                "per minute per IP",
                SiteOptions.MinPublicRateLimitPerMinute,
                SiteOptions.MaxPublicRateLimitPerMinute,
                "common/observability.md section 4",
                provisional: false
            ),
            Action(
                "Nasha:Data:Export",
                Advanced,
                "Data",
                "Export everything",
                "A download of all logbook data you can read.",
                "Export",
                "site/site-plumbing.md section 5"
            ),
            Action(
                "Nasha:Data:Reset",
                Advanced,
                "Data",
                "Reset settings to defaults",
                "Puts every value on this page back. Asks to confirm first.",
                "Reset…",
                "new"
            ),
            // ---- About (the API fills in Version, Build and Environment)
            Fact(
                "Nasha:About:Version",
                About,
                "This build",
                "Version",
                "The site and API release.",
                "unknown",
                "build info"
            ),
            Fact(
                "Nasha:About:Build",
                About,
                "This build",
                "Build",
                "The commit this was built from.",
                "unknown",
                "build info"
            ),
            Fact(
                "Nasha:About:Environment",
                About,
                "This build",
                "Environment",
                "Where this is running.",
                "unknown",
                "NashaOptions.Environment"
            ),
            Fact(
                "Nasha:About:FunctionsMemory",
                About,
                "How it is set up",
                "Functions memory",
                "One instance on Flex Consumption.",
                "2048 MB",
                "Infra/modules/functionApp.bicep instanceMemoryMB"
            ),
            Fact(
                "Nasha:About:FunctionsConcurrency",
                About,
                "How it is set up",
                "Functions concurrency",
                "Requests one instance handles at once.",
                "16",
                "docs/architecture/site/site-design.md section 8"
            ),
            Fact(
                "Nasha:About:CosmosThroughput",
                About,
                "How it is set up",
                "Cosmos throughput",
                "Shared by the logbook and telemetry containers.",
                "1000 RU/s",
                "Infra/modules/cosmos.bicep freeTierThroughput"
            ),
            Fact(
                "Nasha:About:MonthlyBudget",
                About,
                "How it is set up",
                "Monthly budget",
                "The Visual Studio credit. Changed in Bicep, not here.",
                "$150",
                "Infra/main.bicep budgetAmount"
            ),
            Fact(
                "Nasha:About:EgressAlert",
                About,
                "How it is set up",
                "Egress alert",
                "Blob egress a day that raises an alert.",
                "20 GB a day",
                "Infra/main.bicep egressAlertGb"
            ),
            Fact(
                "Nasha:About:AzureRegion",
                About,
                "How it is set up",
                "Azure region",
                "Everything runs in one resource group.",
                "East US 2",
                "tech-stack §6"
            ),
        ];

    // Read-only for the Owner and Editor: shown from what Entra and the sign-in
    // records say, never saved from here.
    private static SettingDefinition EntraRow(SettingDefinition setting) =>
        setting with
        {
            ReadOnly = true,
            ReadRole = Role.Editor,
        };

    // Alarm thresholds and recipients: editing needs confirm, and the audit
    // entry says so (CLAUDE.md: never weaken an alarm silently). Recipients and
    // the escalation time are Wired (the test alarm reads them); the other
    // thresholds are not until the alarm sources read them
    // (SettingsCatalogFacts lists the consumer of every wired key). Recipients
    // need at least one entry: reading them unset or invalid throws
    // SettingsSnapshot.Effective's InvalidOperationException (key name only).
    private static SettingDefinition Alarm(SettingDefinition setting) =>
        setting with
        {
            Confirmation = SettingConfirmation.Always,
            Sensitive = true,
        };

    private static SettingDefinition Make(
        string key,
        SettingCategory category,
        string section,
        string label,
        string help,
        SettingType type,
        JsonNode? defaultValue,
        string source,
        bool provisional,
        bool wired,
        bool publishes,
        string[]? keywords
    ) =>
        new(key, category, section, label, help, type)
        {
            Default = defaultValue,
            Source = source,
            Provisional = provisional,
            Wired = wired,
            Publishes = publishes,
            Keywords = keywords ?? [],
        };

    private static SettingDefinition Bool(
        string key,
        SettingCategory cat,
        string section,
        string label,
        string help,
        bool value,
        string source,
        bool provisional = true
    ) =>
        Make(
            key,
            cat,
            section,
            label,
            help,
            SettingType.Bool,
            JsonValue.Create(value),
            source,
            provisional,
            false,
            false,
            null
        );

    // Off by default; published to the public site answer as a display switch.
    private static SettingDefinition MapSwitch(
        string key,
        string companionLabel,
        string label,
        string help
    ) =>
        Make(
            key,
            Map,
            "Basemap",
            label,
            help,
            SettingType.Bool,
            JsonValue.Create(false),
            "docs/architecture/site/public-site-values.md; basemap-and-places.md#kinds",
            false,
            true,
            true,
            ["map", "places", "seamarks"]
        ) with
        {
            CompanionLabel = companionLabel,
        };

    private static SettingDefinition Int(
        string key,
        SettingCategory cat,
        string section,
        string label,
        string help,
        int value,
        string unit,
        int min,
        int max,
        string source,
        bool provisional = true
    ) =>
        Make(
            key,
            cat,
            section,
            label,
            help,
            SettingType.Int,
            JsonValue.Create(value),
            source,
            provisional,
            false,
            false,
            null
        ) with
        {
            Unit = unit,
            Min = min,
            Max = max,
        };

    private static SettingDefinition Duration(
        string key,
        SettingCategory cat,
        string section,
        string label,
        string help,
        int value,
        string unit,
        int min,
        int max,
        string source,
        bool provisional = true,
        bool wired = false,
        string[]? keywords = null
    ) =>
        Make(
            key,
            cat,
            section,
            label,
            help,
            SettingType.Duration,
            JsonValue.Create(value),
            source,
            provisional,
            wired,
            false,
            keywords
        ) with
        {
            Unit = unit,
            Min = min,
            Max = max,
        };

    private static SettingDefinition Clock(
        string key,
        SettingCategory cat,
        string section,
        string label,
        string help,
        int value,
        int max,
        string source,
        string[]? keywords = null
    ) =>
        Make(
            key,
            cat,
            section,
            label,
            help,
            SettingType.ClockDuration,
            JsonValue.Create(value),
            source,
            false,
            true,
            false,
            keywords
        ) with
        {
            Unit = "minutes",
            Min = 0,
            Max = max,
            RangeMessage = "Use a time from 00:00 to 72:00.",
        };

    private static SettingDefinition Num(
        string key,
        SettingCategory cat,
        string section,
        string label,
        string help,
        decimal value,
        string unit,
        decimal min,
        decimal max,
        string source,
        bool provisional = true,
        bool wired = false
    ) =>
        Make(
            key,
            cat,
            section,
            label,
            help,
            SettingType.Decimal,
            JsonValue.Create(value),
            source,
            provisional,
            wired,
            false,
            null
        ) with
        {
            Unit = unit,
            Min = min,
            Max = max,
        };

    private static SettingDefinition Text(
        string key,
        SettingCategory cat,
        string section,
        string label,
        string help,
        string value,
        string source,
        bool provisional = true,
        bool publishes = false,
        int maxLength = 500,
        bool allowEmpty = false,
        string? pattern = null,
        string? patternMessage = null,
        string[]? keywords = null
    ) =>
        Make(
            key,
            cat,
            section,
            label,
            help,
            SettingType.Text,
            JsonValue.Create(value),
            source,
            provisional,
            false,
            publishes,
            keywords
        ) with
        {
            MaxLength = maxLength,
            AllowEmpty = allowEmpty,
            Pattern = pattern,
            PatternMessage = patternMessage,
        };

    private static SettingDefinition Choice(
        string key,
        SettingCategory cat,
        string section,
        string label,
        string help,
        string[] choices,
        string value,
        string source,
        bool provisional = true
    ) =>
        Make(
            key,
            cat,
            section,
            label,
            help,
            SettingType.Choice,
            JsonValue.Create(value),
            source,
            provisional,
            false,
            false,
            null
        ) with
        {
            Choices = choices,
        };

    // Written by the system from the last GPS fix a process run handled, so it
    // is shown and never edited. A stay needs a midnight in the zone where it
    // is; this zone is used for that only when no zone can be found from the
    // position.
    private static SettingDefinition BoatTimeZoneRow() =>
        Make(
            LogbookOptions.SectionName + ":BoatTimeZone",
            General,
            "The boat",
            "Boat time zone",
            "Follows the boat: set by the system from the last GPS fix each processing run handled. Crew see times in this zone; the public sees UTC.",
            SettingType.Text,
            JsonValue.Create(LogbookOptions.DefaultBoatTimeZone),
            "LogbookOptions.BoatTimeZone; tracking/gps-fix-processing.md section 5.3; common/time-and-dates.md section 1; common/time-and-dates.md section 3",
            false,
            false,
            false,
            ["clock", "timezone", "utc"]
        ) with
        {
            MaxLength = 60,
            ReadOnly = true,
            SystemWritten = true,
        };

    private static SettingDefinition Strings(
        string key,
        SettingCategory cat,
        string section,
        string label,
        string help,
        IReadOnlyList<string> values,
        string source,
        bool provisional = true,
        string? itemPattern = null
    ) =>
        Make(
            key,
            cat,
            section,
            label,
            help,
            SettingType.List,
            new JsonArray(
                values
                    .Select(value => (JsonNode?)JsonValue.Create(value))
                    .ToArray()
            ),
            source,
            provisional,
            false,
            false,
            null
        ) with
        {
            ListShape = ListShape.Strings,
            ItemPattern = itemPattern,
        };

    private static SettingDefinition Toggles(
        string key,
        SettingCategory cat,
        string section,
        string label,
        string help,
        string source,
        (string Name, bool On)[]? defaults = null,
        bool provisional = true
    ) =>
        Make(
            key,
            cat,
            section,
            label,
            help,
            SettingType.List,
            new JsonArray(
                (defaults ?? [])
                    .Select(item =>
                        (JsonNode?)
                            new JsonObject
                            {
                                ["name"] = item.Name,
                                ["on"] = item.On,
                            }
                    )
                    .ToArray()
            ),
            source,
            provisional,
            false,
            false,
            null
        ) with
        {
            ListShape = ListShape.Toggles,
        };

    // RadiusNm defaults to 25 per zone, the list to empty, and the real zone is
    // entered through the page, never committed.
    private static SettingDefinition Zones() =>
        Make(
            SettingKeys.PublicPrivacyZones,
            Privacy,
            "Privacy zones",
            "Privacy zones",
            "Places trimmed out of every public track, such as a home marina. Owner only. Removing one or shrinking its radius needs a confirmation.",
            SettingType.List,
            new JsonArray(),
            "tracking/gps-fix-privacy.md section 6; settings/settings.md section 4",
            false,
            true,
            false,
            ["zone", "marina", "home"]
        ) with
        {
            ListShape = ListShape.Zones,
            MaxItems = PrivacyZones.MaxZones,
            Sensitive = true,
            Confirmation = SettingConfirmation.OnRemoveOrShrink,
        };

    private static SettingDefinition Fact(
        string key,
        SettingCategory cat,
        string section,
        string label,
        string help,
        string value,
        string source
    ) =>
        Make(
            key,
            cat,
            section,
            label,
            help,
            SettingType.Text,
            JsonValue.Create(value),
            source,
            false,
            false,
            false,
            null
        ) with
        {
            Kind = SettingKind.Fact,
        };

    private static SettingDefinition Action(
        string key,
        SettingCategory cat,
        string section,
        string label,
        string help,
        string action,
        string source
    ) =>
        Make(
            key,
            cat,
            section,
            label,
            help,
            SettingType.Text,
            JsonValue.Create(action),
            source,
            false,
            false,
            false,
            null
        ) with
        {
            Kind = SettingKind.Action,
        };

    private static SettingDefinition Link(
        string key,
        SettingCategory cat,
        string section,
        string label,
        string help,
        string action,
        string source
    ) =>
        Make(
            key,
            cat,
            section,
            label,
            help,
            SettingType.Text,
            JsonValue.Create(action),
            source,
            false,
            false,
            false,
            null
        ) with
        {
            Kind = SettingKind.Link,
        };
}
