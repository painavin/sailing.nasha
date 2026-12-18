/*
 * Module Name
 *
 *      RolesApiFacts.cs
 *
 * Reference
 *
 *      docs/architecture/common/security.md section 1
 *      docs/architecture/people/people.md section 5
 *      docs/architecture/common/observability.md section 1
 *
 * Abstract
 *
 *      The roles function Static Web Apps calls at sign-in (POST
 *      /api/GetRoles): it passes on the Entra app roles from the roles claim,
 *      keeps only the four known names, and refuses bad requests.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Azure.Cosmos;
using Microsoft.Extensions.Logging.Testing;
using Microsoft.Extensions.Options;
using NashaApi.Apis;
using NashaApi.Helpers;
using NashaLib.Common;
using NashaLib.People;
using Xunit;

namespace NashaLib.Tests;

public class RolesApiFacts
{
    private const string LongRoleClaim =
        "http://schemas.microsoft.com/ws/2008/06/identity/claims/role";

    private static Stream Body(string json) =>
        new MemoryStream(Encoding.UTF8.GetBytes(json));

    // The shape Static Web Apps posts, with one claim per app role as Entra
    // issues them.
    private static Stream SignIn(
        string provider,
        Guid objectId,
        params string[] roles
    ) =>
        SignInWith(
            provider,
            objectId,
            roles.Select(role => ("roles", role)).ToArray()
        );

    private static Stream SignInWith(
        string provider,
        Guid objectId,
        params (string Type, string Value)[] extraClaims
    ) =>
        Body(
            JsonSerializer.Serialize(
                new
                {
                    identityProvider = provider,
                    userId = "d41d8cd98f00b204e9800998ecf8427e",
                    userDetails = objectId.ToString("D"),
                    claims = new[]
                    {
                        new { typ = "oid", val = objectId.ToString("D") },
                    }
                        .Concat(
                            extraClaims.Select(claim => new
                            {
                                typ = claim.Type,
                                val = claim.Value,
                            })
                        )
                        .ToArray(),
                    // Static Web Apps may send one; RolesApi never reads it. Not a JWT,
                    // so secret scanners stay quiet.
                    accessToken = "placeholder",
                }
            )
        );

    private static Task<GetRolesResponse> GetRolesAsync(
        ApiHarness harness,
        Stream body
    ) => harness.Get<RolesApi>().GetRolesAsync(body, CancellationToken.None);

    [Theory]
    [InlineData("owner")]
    [InlineData("editor")]
    [InlineData("crew")]
    [InlineData("lookout")]
    public async Task EachAppRoleIsPassedOn(string role)
    {
        using ApiHarness harness = new(NashaEnvironment.Prod);

        Assert.Equal(
            [role],
            (
                await GetRolesAsync(
                    harness,
                    SignIn(SignInProviders.Entra, ApiHarness.OwnerId, role)
                )
            ).Roles
        );
    }

    [Fact]
    public async Task SomeoneWithNoAppRoleIsAGuest()
    {
        using ApiHarness harness = new(NashaEnvironment.Prod);

        Assert.Equal(
            ["guest"],
            (
                await GetRolesAsync(
                    harness,
                    SignIn(SignInProviders.Entra, ApiHarness.CrewId)
                )
            ).Roles
        );
    }

    // "guest" is never an Entra role, so a token naming it grants nothing and
    // the person is still just a Guest.
    [Theory]
    [InlineData("guest")]
    [InlineData("shorecontact")]
    public async Task ARetiredOrGuestRoleValueInATokenIsIgnored(string role)
    {
        using ApiHarness harness = new(NashaEnvironment.Prod);

        Assert.Equal(
            ["guest"],
            (
                await GetRolesAsync(
                    harness,
                    SignIn(SignInProviders.Entra, ApiHarness.OwnerId, role)
                )
            ).Roles
        );
    }

    [Fact]
    public async Task AnAppRoleReplacesGuestAndGuestIsNotRecordedAsARole()
    {
        using ApiHarness harness = new(NashaEnvironment.Prod);

        GetRolesResponse response = await GetRolesAsync(
            harness,
            SignIn(SignInProviders.Entra, ApiHarness.OwnerId, "guest", "crew")
        );

        Assert.Equal(["crew"], response.Roles);
    }

    [Fact]
    public async Task SeveralRolesComeBackOnceEachInAFixedOrder()
    {
        using ApiHarness harness = new(NashaEnvironment.Prod);

        GetRolesResponse response = await GetRolesAsync(
            harness,
            SignIn(
                SignInProviders.Entra,
                ApiHarness.OwnerId,
                "owner",
                "crew",
                "lookout",
                "owner"
            )
        );

        Assert.Equal(["crew", "lookout", "owner"], response.Roles);
    }

    [Fact]
    public async Task TheLongRoleClaimNameWorksToo()
    {
        using ApiHarness harness = new(NashaEnvironment.Prod);

        GetRolesResponse response = await GetRolesAsync(
            harness,
            SignInWith(
                SignInProviders.Entra,
                ApiHarness.CrewId,
                (LongRoleClaim, "crew")
            )
        );

        Assert.Equal(["crew"], response.Roles);
    }

    [Theory]
    [InlineData("Owner")]
    [InlineData("OWNER")]
    [InlineData(" owner")]
    [InlineData("owner,editor")]
    [InlineData("[\"owner\"]")]
    [InlineData("admin")]
    [InlineData("authenticated")]
    [InlineData("anonymous")]
    [InlineData("public")]
    [InlineData("")]
    public async Task AnythingButAnExactAppRoleNameIsDropped(string role)
    {
        using ApiHarness harness = new(NashaEnvironment.Prod);

        Assert.Equal(
            ["guest"],
            (
                await GetRolesAsync(
                    harness,
                    SignIn(SignInProviders.Entra, ApiHarness.OwnerId, role)
                )
            ).Roles
        );
    }

    [Fact]
    public async Task UnknownRolesAreDroppedAndKnownOnesKept()
    {
        using ApiHarness harness = new(NashaEnvironment.Prod);

        GetRolesResponse response = await GetRolesAsync(
            harness,
            SignIn(
                SignInProviders.Entra,
                ApiHarness.OwnerId,
                "admin",
                "editor",
                "Owner"
            )
        );

        Assert.Equal(["editor"], response.Roles);
    }

    [Theory]
    [InlineData("role")]
    [InlineData("groups")]
    [InlineData("wids")]
    [InlineData("scp")]
    public async Task OnlyTheRolesClaimCarriesRoles(string claimType)
    {
        using ApiHarness harness = new(NashaEnvironment.Prod);

        GetRolesResponse response = await GetRolesAsync(
            harness,
            SignInWith(
                SignInProviders.Entra,
                ApiHarness.OwnerId,
                (claimType, "owner")
            )
        );

        Assert.Equal(["guest"], response.Roles);
    }

    [Theory]
    [InlineData("someone@example.com")]
    [InlineData("Skipper@Example.com")]
    public async Task AnEmailShapedUserDetailsWithoutAnObjectIdGetsNoRoles(
        string userDetails
    )
    {
        using ApiHarness harness = new(NashaEnvironment.Prod);

        GetRolesResponse response = await GetRolesAsync(
            harness,
            Body(
                $$"""{"identityProvider":"entra","userDetails":"{{userDetails}}","claims":[{"typ":"roles","val":"owner"}]}"""
            )
        );

        Assert.Empty(response.Roles);
    }

    [Fact]
    public async Task AnObjectIdThatDisagreesWithUserDetailsGetsNoRoles()
    {
        using ApiHarness harness = new(NashaEnvironment.Prod);

        GetRolesResponse response = await GetRolesAsync(
            harness,
            Body(
                $$"""{"identityProvider":"entra","userDetails":"{{ApiHarness.CrewId}}","claims":[{"typ":"oid","val":"{{ApiHarness.OwnerId}}"},{"typ":"roles","val":"owner"}]}"""
            )
        );

        Assert.Empty(response.Roles);
    }

    [Fact]
    public async Task AnUnknownProviderGetsNoRoles()
    {
        using ApiHarness harness = new(NashaEnvironment.Prod);

        Assert.Empty(
            (
                await GetRolesAsync(
                    harness,
                    SignIn("github", ApiHarness.OwnerId, "owner")
                )
            ).Roles
        );
        Assert.Empty(
            (
                await GetRolesAsync(
                    harness,
                    SignIn("aad", ApiHarness.OwnerId, "owner")
                )
            ).Roles
        );
    }

    [Fact]
    public async Task TheDevelopmentProviderGetsNoRolesOutsideLocal()
    {
        using ApiHarness test = new(NashaEnvironment.Test);
        using ApiHarness prod = new(NashaEnvironment.Prod);

        Assert.Empty(
            (
                await GetRolesAsync(
                    test,
                    SignIn(SignInProviders.Dev, ApiHarness.OwnerId, "owner")
                )
            ).Roles
        );
        Assert.Empty(
            (
                await GetRolesAsync(
                    prod,
                    SignIn(SignInProviders.Dev, ApiHarness.OwnerId, "owner")
                )
            ).Roles
        );
    }

    [Fact]
    public async Task TheDevelopmentProviderWorksInLocal()
    {
        using ApiHarness harness = new(NashaEnvironment.Local);

        Assert.Equal(
            ["owner"],
            (
                await GetRolesAsync(
                    harness,
                    SignIn(SignInProviders.Dev, ApiHarness.OwnerId, "owner")
                )
            ).Roles
        );
    }

    [Theory]
    [InlineData("")]
    [InlineData("not json")]
    [InlineData("[]")]
    [InlineData("""{"userId":"x","claims":[{"typ":"roles","val":"owner"}]}""")]
    [InlineData(
        """{"identityProvider":"entra","claims":{"typ":"roles","val":"owner"}}"""
    )]
    [InlineData(
        """{"identityProvider":"entra","userDetails":"aaaaaaaa-0000-4000-8000-000000000001","claims":[{"typ":"roles","val":5}]}"""
    )]
    [InlineData(
        """{"identityProvider":"entra","claims":[{"typ":"oid","val":"not-a-guid"},{"typ":"roles","val":"owner"}]}"""
    )]
    [InlineData(
        """{"identityProvider":"entra","claims":[{"typ":"oid","val":"00000000-0000-0000-0000-000000000000"},{"typ":"roles","val":"owner"}]}"""
    )]
    [InlineData(
        """{"identityProvider":"entra","claims":[{"typ":"roles","val":"owner"}]}"""
    )]
    [InlineData(
        """{"identityProvider":"entra","userDetails":"nobody","claims":[{"typ":"roles","val":"owner"}]}"""
    )]
    [InlineData(
        """{"identityProvider":"entra","identityProvider":"dev","userDetails":"aaaaaaaa-0000-4000-8000-000000000001","claims":[{"typ":"roles","val":"owner"}]}"""
    )]
    [InlineData(
        """{"identityProvider":"entra","claims":[{"typ":"oid","val":"aaaaaaaa-0000-4000-8000-000000000001"},{"typ":"oid","val":"aaaaaaaa-0000-4000-8000-000000000002"},{"typ":"roles","val":"owner"}]}"""
    )]
    public async Task UnreadableOrUnattributedRequestsGetNoRoles(string json)
    {
        using ApiHarness harness = new(NashaEnvironment.Prod);

        Assert.Empty((await GetRolesAsync(harness, Body(json))).Roles);
    }

    [Fact]
    public async Task WithoutAnObjectIdClaimUserDetailsNamesTheAccount()
    {
        using ApiHarness harness = new(NashaEnvironment.Prod);

        GetRolesResponse response = await GetRolesAsync(
            harness,
            Body(
                $$"""{"identityProvider":"entra","userDetails":"{{ApiHarness.CrewId}}","claims":[{"typ":"roles","val":"crew"}]}"""
            )
        );

        Assert.Equal(["crew"], response.Roles);
    }

    [Fact]
    public async Task AnOversizedRequestGetsNoRoles()
    {
        using ApiHarness harness = new(NashaEnvironment.Prod);
        string json =
            $$"""{"identityProvider":"entra","userDetails":"{{ApiHarness.OwnerId}}","claims":[{"typ":"roles","val":"owner"}],"accessToken":"{{new string('a', RolesApi.MaxRequestBytes)}}"}""";

        Assert.Empty((await GetRolesAsync(harness, Body(json))).Roles);
    }

    [Fact]
    public void TheResponseHasTheShapeStaticWebAppsRequires()
    {
        string json = JsonSerializer.Serialize(
            new GetRolesResponse(["crew", "owner"]),
            new JsonSerializerOptions(JsonSerializerDefaults.Web)
        );

        Assert.Equal("""{"roles":["crew","owner"]}""", json);
    }

    // Trial 2 diagnosis: the log names the claims Static Web Apps sent, but
    // never a claim value or the object id.
    [Fact]
    public async Task SignInShapeLogsClaimNamesButNoValues()
    {
        Guid objectId = Guid.NewGuid();
        FakeLogger<RolesApi> logger = new();
        RolesApi api = new(
            Options.Create(
                new NashaOptions { Environment = NashaEnvironment.Prod }
            ),
            new InMemoryPeopleStore(TimeProvider.System),
            logger
        );

        GetRolesResponse result = await api.GetRolesAsync(
            SignInWith(
                "entra",
                objectId,
                (
                    "http://schemas.microsoft.com/identity/claims/objectidentifier",
                    objectId.ToString("D")
                ),
                ("roles", "owner")
            ),
            CancellationToken.None
        );

        Assert.Equal(["owner"], result.Roles);
        string line = Assert
            .Single(logger.Collector.GetSnapshot(), record =>
                record.Message.Contains("claim types", StringComparison.Ordinal)
            )
            .Message;
        Assert.Contains(
            "http://schemas.microsoft.com/identity/claims/objectidentifier",
            line
        );
        Assert.Contains("roles", line);
        Assert.DoesNotContain(
            objectId.ToString("D"),
            line,
            StringComparison.OrdinalIgnoreCase
        );
        Assert.DoesNotContain("owner", line, StringComparison.Ordinal);
    }

    private const string SecretMessage = "secret-exception-message";

    private sealed class ThrowingRecorder(
        Exception exception,
        CancellationTokenSource? cancelFirst = null
    ) : IPeopleRecorder
    {
        public Task<SignInRecording> RecordAsync(
            PersonSignIn signIn,
            CancellationToken cancellationToken
        )
        {
            cancelFirst?.Cancel();
            throw exception;
        }
    }

    private static async Task<(
        GetRolesResponse Result,
        string Lines
    )> SignInWithFailureAsync(
        Exception failure,
        Guid objectId,
        CancellationTokenSource? cancelFirst = null
    )
    {
        FakeLogger<RolesApi> logger = new();
        RolesApi api = new(
            Options.Create(
                new NashaOptions { Environment = NashaEnvironment.Prod }
            ),
            new ThrowingRecorder(failure, cancelFirst),
            logger
        );

        GetRolesResponse result = await api.GetRolesAsync(
            SignInWith(
                "entra",
                objectId,
                ("name", "Sam Secret"),
                ("email", "sam@example.invalid"),
                ("roles", "owner")
            ),
            cancelFirst?.Token ?? CancellationToken.None
        );

        string lines = string.Join(
            "\n",
            logger
                .Collector.GetSnapshot()
                .Where(record =>
                    record.Level
                    == Microsoft.Extensions.Logging.LogLevel.Warning
                )
                .Select(record => record.Message)
        );
        // The person is named in the log; the exception's message never is.
        Assert.DoesNotContain(SecretMessage, lines, StringComparison.Ordinal);
        Assert.Contains(
            objectId.ToString("D"),
            lines,
            StringComparison.OrdinalIgnoreCase
        );
        Assert.Contains("Sam Secret", lines, StringComparison.Ordinal);
        Assert.Contains("sam@example.invalid", lines, StringComparison.Ordinal);
        Assert.Contains("roles=owner", lines, StringComparison.Ordinal);
        return (result, lines);
    }

    [Fact]
    public async Task ACosmosFailureLogsItsStatusAndSubStatusOnly()
    {
        CosmosException failure = new(
            SecretMessage,
            System.Net.HttpStatusCode.BadRequest,
            1001,
            "activity",
            1
        );

        (GetRolesResponse result, string lines) = await SignInWithFailureAsync(
            failure,
            Guid.NewGuid()
        );

        Assert.Equal(["owner"], result.Roles);
        Assert.Contains("CosmosException", lines);
        Assert.Contains("status 400", lines);
        Assert.Contains("substatus 1001", lines);
    }

    [Fact]
    public async Task AWrappedCosmosFailureIsStillDescribed()
    {
        CosmosException inner = new(
            SecretMessage,
            System.Net.HttpStatusCode.Forbidden,
            5300,
            "activity",
            1
        );

        (GetRolesResponse _, string lines) = await SignInWithFailureAsync(
            new InvalidOperationException(SecretMessage, inner),
            Guid.NewGuid()
        );

        Assert.Contains("status 403", lines);
    }

    [Fact]
    public async Task ACancellationLogsWhetherTheRequestWasCancelled()
    {
        using CancellationTokenSource source = new();
        (GetRolesResponse _, string timedOut) = await SignInWithFailureAsync(
            new TaskCanceledException(SecretMessage),
            Guid.NewGuid()
        );
        (GetRolesResponse result, string cut) = await SignInWithFailureAsync(
            new OperationCanceledException(SecretMessage),
            Guid.NewGuid(),
            source
        );

        Assert.Contains("request cancelled False", timedOut);
        Assert.Contains("TaskCanceledException", timedOut);
        Assert.Contains("request cancelled True", cut);
        Assert.Equal(["owner"], result.Roles);
    }

    [Fact]
    public async Task AnotherFailureLogsItsTypeOnly()
    {
        (GetRolesResponse result, string lines) = await SignInWithFailureAsync(
            new InvalidOperationException(SecretMessage),
            Guid.NewGuid()
        );

        Assert.Equal(["owner"], result.Roles);
        Assert.Contains("(InvalidOperationException)", lines);
        Assert.DoesNotContain("status", lines, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ASuccessfulSignInLogsWhoItWasAndWhetherItWasRecorded()
    {
        Guid objectId = Guid.NewGuid();
        FakeLogger<RolesApi> logger = new();
        InMemoryPeopleStore store = new(TimeProvider.System);
        RolesApi api = new(
            Options.Create(
                new NashaOptions { Environment = NashaEnvironment.Prod }
            ),
            store,
            logger
        );
        Stream Body() =>
            SignInWith(
                "entra",
                objectId,
                ("name", "Pat\nForged"),
                ("email", "pat@example.invalid"),
                ("roles", "editor")
            );

        await api.GetRolesAsync(Body(), CancellationToken.None);
        await api.GetRolesAsync(Body(), CancellationToken.None);

        List<string> lines = logger
            .Collector.GetSnapshot()
            .Select(record => record.Message)
            .Where(message =>
                message.StartsWith("Signed in:", StringComparison.Ordinal)
            )
            .ToList();
        Assert.Equal(2, lines.Count);
        Assert.Contains(
            "pat@example.invalid",
            lines[0],
            StringComparison.Ordinal
        );
        Assert.Contains(
            objectId.ToString("D"),
            lines[0],
            StringComparison.OrdinalIgnoreCase
        );
        Assert.Contains("roles=editor", lines[0], StringComparison.Ordinal);
        Assert.Contains("recorded=true", lines[0], StringComparison.Ordinal);
        Assert.Contains("recorded=false", lines[1], StringComparison.Ordinal);
        Assert.DoesNotContain('\n', lines[0]);
        Assert.DoesNotContain(
            "accessToken",
            string.Join(' ', lines),
            StringComparison.Ordinal
        );
    }
}
