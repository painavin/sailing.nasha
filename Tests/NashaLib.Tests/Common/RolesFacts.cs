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

    [Theory]
    [InlineData(Role.Owner, Role.Owner, true)]
    [InlineData(Role.Owner, Role.Editor, true)]
    [InlineData(Role.Owner, Role.Crew, true)]
    [InlineData(Role.Owner, Role.Lookout, true)]
    [InlineData(Role.Editor, Role.Owner, false)]
    [InlineData(Role.Editor, Role.Crew, true)]
    [InlineData(Role.Editor, Role.Lookout, true)]
    [InlineData(Role.Crew, Role.Lookout, false)]
    [InlineData(Role.Crew, Role.Editor, false)]
    [InlineData(Role.Lookout, Role.Crew, false)]
    [InlineData(Role.Lookout, Role.Lookout, true)]
    [InlineData(Role.Crew, Role.Public, true)]
    public void HigherRolesIncludeLowerOnesButCrewAndLookoutAreSeparate(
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
