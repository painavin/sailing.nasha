/*
 * Module Name
 *
 *      SeriesAudienceFacts.cs
 *
 * Reference
 *
 *      docs/architecture/readings/readings.md
 *      docs/architecture/common/security.md section 1
 *
 * Abstract
 *
 *      Who reads a series: the shared role order, with literal answers.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System.Collections.Generic;
using NashaLib.Common;
using NashaLib.Readings;
using Xunit;

namespace NashaLib.Tests;

public sealed class SeriesAudienceFacts
{
    private static bool Reads(SeriesAudience audience, params Role[] roles) =>
        SeriesAudiences.CanRead(audience, new HashSet<Role>(roles));

    [Theory]
    [InlineData(SeriesAudience.Public, true, true, true, true, true, true)]
    [InlineData(SeriesAudience.Crew, false, false, true, true, true, true)]
    [InlineData(SeriesAudience.Lookout, false, false, false, true, true, true)]
    [InlineData(SeriesAudience.Editor, false, false, false, false, true, true)]
    [InlineData(SeriesAudience.Owner, false, false, false, false, false, true)]
    public void EachRoleReadsTheAudiencesAtOrBelowIt(
        SeriesAudience audience,
        bool anonymous,
        bool guest,
        bool crew,
        bool lookout,
        bool editor,
        bool owner
    )
    {
        Assert.Equal(anonymous, Reads(audience));
        Assert.Equal(guest, Reads(audience, Role.Guest));
        Assert.Equal(crew, Reads(audience, Role.Crew));
        Assert.Equal(lookout, Reads(audience, Role.Lookout));
        Assert.Equal(editor, Reads(audience, Role.Editor));
        Assert.Equal(owner, Reads(audience, Role.Owner));
    }

    [Fact]
    public void ACallerWithSeveralRolesReadsAsTheHighest()
    {
        Assert.True(Reads(SeriesAudience.Lookout, Role.Crew, Role.Lookout));
        Assert.False(Reads(SeriesAudience.Editor, Role.Crew, Role.Lookout));
    }
}
