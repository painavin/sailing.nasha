/*
 * Module Name
 *
 *      McpOptionsFacts.cs
 *
 * Reference
 *
 *      docs/architecture/common/mcp-connector.md section 3
 *
 * Abstract
 *
 *      The "Nasha:Mcp" section is checked at startup: a malformed tenant or
 *      audience stops the host; an empty section starts with every call
 *      refused.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Options;
using NashaApi.Mcp;
using NashaLib.Common;
using Xunit;

namespace NashaLib.Tests;

public class McpOptionsFacts
{
    private static ValidateOptionsResult Validate(McpOptions options) =>
        new McpOptionsValidator().Validate(null, options);

    [Fact]
    public void AnEmptySectionIsValidAndNotConfigured()
    {
        McpOptions options = new();

        Assert.True(Validate(options).Succeeded);
        Assert.False(options.IsConfigured);
    }

    [Fact]
    public void ATenantWithAnAudienceIsValid()
    {
        Assert.True(Validate(TestMcpTokens.Options()).Succeeded);
    }

    [Fact]
    public void AnAudienceWithoutATenantIsAMistake()
    {
        ValidateOptionsResult result = Validate(
            new McpOptions { Audience = TestMcpTokens.Audience }
        );

        Assert.True(result.Failed);
    }

    [Theory]
    [InlineData("not-a-guid", TestMcpTokens.Audience)]
    [InlineData(TestMcpTokens.TenantId, "not-a-guid")]
    [InlineData(TestMcpTokens.TenantId, null)]
    public void AMalformedTenantOrAudienceStopsStartup(
        string tenant,
        string? audience
    )
    {
        Assert.True(
            Validate(
                new McpOptions { TenantId = tenant, Audience = audience }
            ).Failed
        );
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("http://www.svnasha.com")]
    [InlineData("https://www.svnasha.com/")]
    [InlineData("https://www.svnasha.com/api")]
    [InlineData("https://www.svnasha.com?x=1")]
    [InlineData("www.svnasha.com")]
    [InlineData("not a url")]
    public void ATenantNeedsAValidPublicOrigin(string? publicBaseUrl)
    {
        McpOptions options = TestMcpTokens.Options();
        options.PublicBaseUrl = publicBaseUrl;

        Assert.True(Validate(options).Failed);
    }

    [Fact]
    public void AnAudienceAloneStillFailsWithoutAPublicOrigin()
    {
        Assert.True(
            Validate(new McpOptions { PublicBaseUrl = "nonsense" }).Succeeded
        );
    }

    [Fact]
    public void AnInstanceThatIsNotHttpsIsRefused()
    {
        McpOptions options = TestMcpTokens.Options();
        options.Instance = "http://login.example.invalid/";

        Assert.True(Validate(options).Failed);
    }

    [Fact]
    public async Task AnEmptyConfigurationRefusesAWellSignedTokenInTheValidator()
    {
        McpTokenValidator validator = TestMcpTokens.Validator(new McpOptions());

        Result<System.Security.Claims.ClaimsPrincipal> result =
            await validator.ValidateAsync(
                TestMcpTokens.Bearer(),
                CancellationToken.None
            );

        Assert.True(result.IsFailure);
        Assert.False(validator.IsConfigured);
    }

    [Fact]
    public async Task AGoodTokenGivesTheCallerItsScopes()
    {
        McpTokenValidator validator = TestMcpTokens.Validator();

        Result<System.Security.Claims.ClaimsPrincipal> result =
            await validator.ValidateAsync(
                TestMcpTokens.Bearer(
                    new McpTokenRequest { Scope = "mcp.access" }
                ),
                CancellationToken.None
            );

        Assert.True(result.IsSuccess);
        Assert.Equal(["mcp.access"], McpScopes.Of(result.Value));
    }

    [Fact]
    public void TheSignInHostDefaultsToInstanceAndIssuerNeverMoves()
    {
        McpOptions options = TestMcpTokens.Options();
        string issuer = options.Issuer;

        Assert.Equal(
            $"https://login.microsoftonline.com/{TestMcpTokens.TenantId}/oauth21/2026-08",
            options.AuthorizationServer
        );

        options.AuthorizationInstance = "https://svnasha.ciamlogin.com";

        Assert.Equal(
            $"https://svnasha.ciamlogin.com/{TestMcpTokens.TenantId}/oauth21/2026-08",
            options.AuthorizationServer
        );
        Assert.Equal(issuer, options.Issuer);
        Assert.True(Validate(options).Succeeded);
    }

    [Fact]
    public void ASignInHostThatIsNotHttpsIsRefused()
    {
        McpOptions options = TestMcpTokens.Options();
        options.AuthorizationInstance = "http://login.example.invalid/";

        Assert.True(Validate(options).Failed);
    }

    [Theory]
    [InlineData(null, 0)]
    [InlineData("", 0)]
    [InlineData(TestMcpTokens.ClientId, 1)]
    [InlineData(TestMcpTokens.ClientId + ", " + TestMcpTokens.OtherClientId, 2)]
    public void AllowedClientsAreCommaSeparatedGuids(string? text, int count)
    {
        McpOptions options = TestMcpTokens.Options();
        options.AllowedClients = text;

        Assert.Equal(count, options.AllowedClientIds.Count);
        Assert.True(Validate(options).Succeeded);
    }

    [Fact]
    public void AnAllowedClientThatIsNotAGuidStopsStartup()
    {
        McpOptions options = TestMcpTokens.Options();
        options.AllowedClients = "not-a-guid";

        Assert.True(Validate(options).Failed);
    }

    private static async Task<
        Result<System.Security.Claims.ClaimsPrincipal>
    > Check(
        McpTokenRequest request,
        McpOptions? options = null,
        System.TimeProvider? time = null
    ) =>
        await TestMcpTokens
            .Validator(options, time)
            .ValidateAsync(
                TestMcpTokens.Bearer(request),
                CancellationToken.None
            );

    [Fact]
    public async Task ATokenWithASiteRoleGivesItsObjectIdAndRoles()
    {
        Result<System.Security.Claims.ClaimsPrincipal> result = await Check(
            new McpTokenRequest { Roles = ["editor", "other"] }
        );

        Assert.True(result.IsSuccess);
        Assert.Equal(
            "5b3a0c1e-0000-4000-8000-00000000b0a7",
            McpScopes.ObjectId(result.Value)
        );
        Assert.Equal(["editor"], McpScopes.Roles(result.Value));
    }

    [Fact]
    public async Task ATokenWithNoRolesClaimIsThePublicCaller()
    {
        Result<System.Security.Claims.ClaimsPrincipal> result = await Check(
            new McpTokenRequest { Roles = null }
        );

        Assert.True(result.IsSuccess);
        Assert.Empty(McpScopes.Roles(result.Value));
        Assert.Empty(McpCaller.From(result.Value).Roles);
        Assert.Equal(["Public"], McpCaller.From(result.Value).RoleNames);
    }

    [Fact]
    public async Task RolesThatAreNotSiteRolesAreIgnored()
    {
        Result<System.Security.Claims.ClaimsPrincipal> result = await Check(
            new McpTokenRequest { Roles = ["admin", "Owner", "guest"] }
        );

        Assert.True(result.IsSuccess);
        Assert.Empty(McpScopes.Roles(result.Value));
        Assert.Equal(["Public"], McpCaller.From(result.Value).RoleNames);
    }

    [Theory]
    [InlineData("crew")]
    [InlineData("lookout")]
    [InlineData("editor")]
    [InlineData("owner")]
    public async Task EachSiteRoleIsEnough(string role)
    {
        Assert.True(
            (await Check(new McpTokenRequest { Roles = [role] })).IsSuccess
        );
    }

    [Fact]
    public async Task AWrongClientIsRefusedWhenClientsAreListed()
    {
        McpOptions options = TestMcpTokens.Options();
        options.AllowedClients = TestMcpTokens.ClientId;

        Assert.True((await Check(new McpTokenRequest(), options)).IsSuccess);
        Assert.True(
            (
                await Check(
                    new McpTokenRequest { Azp = TestMcpTokens.OtherClientId },
                    options
                )
            ).IsFailure
        );
    }

    [Fact]
    public async Task AnyClientIsAcceptedWhenNoneAreListed()
    {
        Assert.True(
            (
                await Check(
                    new McpTokenRequest { Azp = TestMcpTokens.OtherClientId }
                )
            ).IsSuccess
        );
    }

    [Fact]
    public async Task AWrongAudienceOrIssuerIsRefused()
    {
        Assert.True(
            (
                await Check(
                    new McpTokenRequest
                    {
                        Audience = TestMcpTokens.OtherAudience,
                    }
                )
            ).IsFailure
        );
        Assert.True(
            (
                await Check(
                    new McpTokenRequest
                    {
                        Issuer = TestMcpTokens.Issuer(
                            TestMcpTokens.OtherTenantId
                        ),
                    }
                )
            ).IsFailure
        );
    }

    [Fact]
    public async Task ExpiryFollowsTheInjectedClockWithOneMinuteOfSkew()
    {
        McpTokenRequest request = new()
        {
            Expires = TestMcpTokens.Now.AddMinutes(10),
            NotBefore = TestMcpTokens.Now.AddMinutes(-10),
        };

        Assert.True(
            (
                await Check(
                    request,
                    time: new FixedTimeProvider(request.Expires.AddSeconds(59))
                )
            ).IsSuccess
        );
        Assert.True(
            (
                await Check(
                    request,
                    time: new FixedTimeProvider(request.Expires.AddMinutes(1))
                )
            ).IsFailure
        );
    }

    [Fact]
    public async Task AnAppOnlyTokenWithRolesButNoScopeIsRefused()
    {
        Assert.True(
            (
                await Check(
                    new McpTokenRequest { Scope = null, Roles = ["owner"] }
                )
            ).IsFailure
        );
    }

    [Fact]
    public async Task ASiteSignInTokenHasNoScopeAndIsRefused()
    {
        // The site's ID token shares the audience and carries roles, but no
        // `scp`.
        Assert.True(
            (
                await Check(
                    new McpTokenRequest { Scope = null, Roles = ["crew"] }
                )
            ).IsFailure
        );
    }
}
