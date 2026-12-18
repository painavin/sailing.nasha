/*
 * Module Name
 *
 *      LogbookApiFacts.Settings.cs
 *
 * Reference
 *
 *      docs/architecture/people/people.md section 1
 *
 * Abstract
 *
 *      LogbookApi settings facts: what the site is told the caller may do (part
 *      of LogbookApiFacts).
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using NashaApi.Apis;
using NashaLib.Common;
using NashaLib.Logbook;
using Xunit;
using F = NashaLib.Tests.LogbookApiFixture;

namespace NashaLib.Tests;

public partial class LogbookApiFacts
{
    // ---- Settings ----

    [Theory]
    [InlineData(LogbookCaller.Crew, false, false)]
    [InlineData(LogbookCaller.Editor, true, true)]
    [InlineData(LogbookCaller.Owner, true, true)]
    public async Task SettingsTellTheSiteWhatTheCallerMayDo(
        LogbookCaller caller,
        bool canEdit,
        bool canSeeMoney
    )
    {
        F fixture = new();

        LogbookSettingsResponse settings = (
            await fixture.Api.GetSettingsAsync(
                F.As(caller),
                Vessels.Nasha,
                None
            )
        ).Value;

        Assert.Equal(canEdit, settings.CanEdit);
        Assert.Equal(canSeeMoney, settings.CanSeeMoney);
        Assert.Equal(LogbookOptions.DefaultCategories, settings.Categories);
        Assert.Equal(Enum.GetValues<ProjectStatus>(), settings.ProjectStatuses);
        Assert.Equal(Enum.GetValues<ProjectPriority>(), settings.Priorities);
        Assert.Equal(
            Enum.GetValues<ProjectTaskStatus>(),
            settings.TaskStatuses
        );
    }

    // Everyone holding an assignable role, by name, as person keys; object ids
    // never sent.
    [Fact]
    public async Task SettingsListAssignablePeopleByKeyNeverObjectId()
    {
        F fixture = new();

        LogbookSettingsResponse settings = (
            await fixture.Api.GetSettingsAsync(F.Owner, Vessels.Nasha, None)
        ).Value;
        string json = JsonSerializer.Serialize(settings, _web);

        Assert.Equal(
            [
                ("Alex Crew", F.KeyOf(F.CrewId)),
                ("Navin", F.KeyOf(F.OwnerId)),
                ("Shannon", F.KeyOf(F.EditorId)),
            ],
            settings.Assignees.Select(assignee => (assignee.Name, assignee.Key))
        );
        foreach (
            Guid objectId in new[]
            {
                F.OwnerId,
                F.EditorId,
                F.CrewId,
                F.ShoreId,
            }
        )
        {
            Assert.DoesNotContain(
                objectId.ToString("D"),
                json,
                StringComparison.OrdinalIgnoreCase
            );
            Assert.DoesNotContain(
                objectId.ToString("N"),
                json,
                StringComparison.OrdinalIgnoreCase
            );
        }
    }
}
