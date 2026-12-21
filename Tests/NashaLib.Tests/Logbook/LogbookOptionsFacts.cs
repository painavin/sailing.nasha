/*
 * Module Name
 *
 *      LogbookOptionsFacts.cs
 *
 * Reference
 *
 *      docs/architecture/people/people.md section 1
 *      docs/architecture/common/time-and-dates.md section 1
 *
 * Abstract
 *
 *      Logbook settings bind from Nasha:Logbook and are checked at startup: the
 *      assignable app roles (the people come from sign-ins) and the boat's IANA
 *      time zone.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System.Collections.Generic;
using System.Linq;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using NashaLib.Common;
using NashaLib.Logbook;
using Xunit;

namespace NashaLib.Tests;

public class LogbookOptionsFacts
{
    private static LogbookOptions Bind(IDictionary<string, string?> settings)
    {
        settings[NashaOptions.EnvironmentKey] = "Local";
        IConfigurationRoot configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(settings)
            .Build();
        using ServiceProvider services = new ServiceCollection()
            .AddNashaLib(configuration)
            .BuildServiceProvider();
        return services.GetRequiredService<IOptions<LogbookOptions>>().Value;
    }

    private static Dictionary<string, string?> Roles(params string[] roles)
    {
        Dictionary<string, string?> settings = new();
        for (int roleIdx = 0; roleIdx < roles.Length; roleIdx++)
        {
            settings[$"Nasha:Logbook:AssignableRoles:{roleIdx}"] = roles[
                roleIdx
            ];
        }

        return settings;
    }

    [Fact]
    public void OwnersEditorsAndCrewAreAssignableByDefault() =>
        Assert.Equal(
            ["owner", "editor", "crew"],
            Bind(new Dictionary<string, string?>()).EffectiveAssignableRoles
        );

    // Configuration replaces the defaults rather than adding to them.
    [Fact]
    public void ConfiguredAssignableRolesReplaceTheDefaults() =>
        Assert.Equal(
            ["owner", "lookout"],
            Bind(Roles("owner", "lookout")).EffectiveAssignableRoles
        );

    // Exact app role values, as Entra sends them: "Owner", "admin" or a repeat
    // would match no one or be a typo.
    [Theory]
    [InlineData("Owner")]
    [InlineData("admin")]
    [InlineData("public")]
    [InlineData("")]
    public void AnUnknownAssignableRoleStopsStartup(string role) =>
        Assert.Throws<OptionsValidationException>(() =>
            Bind(Roles("editor", role))
        );

    [Fact]
    public void ARepeatedAssignableRoleStopsStartup() =>
        Assert.Throws<OptionsValidationException>(() =>
            Bind(Roles("crew", "crew"))
        );

    [Fact]
    public void TheBoatTimeZoneDefaultsToFlorida() =>
        Assert.Equal(
            "America/New_York",
            Bind(new Dictionary<string, string?>()).BoatTimeZone
        );

    [Theory]
    [InlineData("Europe/Lisbon")]
    [InlineData("Pacific/Auckland")]
    [InlineData("UTC")]
    public void AnIanaBoatTimeZoneBinds(string zone) =>
        Assert.Equal(
            zone,
            Bind(
                new Dictionary<string, string?>
                {
                    ["Nasha:Logbook:BoatTimeZone"] = zone,
                }
            ).BoatTimeZone
        );

    // A Windows id would be found by .NET but means nothing to the site's Intl
    // formatting.
    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("Atlantis/Lost")]
    [InlineData("America/New_York ")]
    [InlineData("Eastern Standard Time")]
    public void AnythingElseStopsStartup(string zone) =>
        Assert.Throws<OptionsValidationException>(() =>
            Bind(
                new Dictionary<string, string?>
                {
                    ["Nasha:Logbook:BoatTimeZone"] = zone,
                }
            )
        );

    private static ValidateOptionsResult Validate(LogbookOptions options) =>
        new LogbookOptionsValidator().Validate(null, options);

    [Fact]
    public void TheDefaultRemindDaysAreValid()
    {
        LogbookOptions options = Bind(new Dictionary<string, string?>());

        Assert.Equal(14, options.RemindDays);
        Assert.True(Validate(options).Succeeded);
    }

    [Theory]
    [InlineData(1, true)]
    [InlineData(LogbookOptions.MaxRemindDays, true)]
    [InlineData(0, false)]
    [InlineData(LogbookOptions.MaxRemindDays + 1, false)]
    public void RemindDaysAreFromOneToTheMaximum(int days, bool valid) =>
        Assert.Equal(
            valid,
            Validate(new LogbookOptions { RemindDays = days }).Succeeded
        );
}
