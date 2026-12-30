/*
 * Module Name
 *
 *      McpPrincipalFacts.cs
 *
 * Reference
 *
 *      docs/architecture/common/mcp-tools.md section 3
 *
 * Abstract
 *
 *      The token to NashaPrincipal adapter: oid and roles in, Guest alone when there are none, a bad oid refused.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System.Collections.Generic;
using NashaApi.Helpers;
using NashaApi.Mcp;
using NashaLib.Common;
using Xunit;
using Role = NashaLib.Common.Role;

namespace NashaLib.Tests;

public class McpPrincipalFacts
{
    private static McpCaller Caller(string oid, params Role[] roles) =>
        new(oid, new HashSet<Role>(roles), ["mcp.access"]);

    [Fact]
    public void OidAndRolesBecomeTheEntraPrincipal()
    {
        Result<NashaPrincipal> result = McpPrincipal.From(
            Caller(TestMcpTokens.Oid, Role.Crew, Role.Editor)
        );

        Assert.True(result.IsSuccess);
        Assert.Equal(TestMcpTokens.Oid, result.Value.User?.Value);
        Assert.Equal(SignInProviders.Entra, result.Value.IdentityProvider);
        Assert.True(result.Value.IsAuthenticated);
        Assert.Equal(
            new HashSet<Role> { Role.Crew, Role.Editor },
            result.Value.Roles
        );
    }

    [Fact]
    public void NoRoleIsGuestAlone()
    {
        Result<NashaPrincipal> result = McpPrincipal.From(
            Caller(TestMcpTokens.Oid)
        );

        Assert.True(result.IsSuccess);
        Assert.Equal(new HashSet<Role> { Role.Guest }, result.Value.Roles);
    }

    [Theory]
    [InlineData("unknown")]
    [InlineData("")]
    [InlineData("00000000-0000-0000-0000-000000000000")]
    [InlineData("someone@example.com")]
    public void ABadOidIsRefusedNeverAnonymous(string oid)
    {
        Result<NashaPrincipal> result = McpPrincipal.From(
            Caller(oid, Role.Owner)
        );

        Assert.True(result.IsFailure);
        Assert.Equal(ErrorKind.Forbidden, result.Error.Kind);
    }

    [Fact]
    public void UnknownRoleNamesAreDroppedByTheCaller()
    {
        System.Security.Claims.ClaimsPrincipal user = new(
            new System.Security.Claims.ClaimsIdentity(
                [
                    new("oid", TestMcpTokens.Oid),
                    new("roles", "owner"),
                    new("roles", "admin"),
                ],
                "test"
            )
        );

        Result<NashaPrincipal> result = McpPrincipal.From(McpCaller.From(user));

        Assert.Equal(new HashSet<Role> { Role.Owner }, result.Value.Roles);
    }
}
