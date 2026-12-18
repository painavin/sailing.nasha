/*
 * Module Name
 *
 *      AreaRulesFacts.cs
 *
 * Reference
 *
 *      docs/architecture/common/security.md section 1
 *      docs/architecture/people/people.md section 5
 *
 * Abstract
 *
 *      The area table of security section 1: who may read and edit each area,
 *      and the simulated vessel hidden below Editor.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System.Collections.Generic;
using System.Linq;
using NashaLib.Common;
using Xunit;

namespace NashaLib.Tests;

public class AreaRulesFacts
{
    private static IReadOnlySet<Role> As(params Role[] roles) =>
        roles.ToHashSet();

    [Theory]
    [InlineData(Area.Public, true, true, true, true, true, true)]
    [InlineData(Area.Logbook, false, true, false, true, true, true)]
    [InlineData(Area.Money, false, false, false, false, true, true)]
    [InlineData(Area.Documents, false, false, false, false, true, true)]
    [InlineData(Area.CrewDocuments, false, true, false, true, true, true)]
    [InlineData(Area.Admin, false, false, false, false, false, true)]
    public void WhoMayRead(
        Area area,
        bool anonymous,
        bool crew,
        bool shoreContact,
        bool crewAndShore,
        bool editor,
        bool owner
    )
    {
        Assert.Equal(anonymous, AreaRules.CanRead(As(), area));
        Assert.Equal(crew, AreaRules.CanRead(As(Role.Crew), area));
        Assert.Equal(shoreContact, AreaRules.CanRead(As(Role.Lookout), area));
        Assert.Equal(
            crewAndShore,
            AreaRules.CanRead(As(Role.Crew, Role.Lookout), area)
        );
        Assert.Equal(editor, AreaRules.CanRead(As(Role.Editor), area));
        Assert.Equal(owner, AreaRules.CanRead(As(Role.Owner), area));
    }

    // Guest is refused where the public is, in every area, for reading and for
    // editing.
    [Theory]
    [InlineData(Area.Public)]
    [InlineData(Area.Logbook)]
    [InlineData(Area.Money)]
    [InlineData(Area.Documents)]
    [InlineData(Area.CrewDocuments)]
    [InlineData(Area.Admin)]
    public void GuestHasExactlyTheAnonymousRightsInEveryArea(Area area)
    {
        Assert.Equal(
            AreaRules.CanRead(As(), area),
            AreaRules.CanRead(As(Role.Guest), area)
        );
        Assert.Equal(
            AreaRules.CanEdit(As(), area),
            AreaRules.CanEdit(As(Role.Guest), area)
        );
        Assert.False(AreaRules.CanEdit(As(Role.Guest), area));
    }

    [Theory]
    [InlineData(Area.Public)]
    [InlineData(Area.Logbook)]
    [InlineData(Area.Money)]
    [InlineData(Area.Documents)]
    [InlineData(Area.CrewDocuments)]
    public void OnlyEditorAndOwnerEditContent(Area area)
    {
        Assert.False(AreaRules.CanEdit(As(), area));
        Assert.False(AreaRules.CanEdit(As(Role.Crew), area));
        Assert.False(AreaRules.CanEdit(As(Role.Lookout), area));
        Assert.True(AreaRules.CanEdit(As(Role.Editor), area));
        Assert.True(AreaRules.CanEdit(As(Role.Owner), area));
    }

    [Fact]
    public void OnlyTheOwnerEditsAdmin()
    {
        Assert.False(AreaRules.CanEdit(As(Role.Editor), Area.Admin));
        Assert.True(AreaRules.CanEdit(As(Role.Owner), Area.Admin));
    }

    [Fact]
    public void SimulatedVesselNeedsEditorAndTheRealBoatNeedsNothingExtra()
    {
        Assert.Equal(Role.Editor, Vessels.ReadRole(Vessels.Sim));
        Assert.Equal(Role.Public, Vessels.ReadRole(Vessels.Nasha));
        Assert.True(Vessels.IsKnown(Vessels.Nasha));
        Assert.True(Vessels.IsKnown(Vessels.Sim));
        Assert.False(Vessels.IsKnown("Nasha"));
        Assert.False(Vessels.IsKnown(null));
    }
}
