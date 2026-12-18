/*
 * Module Name
 *
 *      BoatTokenValidatorFacts.cs
 *
 * Reference
 *
 *      docs/architecture/boat/boat-checkin.md section 2
 *      docs/architecture/boat/boat-checkin.md section 1
 *
 * Abstract
 *
 *      boat-checkin section 2 boat tokens: a valid device token passes;
 *      expired, not yet valid, wrong issuer, audience or key, missing role,
 *      unknown client, user tokens and malformed or missing headers are
 *      refused, and the injected clock decides time, including jumps and
 *      thresholds.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;
using NashaApi.Helpers;
using NashaLib.Boat;
using NashaLib.Common;
using Xunit;

namespace NashaLib.Tests;

public class BoatTokenValidatorFacts
{
    private static Task<Result<DeviceIdentity>> ValidateAsync(
        string? header,
        BoatTokenValidator? validator = null
    ) =>
        (validator ?? TestBoatTokens.Validator()).ValidateAsync(
            header,
            CancellationToken.None
        );

    private static async Task AssertRefusedAsync(
        string? header,
        string reason,
        BoatTokenValidator? validator = null
    )
    {
        Result<DeviceIdentity> result = await ValidateAsync(header, validator);

        Assert.True(result.IsFailure, "expected a refusal");
        Assert.Equal(ErrorKind.Forbidden, result.Error.Kind);
        Assert.Contains(reason, result.Error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AcceptsADeviceTokenAndReturnsItsIdentity()
    {
        Result<DeviceIdentity> result = await ValidateAsync(
            TestBoatTokens.Bearer()
        );

        Assert.True(result.IsSuccess, result.ToString());
        Assert.Equal(TestBoatTokens.DeviceClientId, result.Value.ClientId);
        Assert.Equal(
            "5b3a0c1e-0000-4000-8000-00000000b0a7",
            result.Value.ServicePrincipalId
        );
        Assert.Equal(TestBoatTokens.Now.AddMinutes(70), result.Value.ExpiresAt);
    }

    [Theory]
    [InlineData("bearer ")]
    [InlineData("BEARER ")]
    public async Task TheSchemeIsCaseInsensitive(string scheme)
    {
        Result<DeviceIdentity> result = await ValidateAsync(
            scheme + TestBoatTokens.Create()
        );

        Assert.True(result.IsSuccess, result.ToString());
    }

    [Fact]
    public async Task RefusesAnExpiredToken()
    {
        string header = TestBoatTokens.Bearer(
            new BoatTokenRequest
            {
                NotBefore = TestBoatTokens.Now.AddMinutes(-90),
                Expires = TestBoatTokens.Now.AddMinutes(-10),
            }
        );

        await AssertRefusedAsync(
            header,
            nameof(SecurityTokenInvalidLifetimeException)
        );
    }

    [Fact]
    public async Task RefusesATokenThatIsNotYetValid()
    {
        string header = TestBoatTokens.Bearer(
            new BoatTokenRequest
            {
                NotBefore = TestBoatTokens.Now.AddMinutes(10),
                Expires = TestBoatTokens.Now.AddMinutes(80),
            }
        );

        await AssertRefusedAsync(
            header,
            nameof(SecurityTokenInvalidLifetimeException)
        );
    }

    [Fact]
    public async Task AllowsTheClockSkewAndNotOneSecondMore()
    {
        DateTimeOffset expires = TestBoatTokens.Now.AddMinutes(30);
        string header = TestBoatTokens.Bearer(
            new BoatTokenRequest { Expires = expires }
        );
        FixedTimeProvider clock = new(
            expires + BoatTokenValidator.ClockSkew - TimeSpan.FromSeconds(1)
        );
        BoatTokenValidator validator = TestBoatTokens.Validator(time: clock);

        Assert.True(
            (await ValidateAsync(header, validator)).IsSuccess,
            "inside the skew"
        );

        clock.Now = expires + BoatTokenValidator.ClockSkew;
        await AssertRefusedAsync(
            header,
            nameof(SecurityTokenInvalidLifetimeException),
            validator
        );
    }

    [Fact]
    public async Task AcceptsFromNotBeforeLessTheSkewExactly()
    {
        DateTimeOffset notBefore = TestBoatTokens.Now.AddMinutes(10);
        string header = TestBoatTokens.Bearer(
            new BoatTokenRequest
            {
                NotBefore = notBefore,
                Expires = notBefore.AddMinutes(70),
            }
        );
        FixedTimeProvider clock = new(
            notBefore - BoatTokenValidator.ClockSkew - TimeSpan.FromSeconds(1)
        );
        BoatTokenValidator validator = TestBoatTokens.Validator(time: clock);

        await AssertRefusedAsync(
            header,
            nameof(SecurityTokenInvalidLifetimeException),
            validator
        );

        clock.Now = notBefore - BoatTokenValidator.ClockSkew;
        Assert.True(
            (await ValidateAsync(header, validator)).IsSuccess,
            "on the threshold"
        );
    }

    [Fact]
    public async Task ReadsTheClockOnEveryRequestSoAClockJumpTakesEffectAtOnce()
    {
        string header = TestBoatTokens.Bearer();
        FixedTimeProvider clock = new(TestBoatTokens.Now);
        BoatTokenValidator validator = TestBoatTokens.Validator(time: clock);

        Assert.True((await ValidateAsync(header, validator)).IsSuccess);

        clock.Now = TestBoatTokens.Now.AddHours(3);
        await AssertRefusedAsync(
            header,
            nameof(SecurityTokenInvalidLifetimeException),
            validator
        );

        clock.Now = TestBoatTokens.Now.AddHours(-3);
        await AssertRefusedAsync(
            header,
            nameof(SecurityTokenInvalidLifetimeException),
            validator
        );

        clock.Now = TestBoatTokens.Now;
        Assert.True((await ValidateAsync(header, validator)).IsSuccess);
    }

    [Fact]
    public async Task RefusesATokenFromAnotherTenant()
    {
        string header = TestBoatTokens.Bearer(
            new BoatTokenRequest
            {
                Issuer = TestBoatTokens.Issuer(TestBoatTokens.OtherTenantId),
            }
        );

        await AssertRefusedAsync(
            header,
            nameof(SecurityTokenInvalidIssuerException)
        );
    }

    [Fact]
    public async Task RefusesAVersionOneToken()
    {
        // v1 tokens name a different issuer; the API registration asks Entra
        // for v2 only.
        string header = TestBoatTokens.Bearer(
            new BoatTokenRequest
            {
                Issuer = $"https://sts.windows.net/{TestBoatTokens.TenantId}/",
            }
        );

        await AssertRefusedAsync(
            header,
            nameof(SecurityTokenInvalidIssuerException)
        );
    }

    [Theory]
    [InlineData("bbbbbbbb-0000-4000-8000-0000000000b1")]
    [InlineData("api://svnasha-api")]
    public async Task RefusesATokenForAnotherAudience(string audience)
    {
        string header = TestBoatTokens.Bearer(
            new BoatTokenRequest { Audience = audience }
        );

        await AssertRefusedAsync(
            header,
            nameof(SecurityTokenInvalidAudienceException)
        );
    }

    [Fact]
    public async Task RefusesATokenSignedByAKeyEntraDidNotPublish()
    {
        string header = TestBoatTokens.Bearer(
            new BoatTokenRequest
            {
                SigningKey = TestBoatTokens.NewKey("attacker-key"),
            }
        );

        await AssertRefusedAsync(header, "Signature");
    }

    [Fact]
    public async Task RefusesAnUnsignedToken()
    {
        string token = TestBoatTokens.Create();
        string unsigned = token[..(token.LastIndexOf('.') + 1)];

        await AssertRefusedAsync("Bearer " + unsigned, "refused");
    }

    [Fact]
    public async Task RefusesATokenWithoutTheCheckInRole()
    {
        await AssertRefusedAsync(
            TestBoatTokens.Bearer(new BoatTokenRequest { Roles = null }),
            BoatTokenValidator.CheckInRole
        );
        await AssertRefusedAsync(
            TestBoatTokens.Bearer(
                new BoatTokenRequest { Roles = ["Boat.Read"] }
            ),
            BoatTokenValidator.CheckInRole
        );
    }

    [Fact]
    public async Task RefusesADelegatedUserTokenEvenWithTheRole()
    {
        string header = TestBoatTokens.Bearer(
            new BoatTokenRequest { Scope = "access_as_user" }
        );

        await AssertRefusedAsync(header, "issued to a user");
    }

    [Fact]
    public async Task RefusesAScopeClaimOfAnyType()
    {
        await AssertRefusedAsync(
            TestBoatTokens.Bearer(
                new BoatTokenRequest { Scope = new[] { "access_as_user" } }
            ),
            "issued to a user"
        );
        await AssertRefusedAsync(
            TestBoatTokens.Bearer(new BoatTokenRequest { Scope = 1 }),
            "issued to a user"
        );
        await AssertRefusedAsync(
            TestBoatTokens.Bearer(
                new BoatTokenRequest { Scope = string.Empty }
            ),
            "issued to a user"
        );
    }

    [Theory]
    [InlineData(null)]
    [InlineData("user")]
    [InlineData("App")]
    [InlineData("")]
    [InlineData("device")]
    public async Task RefusesATokenThatIsNotMarkedAppOnly(string? tokenType)
    {
        string header = TestBoatTokens.Bearer(
            new BoatTokenRequest { TokenType = tokenType }
        );

        await AssertRefusedAsync(header, "not an app-only token");
    }

    [Fact]
    public async Task RefusesAClientIdThatIsNotARegisteredDevice()
    {
        string header = TestBoatTokens.Bearer(
            new BoatTokenRequest
            {
                ClientId = TestBoatTokens.OtherDeviceClientId,
            }
        );

        await AssertRefusedAsync(header, "not a registered device");
    }

    // Security review finding 7: the refusal text is logged, so a hostile azp
    // can't inject lines or flood the log.
    [Fact]
    public async Task AnUnregisteredClientIdIsSanitisedInTheRefusal()
    {
        string hostile = "evil\r\nFAKE LOG LINE " + new string('x', 500);
        string header = TestBoatTokens.Bearer(
            new BoatTokenRequest { ClientId = hostile }
        );

        Result<DeviceIdentity> result = await ValidateAsync(header);

        Assert.True(result.IsFailure);
        Assert.DoesNotContain('\r', result.Error.Message);
        Assert.DoesNotContain('\n', result.Error.Message);
        Assert.True(result.Error.Message.Length < 250, result.Error.Message);
    }

    [Fact]
    public async Task RemovingOneDeviceLeavesTheOthersWorking()
    {
        BoatAuthOptions options = TestBoatTokens.Options();
        options.AllowedClientIds = [TestBoatTokens.OtherDeviceClientId];
        BoatTokenValidator validator = TestBoatTokens.Validator(options);

        await AssertRefusedAsync(
            TestBoatTokens.Bearer(),
            "not a registered device",
            validator
        );
        string other = TestBoatTokens.Bearer(
            new BoatTokenRequest
            {
                ClientId = TestBoatTokens.OtherDeviceClientId,
            }
        );
        Assert.True((await ValidateAsync(other, validator)).IsSuccess);
    }

    [Fact]
    public async Task RefusesATokenWithoutAnObjectId()
    {
        await AssertRefusedAsync(
            TestBoatTokens.Bearer(new BoatTokenRequest { ObjectId = null }),
            "object ID"
        );
    }

    [Fact]
    public async Task TheSameTokenTwiceGivesTheSameAnswer()
    {
        // A bearer token is reusable until it expires; boat-checkin section 1's
        // command IDs, not this check, stop replayed effects.
        string header = TestBoatTokens.Bearer();
        BoatTokenValidator validator = TestBoatTokens.Validator();

        Result<DeviceIdentity> first = await ValidateAsync(header, validator);
        Result<DeviceIdentity> second = await ValidateAsync(header, validator);

        Assert.Equal(first.Value, second.Value);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public async Task RefusesAMissingHeader(string? header)
    {
        await AssertRefusedAsync(header, "No bearer token");
    }

    [Theory]
    [InlineData("Basic eA==")]
    [InlineData("eyJhbGciOiJSUzI1NiJ9.e30.c2ln")]
    public async Task RefusesACredentialThatIsNotABearerToken(string header)
    {
        await AssertRefusedAsync(header, "not a bearer token");
    }

    [Theory]
    [InlineData("Bearer not-a-jwt")]
    [InlineData("Bearer a.b")]
    [InlineData("Bearer ")]
    public async Task RefusesAMalformedToken(string header)
    {
        await AssertRefusedAsync(header, "not a JWT");
    }

    [Fact]
    public async Task RefusesABadlyEncodedJwt()
    {
        await AssertRefusedAsync("Bearer !!!.@@@.###", "not a JWT");
    }

    [Fact]
    public async Task RefusesAnOversizedHeaderWithoutParsingIt()
    {
        await AssertRefusedAsync(
            "Bearer " + new string('A', BoatTokenValidator.MaxHeaderLength),
            "too large"
        );
    }

    [Fact]
    public async Task RefusesEveryTokenWhenNoTenantIsConfigured()
    {
        BoatTokenValidator validator = TestBoatTokens.Validator(
            new BoatAuthOptions()
        );

        Assert.False(validator.IsConfigured);
        await AssertRefusedAsync(
            TestBoatTokens.Bearer(),
            "No Entra tenant",
            validator
        );
    }

    [Fact]
    public async Task AnEntraMetadataOutageThrowsRatherThanRefusingTheBoat()
    {
        // Fail loudly: an outage is a fault to alarm on, not a device to turn
        // away.
        ConfigurationManager<OpenIdConnectConfiguration> metadata = new(
            TestBoatTokens.Options().MetadataAddress,
            new OpenIdConnectConfigurationRetriever(),
            new UnreachableRetriever()
        );
        BoatTokenValidator validator = new(
            Microsoft.Extensions.Options.Options.Create(
                TestBoatTokens.Options()
            ),
            metadata,
            new FixedTimeProvider(TestBoatTokens.Now)
        );

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            ValidateAsync(TestBoatTokens.Bearer(), validator)
        );
    }

    private sealed class UnreachableRetriever : IDocumentRetriever
    {
        public Task<string> GetDocumentAsync(
            string address,
            CancellationToken cancel
        ) => throw new IOException("Entra is unreachable (test).");
    }
}
