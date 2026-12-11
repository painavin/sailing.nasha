// Facts about the fixed time zone list: every id resolves on this platform, none repeats, and the defaults are in it.
using System;
using System.Collections.Generic;
using System.Linq;

using NashaLib.Logbook;
using NashaLib.Settings;
using NashaLib.Tracking;

using Xunit;


namespace NashaLib.Tests;

public sealed class TimeZonesFacts
{
    [Fact]
    public void EveryIdResolvesOnThisPlatformAndHasAnIanaId()
    {
        List<string> unresolved = new();
        foreach (string id in TimeZones.Ids)
        {
            try
            {
                if (!TimeZoneInfo.FindSystemTimeZoneById(id).HasIanaId)
                {
                    unresolved.Add(id);
                }
            }
            catch (Exception unknown) when (unknown is TimeZoneNotFoundException or InvalidTimeZoneException)
            {
                unresolved.Add(id);
            }
        }

        Assert.True(unresolved.Count == 0, "These ids do not resolve here: " + string.Join(", ", unresolved));
    }

    [Fact]
    public void TheListHasNoDuplicatesEvenIgnoringCaseAndCoversThePlanet()
    {
        Assert.Equal(TimeZones.Ids.Count, TimeZones.Ids.Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.True(TimeZones.Ids.Count >= 400, $"Expected the whole zone.tab list; it has {TimeZones.Ids.Count}.");
        Assert.All(TimeZones.Ids, id => Assert.Equal(id.Trim(), id));
        foreach (string region in new[] { "Africa/", "America/", "Antarctica/", "Asia/", "Atlantic/", "Australia/", "Europe/", "Indian/", "Pacific/" })
        {
            Assert.Contains(TimeZones.Ids, id => id.StartsWith(region, StringComparison.Ordinal));
        }
    }

    [Fact]
    public void BothDefaultsAndTheOddOffsetZonesAreInTheList()
    {
        Assert.Contains(LogbookOptions.DefaultBoatTimeZone, TimeZones.Ids);
        Assert.Contains(SegmentOptions.DefaultBoatTimeZone, TimeZones.Ids);
        Assert.Equal("America/New_York", SegmentOptions.DefaultBoatTimeZone);
        Assert.All(new[] { "Asia/Kolkata", "Asia/Kathmandu", "UTC", "Europe/Amsterdam", "Pacific/Chatham" }, id => Assert.Contains(id, TimeZones.Ids));
    }

    [Theory]
    [InlineData("America/New_York", true)]
    [InlineData("america/new_york", false)]
    [InlineData("US/Eastern", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void ContainsIsExactAndCaseSensitiveWhateverThePlatformDoes(string? id, bool expected) =>
        Assert.Equal(expected, TimeZones.Contains(id));

    [Fact]
    public void EveryTimeZoneSettingIsAChoiceWhoseDefaultIsListed()
    {
        List<SettingDefinition> zoneSettings = SettingsCatalog.All.Where(setting => setting.Key.EndsWith(":BoatTimeZone", StringComparison.Ordinal)).ToList();

        Assert.Equal(2, zoneSettings.Count);
        Assert.All(zoneSettings, setting =>
        {
            Assert.Equal(SettingType.Choice, setting.Type);
            Assert.Equal(TimeZones.ListName, setting.ChoiceList);
            Assert.Contains(setting.Default!.GetValue<string>(), setting.Choices!);
        });
        Assert.Equal("Time zone for nights", zoneSettings.Single(setting => setting.Key == SegmentOptions.SectionName + ":BoatTimeZone").Label);
        Assert.Equal("Boat time zone", zoneSettings.Single(setting => setting.Key == LogbookOptions.SectionName + ":BoatTimeZone").Label);
    }
}
