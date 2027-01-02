/*
 * Module Name
 *
 *      SettingsCatalogFacts.cs
 *
 * Reference
 *
 *      docs/architecture/settings/settings.md section 4
 *
 * Abstract
 *
 *      Facts about the settings catalog: complete, consistent with the *Options
 *      defaults, and every default valid.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using NashaApi.Apis;
using NashaLib.Common;
using NashaLib.Logbook;
using NashaLib.Mapping.GeoNames;
using NashaLib.Notify;
using NashaLib.Readings;
using NashaLib.Settings;
using NashaLib.Tracking;
using Xunit;

namespace NashaLib.Tests;

public sealed class SettingsCatalogFacts
{
    private static readonly string[] _categorySlugs =
    [
        "general",
        "public",
        "map",
        "projects",
        "media",
        "people",
        "alerts",
        "advanced",
        "about",
    ];

    private static readonly string[] _segmentKeys =
    [
        .. new[]
        {
            "GapHours",
            "StayDiameterM",
            "StayMinMinutes",
            "MovingSpeedKn",
            "MovingMinutes",
            "MaxPlausibleSpeedKn",
            "MinLegGpsFixes",
            "LaidUpNights",
            "ApiMaxRangeDays",
            "ApiMaxSegments",
        }.Select(name => SegmentOptions.SectionName + ":" + name),
    ];

    [Fact]
    public void EveryCategoryHasSettingsAndKeysAreUnique()
    {
        IReadOnlyList<SettingDefinition> all = SettingsCatalog.All;
        Assert.Equal(
            all.Count,
            all.Select(setting => setting.Key)
                .Distinct(StringComparer.Ordinal)
                .Count()
        );
        Assert.All(_categorySlugs, slug =>
            Assert.Contains(all, setting => setting.Area == slug)
        );
        Assert.True(
            all.Count >= 97,
            $"The catalog should hold the whole inventory; it has {all.Count}."
        );
    }

    [Fact]
    public void EveryValueDefaultPassesItsOwnValidation()
    {
        foreach (
            SettingDefinition setting in SettingsCatalog.All.Where(setting =>
                setting.Kind == SettingKind.Value && setting.MinItems == 0
            )
        )
        {
            string[]? choices = setting.ChoiceSource is null
                ? null
                : Array.Empty<string>();
            Result<JsonNode?> result = SettingValidator.Validate(
                setting,
                setting.Default,
                choices
            );
            Assert.True(result.IsSuccess, $"{setting.Key}: {result}");
        }
    }

    // A companion is a setting the page shows inside another row: it must
    // exist, be a switch in the same section, and have one parent only.
    [Fact]
    public void EveryCompanionIsABooleanSettingOfItsOwnInTheSameSectionWithOneParent()
    {
        List<SettingDefinition> all = [.. SettingsCatalog.All];
        string[] companions =
        [
            .. all.SelectMany(setting => setting.Companions),
        ];

        Assert.Equal(
            companions.Length,
            companions.Distinct(StringComparer.Ordinal).Count()
        );
        Assert.Equal(
            [
                SettingKeys.BasemapGeoNamesPublic,
                SettingKeys.BasemapGeoNamesPrivate,
                SettingKeys.BasemapSeamapPublic,
                SettingKeys.BasemapSeamapPrivate,
            ],
            companions
        );
        foreach (
            SettingDefinition parent in all.Where(setting =>
                setting.Companions.Count > 0
            )
        )
        {
            foreach (string key in parent.Companions)
            {
                SettingDefinition companion = all.Single(setting =>
                    setting.Key == key
                );
                Assert.Equal(
                    (SettingType.Bool, parent.Section, parent.Category),
                    (companion.Type, companion.Section, companion.Category)
                );
                Assert.Empty(companion.Companions);
                Assert.False(
                    string.IsNullOrWhiteSpace(companion.CompanionLabel)
                );
            }
        }

        Assert.Equal(
            [
                SettingKeys.BasemapGeoNamesPublic,
                SettingKeys.BasemapGeoNamesPrivate,
            ],
            all.Single(setting =>
                setting.Key == SettingKeys.PlacesGeoNamesFile
            ).Companions
        );
        Assert.Equal(
            [SettingKeys.BasemapSeamapPublic, SettingKeys.BasemapSeamapPrivate],
            all.Single(setting =>
                setting.Key == SettingKeys.BasemapSeamapFile
            ).Companions
        );
    }

    // A setting whose choices only the running site can list, or whose check
    // depends on who subscribed, cannot be taken by a new site: it must say so.
    [Fact]
    public void ASettingThatDependsOnTheNewSitesOwnStateIsSetByHand()
    {
        foreach (SettingDefinition setting in SettingsCatalog.All)
        {
            bool dependsOnSite =
                setting.ChoiceSource is not null
                || setting.Key == SettingKeys.AlertRecipients;
            if (dependsOnSite)
            {
                Assert.True(
                    setting.IsSetByHand,
                    $"{setting.Key} depends on the site's own state: flag it SetByHand."
                );
            }

            if (setting.IsSetByHand)
            {
                Assert.False(
                    string.IsNullOrWhiteSpace(setting.SetByHand),
                    $"{setting.Key} needs a reason."
                );
                Assert.True(setting.IsEditable, setting.Key);
            }
        }
    }

    // A wired setting is one something reads. Add a key here, with its
    // consumer, in the same change that wires it: a new wired key with no entry
    // fails, so a row can never look live while nothing reads it (review of
    // settings section 4, finding 3).
    private static readonly Dictionary<string, Type> _consumers = new(
        StringComparer.Ordinal
    )
    {
        [SettingKeys.PublicDelayMinutes] = typeof(PublicPassageSource),
        [SettingKeys.PublicHoldBackNm] = typeof(PublicPassageSource),
        [SettingKeys.PublicPrivacyZones] = typeof(PublicPassageSource),
        [SettingKeys.StatsSince] = typeof(LifetimeStatsProcessor),
        [SettingKeys.BasemapTilesFile] = typeof(BasemapProfile),
        [SettingKeys.PlacesGeoNamesFile] = typeof(ChosenGeoNamesFile),
        [SettingKeys.BasemapSeamapFile] = typeof(BasemapProfile),
        [SettingKeys.BasemapGeoNamesPublic] = typeof(PublicSiteApi),
        [SettingKeys.BasemapGeoNamesPrivate] = typeof(PublicSiteApi),
        [SettingKeys.BasemapSeamapPublic] = typeof(PublicSiteApi),
        [SettingKeys.BasemapSeamapPrivate] = typeof(PublicSiteApi),
        [SegmentOptions.SectionName + ":GapHours"] =
            typeof(PassageLogProcessor),
        [SegmentOptions.SectionName + ":StayDiameterM"] =
            typeof(PassageLogProcessor),
        [SegmentOptions.SectionName + ":StayMinMinutes"] =
            typeof(PassageLogProcessor),
        [SegmentOptions.SectionName + ":MovingSpeedKn"] =
            typeof(PassageLogProcessor),
        [SegmentOptions.SectionName + ":MovingMinutes"] =
            typeof(PassageLogProcessor),
        [SegmentOptions.SectionName + ":MaxPlausibleSpeedKn"] =
            typeof(PassageLogProcessor),
        [ProcessOptions.SectionName + ":DelayMinutes"] =
            typeof(ProcessRequests),
        [SegmentOptions.SectionName + ":MinLegGpsFixes"] =
            typeof(PassageLogProcessor),
        [SegmentOptions.SectionName + ":LaidUpNights"] =
            typeof(PassageLogProcessor),
        [SegmentOptions.SectionName + ":ApiMaxRangeDays"] = typeof(SegmentsApi),
        [SegmentOptions.SectionName + ":ApiMaxSegments"] = typeof(SegmentsApi),
        [LogbookOptions.SectionName + ":BoatTimeZone"] = typeof(LogbookApi),
        [LogbookOptions.SectionName + ":Categories"] = typeof(LogbookApi),
        [LogbookOptions.SectionName + ":AssignableRoles"] = typeof(LogbookApi),
        [LogbookOptions.SectionName + ":PlannedPageSize"] = typeof(LogbookApi),
        [LogbookOptions.SectionName + ":CompletedPageSize"] =
            typeof(LogbookApi),
        [LogbookOptions.SectionName + ":OpenSectionLimit"] = typeof(LogbookApi),
        [LogbookOptions.SectionName + ":MaxPageSize"] = typeof(LogbookApi),
        [LogbookOptions.MaintenanceSectionName + ":RemindDays"] =
            typeof(LogbookApi),
        [LogbookOptions.SectionName + ":LatestNotes"] = typeof(LogbookApi),
        [ReadingsOptions.SectionName + ":RetainDays"] =
            typeof(ReadingsRecorder),
        [ReadingsOptions.SectionName + ":LatestIntervalSeconds"] =
            typeof(ReadingsWriter),
        [ReadingsOptions.SectionName + ":HistoryIntervalMinutes"] =
            typeof(ReadingsWriter),
        [MediaOptions.SectionName + ":UploadUrlMinutes"] =
            typeof(InMemoryMediaStore),
        [MediaOptions.SectionName + ":ReadUrlMinutes"] =
            typeof(InMemoryMediaStore),
        [MediaOptions.SectionName + ":BlockSizeBytes"] = typeof(LogbookApi),
        [MediaOptions.SectionName + ":StalePendingHours"] =
            typeof(CleanPendingCommand),
        [MediaOptions.SectionName + ":MaxPhotoBytes"] = typeof(LogbookApi),
        [MediaOptions.SectionName + ":MaxPdfMiB"] = typeof(LogbookApi),
        [MediaOptions.SectionName + ":PhotoLongEdgePx"] = typeof(LogbookApi),
        ["Nasha:PublicFiles:Containers:basemap:TokenLifetimeMinutes"] =
            typeof(ContainerReadToken),
        ["Nasha:PublicFiles:Containers:basemap:RenewalMarginMinutes"] =
            typeof(ContainerReadToken),
        ["Nasha:PublicFiles:Containers:basemap:RateLimitPerMinute"] =
            typeof(ContainerReadToken),
        ["Nasha:PublicFiles:Containers:site:TokenLifetimeMinutes"] =
            typeof(ContainerReadToken),
        ["Nasha:PublicFiles:Containers:site:RenewalMarginMinutes"] =
            typeof(ContainerReadToken),
        ["Nasha:PublicFiles:Containers:site:RateLimitPerMinute"] =
            typeof(ContainerReadToken),
        [SiteOptions.SectionName + ":PublicRateLimitPerMinute"] =
            typeof(StatsApi),
        ["Nasha:Tracking:ProcessNow"] = typeof(ProcessApi),
        ["Nasha:General:GeneralPlans"] = typeof(PublicSiteApi),
        ["Nasha:General:CruisingRegion"] = typeof(PublicSiteApi),
        [SettingKeys.AlertRecipients] = typeof(AlertRecipients),
        [SettingKeys.AlertEscalateMinutes] = typeof(TestAlarmService),
        ["Nasha:Alerts:SendTest"] = typeof(TestAlarmApi),
        [SettingKeys.AlertPushoverSubscriptionUrl] =
            typeof(PushoverSubscriptions),
    };

    [Fact]
    public void EveryWiredSettingHasAConsumerAndNothingElseIsWired()
    {
        string[] wired = SettingsCatalog
            .All.Where(setting => setting.Wired)
            .Select(setting => setting.Key)
            .Order()
            .ToArray();
        Assert.Equal(_consumers.Keys.Order().ToArray(), wired);
        Assert.All(_consumers, pair =>
            Assert.Equal(
                pair.Value.Name,
                SettingsCatalog
                    .All.Single(setting => setting.Key == pair.Key)
                    .Consumer
            )
        );
        Assert.All(
            SettingsCatalog.All.Where(setting => !setting.Wired),
            setting => Assert.Null(setting.Consumer)
        );
        // A fact or a link holds nothing to read; an action is wired only when
        // an endpoint behind it works (the Process button).
        Assert.All(
            SettingsCatalog.All.Where(setting =>
                setting.Kind is SettingKind.Fact or SettingKind.Link
            ),
            setting => Assert.False(setting.Wired)
        );
        Assert.Equal(
            ["Nasha:Alerts:SendTest", "Nasha:Tracking:ProcessNow"],
            SettingsCatalog
                .All.Where(setting =>
                    setting.Kind == SettingKind.Action && setting.Wired
                )
                .Select(setting => setting.Key)
                .Order()
                .ToArray()
        );
    }

    [Fact]
    public void RecipientsAndTheEscalationTimeAreWiredToTheTestAlarmAndTheOtherAlarmRowsAreComingSoon()
    {
        string[] stillComingSoon =
        [
            SettingKeys.AlertSilentMinutes,
            SettingKeys.AlertWindKnots,
            SettingKeys.AlertHeelDegrees,
            SettingKeys.AlertBilgeRunsPerHour,
            SettingKeys.AlertBatteryLowPercent,
            SettingKeys.AlertFridgeMaxCelsius,
            SettingKeys.AlertClearGapMinutes,
        ];
        Assert.All(stillComingSoon, key =>
        {
            Assert.True(
                SettingsCatalog.TryGet(key, out SettingDefinition? setting)
            );
            Assert.False(
                setting.Wired,
                $"{key} must stay Coming soon until a consumer reads it"
            );
        });
        Assert.All(
            new[]
            {
                (SettingKeys.AlertRecipients, nameof(AlertRecipients)),
                (SettingKeys.AlertEscalateMinutes, nameof(TestAlarmService)),
            },
            wired =>
            {
                Assert.True(
                    SettingsCatalog.TryGet(
                        wired.Item1,
                        out SettingDefinition? setting
                    )
                );
                Assert.True(setting.Wired);
                Assert.Equal(wired.Item2, setting.Consumer);
            }
        );
        Assert.True(
            SettingsCatalog.TryGet(
                SettingKeys.AlertRecipients,
                out SettingDefinition? recipients
            )
        );
        Assert.Equal(1, recipients.MinItems);
        // The weekly test needs a configurable timer, which comes later.
        Assert.True(
            SettingsCatalog.TryGet(
                "Nasha:Alerts:WeeklyTest",
                out SettingDefinition? weekly
            )
        );
        Assert.False(weekly.Wired);
        Assert.Equal(SettingConfirmation.Always, recipients.Confirmation);
        Assert.True(
            SettingsCatalog.TryGet(
                SettingKeys.AlertPushoverSubscriptionUrl,
                out SettingDefinition? address
            )
        );
        Assert.Equal(SettingConfirmation.Always, address.Confirmation);
        Assert.Equal(NashaLib.Common.Role.Owner, address.EditRole);
        Assert.True(address.AllowEmpty);
        Assert.Equal(120, address.MaxLength);
    }

    [Fact]
    public void ThePrivacyWeakeningSettingsAskForConfirmation()
    {
        Assert.Equal(
            SettingConfirmation.OnDecrease,
            SettingsCatalog
                .All.Single(setting =>
                    setting.Key == SettingKeys.PublicDelayMinutes
                )
                .Confirmation
        );
        Assert.Equal(
            SettingConfirmation.OnZero,
            SettingsCatalog
                .All.Single(setting =>
                    setting.Key == SettingKeys.PublicHoldBackNm
                )
                .Confirmation
        );
        Assert.True(
            SettingsCatalog
                .All.Single(setting =>
                    setting.Key == "Nasha:General:ContactForwardTo"
                )
                .Sensitive
        );
    }

    [Fact]
    public void AlarmAndZoneSettingsAreSensitiveAndNeedConfirmation()
    {
        string[] alarms =
        [
            SettingKeys.AlertRecipients,
            SettingKeys.AlertPushoverSubscriptionUrl,
            SettingKeys.AlertEscalateMinutes,
            SettingKeys.AlertSilentMinutes,
            SettingKeys.AlertWindKnots,
            SettingKeys.AlertHeelDegrees,
            SettingKeys.AlertBilgeRunsPerHour,
            SettingKeys.AlertBatteryLowPercent,
            SettingKeys.AlertFridgeMaxCelsius,
            SettingKeys.AlertClearGapMinutes,
        ];
        Assert.All(alarms, key =>
        {
            Assert.True(
                SettingsCatalog.TryGet(key, out SettingDefinition? setting)
            );
            Assert.Equal(SettingConfirmation.Always, setting.Confirmation);
            Assert.True(setting.Sensitive);
        });
        Assert.True(
            SettingsCatalog.TryGet(
                SettingKeys.PublicPrivacyZones,
                out SettingDefinition? zones
            )
        );
        Assert.Equal(SettingConfirmation.OnRemoveOrShrink, zones.Confirmation);
        Assert.Equal(Role(), zones.ReadRole);
        Assert.Equal(Role(), zones.EditRole);
        Assert.Empty((JsonArray)zones.Default!);
        Assert.Equal(50, zones.MaxItems);
    }

    [Fact]
    public void ThePublicPassagesBuilderKeysMatchTheContract()
    {
        Assert.Equal(
            "Nasha:Public:DelayMinutes",
            SettingKeys.PublicDelayMinutes
        );
        Assert.Equal("Nasha:Public:HoldBackNm", SettingKeys.PublicHoldBackNm);
        Assert.Equal(
            "Nasha:Public:PrivacyZones",
            SettingKeys.PublicPrivacyZones
        );
        Assert.True(
            SettingsCatalog.TryGet(
                SettingKeys.PublicHoldBackNm,
                out SettingDefinition? holdBack
            )
        );
        Assert.Equal(SettingType.Decimal, holdBack.Type);
        Assert.Equal(25m, holdBack.Default!.GetValue<decimal>());
        Assert.Equal(0m, holdBack.Min);
        Assert.Equal(500m, holdBack.Max);
        Assert.True(
            SettingsCatalog.TryGet(
                SettingKeys.PublicDelayMinutes,
                out SettingDefinition? delay
            )
        );
        Assert.Equal(SettingType.ClockDuration, delay.Type);
        Assert.Equal(1440, delay.Default!.GetValue<int>());
        Assert.Equal(0m, delay.Min);
        Assert.True(
            SettingsCatalog.TryGet(
                SettingKeys.PublicPrivacyZones,
                out SettingDefinition? zones
            )
        );
        Assert.Equal(SettingType.List, zones.Type);
        Assert.Equal(ListShape.Zones, zones.ListShape);
    }

    // The catalog is the only source of defaults: each *Options default must
    // equal it.
    [Fact]
    public void CatalogDefaultsMatchTheOptionsDefaults()
    {
        LogbookOptions logbook = new();
        MediaOptions media = new();
        PublicContainerOptions token = new();
        LifetimeStatsOptions stats = new();
        PublicTrackingOptions publicOptions = new();
        SegmentOptions segments = new();
        ProcessOptions processing = new();
        Dictionary<string, object> expected = new()
        {
            [LogbookOptions.SectionName + ":BoatTimeZone"] =
                logbook.BoatTimeZone,
            [LogbookOptions.SectionName + ":Categories"] =
                logbook.EffectiveCategories.ToArray(),
            [LogbookOptions.SectionName + ":PlannedPageSize"] =
                logbook.PlannedPageSize,
            [LogbookOptions.SectionName + ":CompletedPageSize"] =
                logbook.CompletedPageSize,
            [LogbookOptions.SectionName + ":OpenSectionLimit"] =
                logbook.OpenSectionLimit,
            [LogbookOptions.SectionName + ":MaxPageSize"] = logbook.MaxPageSize,
            [LogbookOptions.SectionName + ":LatestNotes"] = logbook.LatestNotes,
            [SiteOptions.SectionName + ":PublicRateLimitPerMinute"] =
                new SiteOptions().PublicRateLimitPerMinute,
            [MediaOptions.SectionName + ":UploadUrlMinutes"] =
                media.UploadUrlMinutes,
            [MediaOptions.SectionName + ":ReadUrlMinutes"] =
                media.ReadUrlMinutes,
            [MediaOptions.SectionName + ":BlockSizeBytes"] =
                media.BlockSizeBytes,
            [MediaOptions.SectionName + ":StalePendingHours"] =
                media.StalePendingHours,
            [MediaOptions.SectionName + ":MaxPhotoBytes"] = media.MaxPhotoBytes,
            [MediaOptions.SectionName + ":MaxPdfMiB"] = media.MaxPdfMiB,
            [MediaOptions.SectionName + ":PhotoLongEdgePx"] =
                media.PhotoLongEdgePx,
            ["Nasha:PublicFiles:Containers:basemap:TokenLifetimeMinutes"] =
                token.TokenLifetimeMinutes,
            ["Nasha:PublicFiles:Containers:basemap:RenewalMarginMinutes"] =
                token.RenewalMarginMinutes,
            ["Nasha:PublicFiles:Containers:basemap:RateLimitPerMinute"] =
                token.RateLimitPerMinute,
            ["Nasha:PublicFiles:Containers:site:TokenLifetimeMinutes"] =
                token.TokenLifetimeMinutes,
            ["Nasha:PublicFiles:Containers:site:RenewalMarginMinutes"] =
                token.RenewalMarginMinutes,
            ["Nasha:PublicFiles:Containers:site:RateLimitPerMinute"] =
                token.RateLimitPerMinute,
            [SettingKeys.PublicDelayMinutes] = publicOptions.DelayMinutes,
            [SettingKeys.StatsSince] = SettingValidator.FormatInstant(
                stats.Since
            ),
            [SegmentOptions.SectionName + ":GapHours"] = segments.GapHours,
            [SegmentOptions.SectionName + ":StayDiameterM"] =
                segments.StayDiameterM,
            [SegmentOptions.SectionName + ":StayMinMinutes"] =
                segments.StayMinMinutes,
            [SegmentOptions.SectionName + ":MovingSpeedKn"] =
                segments.MovingSpeedKn,
            [SegmentOptions.SectionName + ":MovingMinutes"] =
                segments.MovingMinutes,
            [SegmentOptions.SectionName + ":MaxPlausibleSpeedKn"] =
                segments.MaxPlausibleSpeedKn,
            [ProcessOptions.SectionName + ":DelayMinutes"] =
                processing.DelayMinutes,
            [SegmentOptions.SectionName + ":MinLegGpsFixes"] =
                segments.MinLegGpsFixes,
            [SegmentOptions.SectionName + ":LaidUpNights"] =
                segments.LaidUpNights,
            [SegmentOptions.SectionName + ":ApiMaxRangeDays"] =
                segments.ApiMaxRangeDays,
            [SegmentOptions.SectionName + ":ApiMaxSegments"] =
                segments.ApiMaxSegments,
        };

        foreach ((string key, object value) in expected)
        {
            Assert.True(
                SettingsCatalog.TryGet(key, out SettingDefinition? setting),
                $"{key} is missing from the catalog."
            );
            JsonNode? catalogDefault = setting.Default;
            switch (value)
            {
                case string[] names:
                    Assert.Equal(
                        names,
                        ((JsonArray)catalogDefault!)
                            .Select(item => item!.GetValue<string>())
                            .ToArray()
                    );
                    break;
                case int number:
                    Assert.Equal(number, catalogDefault!.GetValue<int>());
                    break;
                case double number:
                    Assert.Equal(
                        (decimal)number,
                        catalogDefault!.GetValue<decimal>()
                    );
                    break;
                default:
                    Assert.Equal(
                        value.ToString(),
                        catalogDefault!.GetValue<string>()
                    );
                    break;
            }
        }
    }

    // The catalog range and the Options validator must agree at both ends
    // (settings section 4: the catalog owns the range).
    [Fact]
    public void TheCatalogRangesAgreeWithTheOptionsValidators()
    {
        (int Min, int Max) delay = Range(SettingKeys.PublicDelayMinutes);
        Assert.Equal(0, delay.Min);
        Assert.Equal(PublicTrackingOptions.MaxDelayMinutes, delay.Max);
        Assert.Equal(
            PublicTrackingOptions.DefaultDelayMinutes,
            new PublicTrackingOptions().DelayMinutes
        );

        // Any whole minute from 0 (rules off) to 72:00 is valid in both;
        // nothing else is.
        SettingDefinition definition = SettingsCatalog.All.Single(setting =>
            setting.Key == SettingKeys.PublicDelayMinutes
        );
        foreach (
            int minutes in new[]
            {
                -1,
                0,
                1,
                59,
                60,
                1380,
                1439,
                1440,
                4319,
                4320,
                4321,
            }
        )
        {
            Assert.Equal(minutes is >= 0 and <= 4320, Delay(minutes));
            Assert.Equal(
                Delay(minutes),
                SettingValidator
                    .Validate(definition, JsonValue.Create(minutes))
                    .IsSuccess
            );
        }

        (int Min, int Max) upload = Range(
            MediaOptions.SectionName + ":UploadUrlMinutes"
        );
        Assert.All([upload.Min, upload.Max], minutes =>
            Assert.True(Media(new MediaOptions { UploadUrlMinutes = minutes }))
        );
        Assert.False(
            Media(new MediaOptions { UploadUrlMinutes = upload.Min - 1 })
        );
        Assert.False(
            Media(new MediaOptions { UploadUrlMinutes = upload.Max + 1 })
        );

        (int Min, int Max) block = Range(
            MediaOptions.SectionName + ":BlockSizeBytes"
        );
        Assert.All([block.Min, block.Max], bytes =>
            Assert.True(Media(new MediaOptions { BlockSizeBytes = bytes }))
        );
        Assert.False(
            Media(new MediaOptions { BlockSizeBytes = block.Min - 1 })
        );
        Assert.False(
            Media(new MediaOptions { BlockSizeBytes = block.Max + 1 })
        );

        (int Min, int Max) stale = Range(
            MediaOptions.SectionName + ":StalePendingHours"
        );
        Assert.All([stale.Min, stale.Max], hours =>
            Assert.True(Media(new MediaOptions { StalePendingHours = hours }))
        );
        Assert.False(
            Media(new MediaOptions { StalePendingHours = stale.Min - 1 })
        );
        Assert.False(
            Media(new MediaOptions { StalePendingHours = stale.Max + 1 })
        );

        (int Min, int Max) photo = Range(
            MediaOptions.SectionName + ":MaxPhotoBytes"
        );
        Assert.All([photo.Min, photo.Max], bytes =>
            Assert.True(Media(new MediaOptions { MaxPhotoBytes = bytes }))
        );
        Assert.False(Media(new MediaOptions { MaxPhotoBytes = photo.Min - 1 }));
        Assert.False(Media(new MediaOptions { MaxPhotoBytes = photo.Max + 1 }));

        (int Min, int Max) edge = Range(
            MediaOptions.SectionName + ":PhotoLongEdgePx"
        );
        Assert.All([edge.Min, edge.Max], pixels =>
            Assert.True(Media(new MediaOptions { PhotoLongEdgePx = pixels }))
        );
        Assert.False(
            Media(new MediaOptions { PhotoLongEdgePx = edge.Min - 1 })
        );
        Assert.False(
            Media(new MediaOptions { PhotoLongEdgePx = edge.Max + 1 })
        );

        (int Min, int Max) pdf = Range(MediaOptions.SectionName + ":MaxPdfMiB");
        Assert.All([pdf.Min, pdf.Max], mib =>
            Assert.True(Media(new MediaOptions { MaxPdfMiB = mib }))
        );
        Assert.False(Media(new MediaOptions { MaxPdfMiB = pdf.Min - 1 }));
        Assert.False(Media(new MediaOptions { MaxPdfMiB = pdf.Max + 1 }));

        (int Min, int Max) read = Range(
            MediaOptions.SectionName + ":ReadUrlMinutes"
        );
        Assert.All([read.Min, read.Max], minutes =>
            Assert.True(Media(new MediaOptions { ReadUrlMinutes = minutes }))
        );
        Assert.False(Media(new MediaOptions { ReadUrlMinutes = read.Min - 1 }));
        Assert.False(Media(new MediaOptions { ReadUrlMinutes = read.Max + 1 }));

        foreach (
            string name in new[]
            {
                "PlannedPageSize",
                "CompletedPageSize",
                "OpenSectionLimit",
                "MaxPageSize",
                "LatestNotes",
            }
        )
        {
            (int Min, int Max) range = Range(
                LogbookOptions.SectionName + ":" + name
            );
            Assert.All([range.Min, range.Max], size =>
                Assert.True(Logbook(name, size), $"{name} {size}")
            );
            Assert.False(Logbook(name, range.Min - 1), $"{name} below");
            Assert.False(Logbook(name, range.Max + 1), $"{name} above");
        }

        (int Min, int Max) site = Range(
            SiteOptions.SectionName + ":PublicRateLimitPerMinute"
        );
        Assert.All([site.Min, site.Max], limit =>
            Assert.True(
                new SiteOptionsValidator()
                    .Validate(
                        null,
                        new SiteOptions { PublicRateLimitPerMinute = limit }
                    )
                    .Succeeded
            )
        );
        Assert.False(
            new SiteOptionsValidator()
                .Validate(
                    null,
                    new SiteOptions { PublicRateLimitPerMinute = site.Min - 1 }
                )
                .Succeeded
        );
        Assert.False(
            new SiteOptionsValidator()
                .Validate(
                    null,
                    new SiteOptions { PublicRateLimitPerMinute = site.Max + 1 }
                )
                .Succeeded
        );

        foreach (string container in new[] { "basemap", "site" })
        {
            (int Min, int Max) life = Range(
                $"Nasha:PublicFiles:Containers:{container}:TokenLifetimeMinutes"
            );
            Assert.All([life.Min, life.Max], minutes =>
                Assert.True(
                    Token(
                        container,
                        new PublicContainerOptions
                        {
                            TokenLifetimeMinutes = minutes,
                            RenewalMarginMinutes = 1,
                        }
                    )
                )
            );
            Assert.False(
                Token(
                    container,
                    new PublicContainerOptions
                    {
                        TokenLifetimeMinutes = life.Min - 1,
                        RenewalMarginMinutes = 1,
                    }
                )
            );
            Assert.False(
                Token(
                    container,
                    new PublicContainerOptions
                    {
                        TokenLifetimeMinutes = life.Max + 1,
                        RenewalMarginMinutes = 1,
                    }
                )
            );
        }
    }

    private static (int Min, int Max) Range(string key)
    {
        Assert.True(
            SettingsCatalog.TryGet(key, out SettingDefinition? setting)
        );
        return ((int)setting.Min!.Value, (int)setting.Max!.Value);
    }

    private static bool Delay(int minutes) =>
        new PublicTrackingOptionsValidator()
            .Validate(
                null,
                new PublicTrackingOptions { DelayMinutes = minutes }
            )
            .Succeeded;

    // A page size sits under the largest page, so the others are set to their
    // own floor first.
    private static bool Logbook(string name, int value)
    {
        LogbookOptions options = new()
        {
            PlannedPageSize = 1,
            CompletedPageSize = 1,
            OpenSectionLimit = 10,
            MaxPageSize = 10,
        };
        typeof(LogbookOptions).GetProperty(name)!.SetValue(options, value);
        if (name == "PlannedPageSize")
        {
            options.MaxPageSize = 100;
        }

        if (name == "CompletedPageSize")
        {
            options.MaxPageSize = 100;
        }

        return new LogbookOptionsValidator().Validate(null, options).Succeeded;
    }

    private static bool Media(MediaOptions options) =>
        new MediaOptionsValidator().Validate(null, options).Succeeded;

    private static bool Token(
        string container,
        PublicContainerOptions options
    ) =>
        new PublicFilesOptionsValidator()
            .Validate(
                null,
                new PublicFilesOptions
                {
                    Containers = new() { [container] = options },
                }
            )
            .Succeeded;

    private static NashaLib.Common.Role Role() => NashaLib.Common.Role.Owner;
}
