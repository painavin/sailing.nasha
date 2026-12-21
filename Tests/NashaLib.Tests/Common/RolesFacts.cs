/*
 * Module Name
 *
 *      RolesFacts.cs
 *
 * Reference
 *
 *      docs/architecture/people/people.md section 5
 *
 * Abstract
 *
 *      Role rules: which roles include which, and the exact app role names.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.Linq;
using NashaLib.Common;
using Xunit;

namespace NashaLib.Tests;

public class RolesFacts
{
    private static readonly Role[] _appRoles =
    [
        Role.Crew,
        Role.Lookout,
        Role.Editor,
        Role.Owner,
    ];

    private static readonly Role[] _order =
    [
        Role.Public,
        Role.Crew,
        Role.Lookout,
        Role.Editor,
        Role.Owner,
    ];

    // Every pair: a role satisfies every role at or below it in the order
    // Public, Crew, Lookout, Editor, Owner, and none above it.
    [Fact]
    public void EveryRoleSatisfiesTheRolesAtOrBelowItAndNoneAbove()
    {
        for (int heldIdx = 0; heldIdx < _order.Length; heldIdx++)
        {
            for (
                int requiredIdx = 0;
                requiredIdx < _order.Length;
                requiredIdx++
            )
            {
                Assert.Equal(
                    requiredIdx <= heldIdx,
                    RoleRules.Satisfies(
                        new HashSet<Role> { _order[heldIdx] },
                        _order[requiredIdx]
                    )
                );
            }
        }
    }

    [Theory]
    [InlineData(Role.Lookout, Role.Crew, true)]
    [InlineData(Role.Lookout, Role.Lookout, true)]
    [InlineData(Role.Lookout, Role.Editor, false)]
    [InlineData(Role.Lookout, Role.Owner, false)]
    [InlineData(Role.Crew, Role.Lookout, false)]
    [InlineData(Role.Editor, Role.Lookout, true)]
    [InlineData(Role.Editor, Role.Crew, true)]
    [InlineData(Role.Editor, Role.Owner, false)]
    [InlineData(Role.Owner, Role.Lookout, true)]
    [InlineData(Role.Crew, Role.Public, true)]
    public void LookoutSitsBetweenCrewAndEditor(
        Role held,
        Role required,
        bool satisfied
    )
    {
        Assert.Equal(
            satisfied,
            RoleRules.Satisfies(new HashSet<Role> { held }, required)
        );
    }

    [Fact]
    public void ACallerWithSeveralRolesHasTheHighestOne()
    {
        Assert.True(
            RoleRules.Satisfies(
                new HashSet<Role> { Role.Crew, Role.Lookout },
                Role.Lookout
            )
        );
        Assert.False(
            RoleRules.Satisfies(
                new HashSet<Role> { Role.Crew, Role.Lookout },
                Role.Editor
            )
        );
        Assert.True(
            RoleRules.Satisfies(
                new HashSet<Role> { Role.Crew, Role.Owner },
                Role.Owner
            )
        );
        Assert.True(
            RoleRules.Satisfies(
                new HashSet<Role> { Role.Guest, Role.Lookout },
                Role.Crew
            )
        );
    }

    [Fact]
    public void LevelsFollowTheOrderAndGuestIsPublic()
    {
        Assert.Equal([0, 1, 2, 3, 4], _order.Select(RoleRules.LevelOf));
        Assert.Equal(0, RoleRules.LevelOf(Role.Guest));
        Assert.Equal(0, RoleRules.HighestLevelOf(new HashSet<Role>()));
        Assert.Equal(
            2,
            RoleRules.HighestLevelOf(
                new HashSet<Role> { Role.Crew, Role.Lookout }
            )
        );
    }

    [Fact]
    public void GuestAndAnUndefinedRoleAreNeverMetAsARequirement()
    {
        HashSet<Role> everything = new(_appRoles);

        Assert.False(RoleRules.Satisfies(everything, Role.Guest));
        Assert.False(RoleRules.Satisfies(everything, (Role)99));
    }

    // Guest holds exactly the public's rights, so it satisfies Public and
    // nothing else.
    [Fact]
    public void GuestSatisfiesOnlyPublic()
    {
        HashSet<Role> guest = new() { Role.Guest };

        Assert.True(RoleRules.Satisfies(guest, Role.Public));
        Assert.All(_appRoles, role =>
            Assert.False(RoleRules.Satisfies(guest, role))
        );
    }

    [Theory]
    [InlineData("guest")]
    [InlineData("shorecontact")]
    public void GuestAndTheRetiredNameAreNotAppRoles(string name)
    {
        Assert.False(RoleRules.TryParseSiteRoleName(name, out Role role));
        Assert.Equal(Role.Public, role);
        Assert.DoesNotContain(name, RoleRules.SiteRoleNames);
    }

    [Fact]
    public void NoRolesSatisfyOnlyPublic()
    {
        HashSet<Role> none = new();

        Assert.True(RoleRules.Satisfies(none, Role.Public));
        Assert.All(_appRoles, role =>
            Assert.False(RoleRules.Satisfies(none, role))
        );
        Assert.False(
            RoleRules.Satisfies(new HashSet<Role> { Role.Owner }, (Role)99)
        );
    }

    [Theory]
    [InlineData("owner", true, Role.Owner)]
    [InlineData("editor", true, Role.Editor)]
    [InlineData("crew", true, Role.Crew)]
    [InlineData("lookout", true, Role.Lookout)]
    [InlineData("Owner", false, Role.Public)]
    [InlineData(" owner", false, Role.Public)]
    [InlineData("owner ", false, Role.Public)]
    [InlineData("LOOKOUT", false, Role.Public)]
    [InlineData("4", false, Role.Public)]
    [InlineData("public", false, Role.Public)]
    [InlineData("authenticated", false, Role.Public)]
    [InlineData("admin", false, Role.Public)]
    [InlineData("", false, Role.Public)]
    [InlineData(null, false, Role.Public)]
    [InlineData("\u043Ewner", false, Role.Public)] // Cyrillic o
    [InlineData("own\u0435r", false, Role.Public)] // Cyrillic e
    [InlineData("\uFF4Fwner", false, Role.Public)] // fullwidth o
    [InlineData("ow\u200Bner", false, Role.Public)] // zero-width space
    [InlineData("\u200Downer", false, Role.Public)] // zero-width joiner
    [InlineData("owner\uFEFF", false, Role.Public)] // byte-order mark
    [InlineData("o\u0301wner", false, Role.Public)] // combining accent
    [InlineData("ed\u0131tor", false, Role.Public)] // dotless i
    [InlineData("EDITOR", false, Role.Public)]
    public void SiteRoleNamesMatchExactlyLikeEntraRoleValues(
        string? text,
        bool parsed,
        Role expected
    )
    {
        Assert.Equal(
            parsed,
            RoleRules.TryParseSiteRoleName(text, out Role role)
        );
        Assert.Equal(expected, role);
    }

    [Fact]
    public void SiteRoleNamesAreTheAppRoleValuesAndRoundTrip()
    {
        Assert.Equal(
            ["crew", "lookout", "editor", "owner"],
            _appRoles.Select(RoleRules.ToSiteRoleName)
        );
        Assert.Equal(
            _appRoles.Select(RoleRules.ToSiteRoleName).Order(),
            RoleRules.SiteRoleNames.Order()
        );
        Assert.All(_appRoles, role =>
        {
            Assert.True(
                RoleRules.TryParseSiteRoleName(
                    RoleRules.ToSiteRoleName(role),
                    out Role parsed
                )
            );
            Assert.Equal(role, parsed);
        });
    }

    [Fact]
    public void PublicIsNeverAnAppRole()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            RoleRules.ToSiteRoleName(Role.Public)
        );
    }
}
