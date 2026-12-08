/*
 * Module Name
 *
 *      LogbookOptionsFacts.cs
 *
 * Abstract
 *
 *      Assignees' object ids (decision #40) bind from app settings, are checked at startup, and never reach
 *      the site in the settings response.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

using Xunit;

namespace NashaLib.Tests;

public class LogbookOptionsFacts
{
    // Made-up ids for tests; real ones live only in app settings.
    private const string FirstObjectId = "0b5f2c3e-6a1d-4c7e-9f00-1a2b3c4d5e6f";

    private const string SecondObjectId = "7c9e6679-7425-40de-944b-e07fc1f90ae7";

    private static LogbookOptions Bind(IDictionary<string, string?> settings)
    {
        settings[NashaOptions.EnvironmentKey] = "Local";
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(settings).Build();
        using var services = new ServiceCollection().AddNashaLib(configuration).BuildServiceProvider();
        return services.GetRequiredService<IOptions<LogbookOptions>>().Value;
    }

    private static Dictionary<string, string?> TwoAssignees(string? firstObjectId, string? secondObjectId) => new()
    {
        ["Nasha:Logbook:Assignees:0:Key"] = "navin",
        ["Nasha:Logbook:Assignees:0:Name"] = "Navin",
        ["Nasha:Logbook:Assignees:0:ObjectId"] = firstObjectId,
        ["Nasha:Logbook:Assignees:1:Key"] = "shannon",
        ["Nasha:Logbook:Assignees:1:Name"] = "Shannon",
        ["Nasha:Logbook:Assignees:1:ObjectId"] = secondObjectId,
    };

    [Fact]
    public void CommittedDefaultsCarryNoObjectIds()
    {
        Assert.All(LogbookOptions.DefaultAssignees, assignee => Assert.Null(assignee.ObjectId));
    }

    [Fact]
    public void ObjectIdsBindFromSettings()
    {
        var options = Bind(TwoAssignees(FirstObjectId, null));

        Assert.Equal([FirstObjectId, null], options.EffectiveAssignees.Select(assignee => assignee.ObjectId));
    }

    [Theory]
    [InlineData("someone@example.com", null)]
    [InlineData(FirstObjectId, FirstObjectId)]
    [InlineData(FirstObjectId, "0B5F2C3E-6A1D-4C7E-9F00-1A2B3C4D5E6F")]
    [InlineData("00000000-0000-0000-0000-000000000000", null)]
    public void BadOrRepeatedObjectIdsFailValidation(string first, string? second)
    {
        Assert.Throws<OptionsValidationException>(() => Bind(TwoAssignees(first, second)));
    }

    [Fact]
    public void DistinctObjectIdsPassValidation()
    {
        var options = Bind(TwoAssignees(FirstObjectId, SecondObjectId));

        Assert.Equal(2, options.EffectiveAssignees.Count(assignee => assignee.ObjectId is not null));
    }

    [Fact]
    public void ObjectIdIsNeverSerialised()
    {
        var json = JsonSerializer.Serialize(new LogbookAssignee("navin", "Navin", FirstObjectId), JsonSerializerOptions.Web);

        Assert.DoesNotContain(FirstObjectId, json);
        Assert.DoesNotContain("objectId", json);
    }
}
