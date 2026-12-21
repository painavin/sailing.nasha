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
 *      Who sees the exact position: Crew and up (Lookout, Editor, Owner).
 *      Guest and signed-out callers never do. A Lookout reads the logbook
 *      like Crew and never edits it.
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
    public void LookoutReadsTheLogbookLikeCrewButNeverEditsIt()
    {
        NashaPrincipal lookout = LogbookApiFixture.As(LogbookCaller.Lookout);
        RoleGuard guard = new();

        Assert.True(
            guard
                .RequireRole(lookout, AreaRules.ReadRole(Area.Logbook))
                .IsSuccess
        );
        Assert.True(
            guard
                .RequireRole(lookout, AreaRules.EditRole(Area.Logbook))
                .IsFailure
        );
    }
}
