/*
 * Module Name
 *
 *      RolesFacts.cs
 *
 * Abstract
 *
 *      Role rules: which roles include which, and the exact app role names (decision #35).
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.Linq;

using NashaLib.Domain;

using Xunit;

namespace NashaLib.Tests;

public class RolesFacts
{
    private static readonly Role[] _appRoles = [Role.Crew, Role.ShoreContact, Role.Editor, Role.Owner];

    [Theory]
    [InlineData(Role.Owner, Role.Owner, true)]
    [InlineData(Role.Owner, Role.Editor, true)]
    [InlineData(Role.Owner, Role.Crew, true)]
    [InlineData(Role.Owner, Role.ShoreContact, true)]
    [InlineData(Role.Editor, Role.Owner, false)]
    [InlineData(Role.Editor, Role.Crew, true)]
    [InlineData(Role.Editor, Role.ShoreContact, true)]
    [InlineData(Role.Crew, Role.ShoreContact, false)]
    [InlineData(Role.Crew, Role.Editor, false)]
    [InlineData(Role.ShoreContact, Role.Crew, false)]
    [InlineData(Role.ShoreContact, Role.ShoreContact, true)]
    [InlineData(Role.Crew, Role.Public, true)]
    public void HigherRolesIncludeLowerOnesButCrewAndShoreContactAreSeparate(Role held, Role required, bool satisfied)
    {
        Assert.Equal(satisfied, RoleRules.Satisfies(new HashSet<Role> { held }, required));
    }

    [Fact]
    public void NoRolesSatisfyOnlyPublic()
    {
        var none = new HashSet<Role>();

        Assert.True(RoleRules.Satisfies(none, Role.Public));
        Assert.All(_appRoles, role => Assert.False(RoleRules.Satisfies(none, role)));
        Assert.False(RoleRules.Satisfies(new HashSet<Role> { Role.Owner }, (Role)99));
    }

    [Theory]
    [InlineData("owner", true, Role.Owner)]
    [InlineData("editor", true, Role.Editor)]
    [InlineData("crew", true, Role.Crew)]
    [InlineData("shorecontact", true, Role.ShoreContact)]
    [InlineData("Owner", false, Role.Public)]
    [InlineData(" owner", false, Role.Public)]
    [InlineData("owner ", false, Role.Public)]
    [InlineData("SHORECONTACT", false, Role.Public)]
    [InlineData("4", false, Role.Public)]
    [InlineData("public", false, Role.Public)]
    [InlineData("authenticated", false, Role.Public)]
    [InlineData("admin", false, Role.Public)]
    [InlineData("", false, Role.Public)]
    [InlineData(null, false, Role.Public)]
    [InlineData("\u043Ewner", false, Role.Public)]          // Cyrillic o
    [InlineData("own\u0435r", false, Role.Public)]          // Cyrillic e
    [InlineData("\uFF4Fwner", false, Role.Public)]          // fullwidth o
    [InlineData("ow\u200Bner", false, Role.Public)]         // zero-width space
    [InlineData("\u200Downer", false, Role.Public)]         // zero-width joiner
    [InlineData("owner\uFEFF", false, Role.Public)]         // byte-order mark
    [InlineData("o\u0301wner", false, Role.Public)]         // combining accent
    [InlineData("ed\u0131tor", false, Role.Public)]         // dotless i
    [InlineData("EDITOR", false, Role.Public)]
    public void SiteRoleNamesMatchExactlyLikeEntraRoleValues(string? text, bool parsed, Role expected)
    {
        Assert.Equal(parsed, RoleRules.TryParseSiteRoleName(text, out var role));
        Assert.Equal(expected, role);
    }

    [Fact]
    public void SiteRoleNamesAreTheAppRoleValuesAndRoundTrip()
    {
        Assert.Equal(["crew", "shorecontact", "editor", "owner"], _appRoles.Select(RoleRules.ToSiteRoleName));
        Assert.Equal(_appRoles.Select(RoleRules.ToSiteRoleName).Order(), RoleRules.SiteRoleNames.Order());
        Assert.All(_appRoles, role =>
        {
            Assert.True(RoleRules.TryParseSiteRoleName(RoleRules.ToSiteRoleName(role), out var parsed));
            Assert.Equal(role, parsed);
        });
    }

    [Fact]
    public void PublicIsNeverAnAppRole()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => RoleRules.ToSiteRoleName(Role.Public));
    }
}
