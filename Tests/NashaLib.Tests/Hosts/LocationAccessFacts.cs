/*
 * Module Name
 *
 *      LocationAccessFacts.cs
 *
 * Reference
 *
 *      docs/architecture/people/people.md section 5
 *      docs/architecture/tracking/gps-fix-serving.md section 2
 *
 * Abstract
 *
 *      Who sees the exact position: Crew and Lookout, and Editor and Owner who
 *      include both. Guest and signed-out callers never do, and Lookout gains
 *      nothing else (the logbook stays closed to it).
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System.Collections.Generic;
using NashaApi.Helpers;
using NashaLib.Common;
using Xunit;

namespace NashaLib.Tests;

public class LocationAccessFacts
{
    [Theory]
    [InlineData(LogbookCaller.Anonymous, false)]
    [InlineData(LogbookCaller.Guest, false)]
    [InlineData(LogbookCaller.Lookout, true)]
    [InlineData(LogbookCaller.Crew, true)]
    [InlineData(LogbookCaller.Editor, true)]
    [InlineData(LogbookCaller.Owner, true)]
    public void OnlyCrewLookoutEditorAndOwnerSeeTheExactPosition(
        LogbookCaller caller,
        bool allowed
    )
    {
        Result<IReadOnlySet<Role>> result =
            new RoleGuard().RequireLocationAccess(LogbookApiFixture.As(caller));

        Assert.Equal(allowed, result.IsSuccess);
        if (!allowed)
        {
            Assert.Equal(ErrorKind.Forbidden, result.Error!.Kind);
        }
    }

    [Fact]
    public void LookoutStillHasNoLogbookAccess()
    {
        Result<IReadOnlySet<Role>> result = new RoleGuard().RequireRole(
            LogbookApiFixture.As(LogbookCaller.Lookout),
            AreaRules.ReadRole(Area.Logbook)
        );

        Assert.True(result.IsFailure);
    }
}
