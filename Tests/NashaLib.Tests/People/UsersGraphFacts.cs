/*
 * Module Name
 *
 *      UsersGraphFacts.cs
 *
 * Abstract
 *
 *      The Graph client over a fake HttpMessageHandler (paging, retry on 429
 *      and 503, request shapes), the pure user rules, the per-profile
 *      credential and the sign-in checks. No test touches the network.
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
using System.Net;
using System.Net.Http;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using Azure.Core;
using Microsoft.IdentityModel.JsonWebTokens;
using NashaLib.Common;
using NashaLib.People;
using NashaLib.People.Sources.Entra;
using Xunit;

namespace NashaLib.Tests;

public class UsersGraphFacts
{
    private sealed class ScriptedHandler(
        params Func<HttpRequestMessage, HttpResponseMessage>[] replies
    ) : HttpMessageHandler
    {
        private int _next;

        public List<(
            HttpMethod Method,
            string Url,
            string? Body
        )> Requests { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken
        )
        {
            Requests.Add(
                (
                    request.Method,
                    request.RequestUri!.ToString(),
                    request.Content is null
                        ? null
                        : await request.Content.ReadAsStringAsync(
                            cancellationToken
                        )
                )
            );
            return replies[Math.Min(_next++, replies.Length - 1)](request);
        }
    }

    private static HttpResponseMessage Json(
        string json,
        HttpStatusCode status = HttpStatusCode.OK
    ) =>
        new(status)
        {
            Content = new StringContent(
                json,
                System.Text.Encoding.UTF8,
                "application/json"
            ),
        };

    private static (GraphEntraDirectory Directory, FakePause Pause) Client(
        ScriptedHandler handler
    )
    {
        FixedTimeProvider clock = new(
            new DateTimeOffset(2026, 12, 9, 15, 0, 0, TimeSpan.Zero)
        );
        FakePause pause = new(clock);
        GraphEntraDirectory directory = new(
            new HttpClient(handler),
            _ => Task.FromResult("test-token"),
            new SignedInAdmin("t", "admin-1", "Admin"),
            pause,
            clock
        );
        return (directory, pause);
    }

    private const string OneUser =
        """{"id":"u1","displayName":"A","createdDateTime":"2026-12-01T10:00:00Z","userType":"Member","identities":[{"signInType":"federated","issuer":"mail","issuerAssignedId":"a@example.com"}]}""";

    [Fact]
    public async Task ARateLimitedCallWaitsForRetryAfterThenSucceeds()
    {
        HttpResponseMessage limited = Json(
            """{"error":{"code":"TooManyRequests","message":"slow down"}}""",
            HttpStatusCode.TooManyRequests
        );
        limited.Headers.RetryAfter =
            new System.Net.Http.Headers.RetryConditionHeaderValue(
                TimeSpan.FromSeconds(7)
            );
        ScriptedHandler handler = new(
            _ => limited,
            _ => Json($$"""{"value":[{{OneUser}}]}""")
        );
        (GraphEntraDirectory directory, FakePause pause) = Client(handler);

        IReadOnlyList<DirectoryUser> users = await directory.ListUsersAsync(
            CancellationToken.None
        );

        Assert.Single(users);
        Assert.Equal(2, handler.Requests.Count);
        Assert.Equal([TimeSpan.FromSeconds(7)], pause.Pauses);
    }

    [Fact]
    public async Task AnUnavailableServiceIsRetriedWithBackoffAndGivesUpAfterFourTries()
    {
        ScriptedHandler handler = new(_ =>
            Json("{}", HttpStatusCode.ServiceUnavailable)
        );
        (GraphEntraDirectory directory, FakePause pause) = Client(handler);

        EntraDirectoryException failure =
            await Assert.ThrowsAsync<EntraDirectoryException>(() =>
                directory.ListUsersAsync(CancellationToken.None)
            );

        Assert.Equal(503, failure.StatusCode);
        Assert.Equal(GraphEntraDirectory.MaxTries, handler.Requests.Count);
        Assert.Equal(
            [
                TimeSpan.FromSeconds(1),
                TimeSpan.FromSeconds(2),
                TimeSpan.FromSeconds(4),
            ],
            pause.Pauses
        );
    }

    [Fact]
    public async Task PagesAreFollowedThroughNextLink()
    {
        ScriptedHandler handler = new(
            _ =>
                Json(
                    $$"""{"value":[{{OneUser}}],"@odata.nextLink":"https://graph.microsoft.com/v1.0/users?$skiptoken=abc"}"""
                ),
            _ =>
                Json(
                    $$"""{"value":[{{OneUser.Replace("u1", "u2", StringComparison.Ordinal)}}]}"""
                )
        );
        (GraphEntraDirectory directory, FakePause _) = Client(handler);

        IReadOnlyList<DirectoryUser> users = await directory.ListUsersAsync(
            CancellationToken.None
        );

        Assert.Equal(["u1", "u2"], users.Select(user => user.Id));
        Assert.Equal(
            "https://graph.microsoft.com/v1.0/users?$skiptoken=abc",
            handler.Requests[1].Url
        );
        Assert.Equal(
            new DateTimeOffset(2026, 12, 1, 10, 0, 0, TimeSpan.Zero),
            users[0].CreatedAt
        );
    }

    [Fact]
    public async Task AFailureNamesTheStatusAndNeverTheToken()
    {
        ScriptedHandler handler = new(_ =>
            Json(
                """{"error":{"code":"Authorization_RequestDenied","message":"Insufficient privileges."}}""",
                HttpStatusCode.Forbidden
            )
        );
        (GraphEntraDirectory directory, FakePause _) = Client(handler);

        EntraDirectoryException failure =
            await Assert.ThrowsAsync<EntraDirectoryException>(() =>
                directory.ListUsersAsync(CancellationToken.None)
            );

        Assert.Equal(403, failure.StatusCode);
        Assert.Contains("Authorization_RequestDenied", failure.Message);
        Assert.DoesNotContain("test-token", failure.Message);
    }

    [Fact]
    public async Task TheSignUpFlowIsFoundByNameAndTogglingSendsTheBetaBody()
    {
        ScriptedHandler handler = new(
            _ =>
                Json(
                    """{"value":[{"id":"f1","displayName":"other"},{"id":"f2","displayName":"svnasha-signin"}]}"""
                ),
            _ =>
                Json(
                    """{"id":"f2","onInteractiveAuthFlowStart":{"isSignUpAllowed":true}}"""
                ),
            _ => new HttpResponseMessage(HttpStatusCode.NoContent)
        );
        (GraphEntraDirectory directory, FakePause _) = Client(handler);

        SignUpFlow? flow = await directory.FindSignUpFlowAsync(
            "svnasha-signin",
            CancellationToken.None
        );
        await directory.SetSignUpAllowedAsync(
            "f2",
            false,
            CancellationToken.None
        );

        Assert.Equal(new SignUpFlow("f2", "svnasha-signin", true), flow);
        (HttpMethod Method, string Url, string? Body) patch = handler.Requests[
            2
        ];
        Assert.Equal(HttpMethod.Patch, patch.Method);
        Assert.Equal(
            "https://graph.microsoft.com/beta/identity/authenticationEventsFlows/f2",
            patch.Url
        );
        JsonNode body = JsonNode.Parse(patch.Body!)!;
        Assert.Equal(
            "#microsoft.graph.externalUsersSelfServiceSignUpEventsFlow",
            body["@odata.type"]!.GetValue<string>()
        );
        Assert.Equal(
            "#microsoft.graph.onInteractiveAuthFlowStartExternalUsersSelfServiceSignUp",
            body["onInteractiveAuthFlowStart"]![
                "@odata.type"
            ]!.GetValue<string>()
        );
        Assert.False(
            body["onInteractiveAuthFlowStart"]![
                "isSignUpAllowed"
            ]!.GetValue<bool>()
        );
    }

    [Fact]
    public async Task CreatingAUserSendsNoPasswordProfile()
    {
        ScriptedHandler handler = new(_ =>
            Json(OneUser, HttpStatusCode.Created)
        );
        (GraphEntraDirectory directory, FakePause _) = Client(handler);

        await directory.CreateUserAsync(
            new NewMember(
                "A",
                [new DirectoryIdentity("federated", "mail", "a@example.com")]
            ),
            CancellationToken.None
        );

        JsonNode body = JsonNode.Parse(handler.Requests[0].Body!)!;
        Assert.Null(body["passwordProfile"]);
        Assert.Equal("Member", body["userType"]!.GetValue<string>());
        Assert.True(body["accountEnabled"]!.GetValue<bool>());
        Assert.Equal(
            "mail",
            body["identities"]![0]!["issuer"]!.GetValue<string>()
        );
    }

    [Theory]
    [InlineData("federated", "mail", "a@x.org", IdentityKind.CodeAccount)]
    [InlineData(
        "federated",
        "MicrosoftAccount",
        "a@x.org",
        IdentityKind.MicrosoftAccount
    )]
    [InlineData("federated", "google.com", "a@x.org", IdentityKind.Google)]
    [InlineData(
        "emailAddress",
        "svnasha.onmicrosoft.com",
        "a@x.org",
        IdentityKind.PasswordAccount
    )]
    [InlineData(
        "userPrincipalName",
        "svnasha.onmicrosoft.com",
        "a#EXT#@svnasha.onmicrosoft.com",
        IdentityKind.Other
    )]
    public void IdentitiesAreClassifiedByIssuer(
        string signInType,
        string issuer,
        string id,
        IdentityKind expected
    )
    {
        DirectoryUser user = new(
            "u",
            null,
            null,
            null,
            null,
            [new DirectoryIdentity(signInType, issuer, id)]
        );

        Assert.Equal(expected, UserRules.Classify(user));
    }

    [Theory]
    [InlineData("  Name@Example.COM ", true, "name@example.com")]
    [InlineData("a@b.co", true, "a@b.co")]
    [InlineData("Name <a@b.co>", false, "")]
    [InlineData("a@b", false, "")]
    [InlineData("a b@c.de", false, "")]
    [InlineData("a@b.co;c@d.ef", false, "")]
    [InlineData("", false, "")]
    public void EmailsMustBePlainAddresses(
        string text,
        bool valid,
        string normalised
    )
    {
        Assert.Equal(
            valid,
            UserRules.TryNormaliseEmail(text, out string? email)
        );
        Assert.Equal(normalised, email);
    }

    [Fact]
    public void TheUpnShapeIsLearnedFromACodeAccountAndReappliedExactly()
    {
        Assert.True(
            UserRules.TryDeriveUpnPattern(
                "shannon.sample@outlook.com",
                "shannon.sample_outlook.com#EXT#@svnasha.onmicrosoft.com",
                out string? pattern
            )
        );
        Assert.Equal("{local}_{domain}#EXT#@svnasha.onmicrosoft.com", pattern);
        Assert.Equal(
            "pat_example.org#EXT#@svnasha.onmicrosoft.com",
            UserRules.ApplyUpnPattern(pattern, "pat@example.org", Guid.Empty)
        );
    }

    private const string TemplateGuid = "7c9e6679-7425-40de-944b-e07fc1f90ae7";

    [Fact]
    public void AGuidShapedUpnIsLearnedAsGuidAndEachApplyUsesTheFreshGuid()
    {
        Assert.True(
            UserRules.TryDeriveGuidPattern(
                $"{TemplateGuid}@svnasha.onmicrosoft.com",
                "svnasha.onmicrosoft.com",
                out string? pattern
            )
        );
        Assert.Equal("{guid}@svnasha.onmicrosoft.com", pattern);
        string first = UserRules.ApplyUpnPattern(
            pattern,
            "pat@example.org",
            new Guid("00000000-0000-4000-8000-000000000001")
        );
        string second = UserRules.ApplyUpnPattern(
            pattern,
            "pat@example.org",
            new Guid("00000000-0000-4000-8000-000000000002")
        );
        Assert.Equal(
            "00000000-0000-4000-8000-000000000001@svnasha.onmicrosoft.com",
            first
        );
        Assert.NotEqual(first, second);
        Assert.DoesNotContain(TemplateGuid, first, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("alice.tan_outlook.com#EXT#@svnasha.onmicrosoft.com")]
    [InlineData("7c9e6679-7425-40de-944b-e07fc1f90ae7@other.example")]
    [InlineData("not-a-guid@svnasha.onmicrosoft.com")]
    [InlineData(
        "7c9e6679-7425-40de-944b-e07fc1f90ae7#EXT#@svnasha.onmicrosoft.com"
    )]
    public void OnlyAGuidAtTheDefaultDomainIsAGuidTemplate(string upn)
    {
        Assert.False(
            UserRules.TryDeriveGuidPattern(
                upn,
                "svnasha.onmicrosoft.com",
                out _
            )
        );
    }

    [Fact]
    public void TheUpnShapeMaskHidesLettersAndDigits()
    {
        Assert.Equal(
            "99999999-9999-9999-9999-999999999999@svnasha.onmicrosoft.com",
            UserRules.MaskUpnShape(
                "12345678-1234-4234-8234-123456789012@svnasha.onmicrosoft.com"
            )
        );
        Assert.Equal(
            "aaaaa.aaa_aaaaaaa.aaa#aaa#@svnasha.onmicrosoft.com",
            UserRules.MaskUpnShape(
                "alice.tan_outlook.com#EXT#@svnasha.onmicrosoft.com"
            )
        );
    }

    [Fact]
    public void ARealCodeAccountAndAMicrosoftAdminAreClassifiedApart()
    {
        DirectoryUser code = new(
            "u1",
            "A",
            null,
            "Member",
            null,
            [
                new DirectoryIdentity("federated", "mail", "a@example.org"),
                new DirectoryIdentity(
                    "userPrincipalName",
                    "svnasha.onmicrosoft.com",
                    $"{TemplateGuid}@svnasha.onmicrosoft.com"
                ),
            ]
        );
        DirectoryUser admin = new(
            "u2",
            "B",
            null,
            "Member",
            null,
            [
                new DirectoryIdentity(
                    "federated",
                    "MicrosoftAccount",
                    "b@outlook.com"
                ),
                new DirectoryIdentity(
                    "userPrincipalName",
                    "svnasha.onmicrosoft.com",
                    "b_outlook.com#EXT#@svnasha.onmicrosoft.com"
                ),
            ]
        );

        Assert.Equal(IdentityKind.CodeAccount, UserRules.Classify(code));
        Assert.Equal(IdentityKind.MicrosoftAccount, UserRules.Classify(admin));
    }

    [Fact]
    public void AShortLocalPartIsNotTrustedAsAPatternAndAnUnrelatedUpnIsRefused()
    {
        Assert.False(
            UserRules.TryDeriveUpnPattern(
                "a@x.org",
                "svnasha-a@svnasha.onmicrosoft.com",
                out _
            )
        );
        Assert.False(
            UserRules.TryDeriveUpnPattern(
                "shannon.sample@outlook.com",
                "9f8e7d6c@svnasha.onmicrosoft.com",
                out _
            )
        );
    }

    private sealed class ProbeCredential : TokenCredential
    {
        public List<string?> Seen { get; } = [];

        public override AccessToken GetToken(
            TokenRequestContext requestContext,
            CancellationToken cancellationToken
        )
        {
            Seen.Add(
                Environment.GetEnvironmentVariable(
                    ProfileCredential.ConfigDirVariable
                )
            );
            return new AccessToken("t", DateTimeOffset.UtcNow.AddHours(1));
        }

        public override ValueTask<AccessToken> GetTokenAsync(
            TokenRequestContext requestContext,
            CancellationToken cancellationToken
        ) => ValueTask.FromResult(GetToken(requestContext, cancellationToken));
    }

    [Fact]
    public async Task TheProfileCredentialSetsTheVariableOnlyWhileFetchingAndRestoresIt()
    {
        string? before = Environment.GetEnvironmentVariable(
            ProfileCredential.ConfigDirVariable
        );
        Environment.SetEnvironmentVariable(
            ProfileCredential.ConfigDirVariable,
            "/original"
        );
        try
        {
            ProbeCredential probe = new();
            ProfileCredential tenantProfile = new("/tenant-profile", probe);
            ProfileCredential defaultProfile = new(null, probe);

            await tenantProfile.GetTokenAsync(
                new TokenRequestContext(["scope"]),
                CancellationToken.None
            );
            tenantProfile.GetToken(
                new TokenRequestContext(["scope"]),
                CancellationToken.None
            );
            await defaultProfile.GetTokenAsync(
                new TokenRequestContext(["scope"]),
                CancellationToken.None
            );

            Assert.Equal(
                ["/tenant-profile", "/tenant-profile", null],
                probe.Seen
            );
            Assert.Equal(
                "/original",
                Environment.GetEnvironmentVariable(
                    ProfileCredential.ConfigDirVariable
                )
            );
        }
        finally
        {
            Environment.SetEnvironmentVariable(
                ProfileCredential.ConfigDirVariable,
                before
            );
        }
    }

    [Fact]
    public async Task TheProfileCredentialRestoresTheVariableWhenTheFetchFails()
    {
        string? before = Environment.GetEnvironmentVariable(
            ProfileCredential.ConfigDirVariable
        );
        try
        {
            Environment.SetEnvironmentVariable(
                ProfileCredential.ConfigDirVariable,
                "/original"
            );
            ProfileCredential failing = new(
                "/tenant-profile",
                new FailingCredential()
            );

            await Assert.ThrowsAsync<InvalidOperationException>(async () =>
                await failing.GetTokenAsync(
                    new TokenRequestContext(["scope"]),
                    CancellationToken.None
                )
            );

            Assert.Equal(
                "/original",
                Environment.GetEnvironmentVariable(
                    ProfileCredential.ConfigDirVariable
                )
            );
        }
        finally
        {
            Environment.SetEnvironmentVariable(
                ProfileCredential.ConfigDirVariable,
                before
            );
        }
    }

    private sealed class FailingCredential : TokenCredential
    {
        public override AccessToken GetToken(
            TokenRequestContext requestContext,
            CancellationToken cancellationToken
        ) => throw new InvalidOperationException("no");

        public override ValueTask<AccessToken> GetTokenAsync(
            TokenRequestContext requestContext,
            CancellationToken cancellationToken
        ) => throw new InvalidOperationException("no");
    }

    private sealed class FixedCredential(string tenant) : TokenCredential
    {
        public override AccessToken GetToken(
            TokenRequestContext requestContext,
            CancellationToken cancellationToken
        ) =>
            new(
                new JsonWebTokenHandler().CreateToken(
                    $$"""{"tid":"{{tenant}}","oid":"admin-1","name":"Admin"}"""
                ),
                DateTimeOffset.UtcNow.AddHours(1)
            );

        public override ValueTask<AccessToken> GetTokenAsync(
            TokenRequestContext requestContext,
            CancellationToken cancellationToken
        ) => ValueTask.FromResult(GetToken(requestContext, cancellationToken));
    }

    private static EntraConnector ConnectorFor(string tokenTenant)
    {
        FixedTimeProvider clock = new(DateTimeOffset.UnixEpoch);
        return new EntraConnector(new FakePause(clock), clock, (_, _) =>
            new FixedCredential(tokenTenant)
        );
    }

    [Fact]
    public async Task ATokenFromAnotherTenantIsRefused()
    {
        string folder = System.IO.Directory.CreateTempSubdirectory().FullName;
        try
        {
            Result<IEntraDirectory> result = await ConnectorFor("other-tenant")
                .ConnectAsync(
                    new UsersConnection("svnasha-tenant", folder),
                    CancellationToken.None
                );

            Assert.Equal(ErrorKind.Forbidden, result.Error!.Kind);
            Assert.Contains("different tenant", result.Error!.Message);
            Assert.DoesNotContain("other-tenant", result.Error!.Message);
            Assert.DoesNotContain("svnasha-tenant", result.Error!.Message);
        }
        finally
        {
            System.IO.Directory.Delete(folder);
        }
    }

    [Fact]
    public async Task ATokenFromTheRightTenantConnects()
    {
        string folder = System.IO.Directory.CreateTempSubdirectory().FullName;
        try
        {
            Result<IEntraDirectory> result = await ConnectorFor(
                    "svnasha-tenant"
                )
                .ConnectAsync(
                    new UsersConnection("SVNASHA-TENANT", folder),
                    CancellationToken.None
                );

            Assert.True(result.IsSuccess);
        }
        finally
        {
            System.IO.Directory.Delete(folder);
        }
    }

    [Fact]
    public async Task AMissingProfileFolderSaysHowToLogIn()
    {
        string missing = Path.Combine(
            Path.GetTempPath(),
            "nasha-missing-" + Guid.NewGuid().ToString("N")
        );

        Result<IEntraDirectory> result = await ConnectorFor("t")
            .ConnectAsync(
                new UsersConnection("t", missing),
                CancellationToken.None
            );

        Assert.Equal(ErrorKind.Forbidden, result.Error!.Kind);
        Assert.Contains(
            "az login --allow-no-subscriptions --tenant",
            result.Error!.Message
        );
        Assert.Contains("AZURE_CONFIG_DIR", result.Error!.Message);
    }

    [Fact]
    public async Task AMissingTenantIsAskedFor()
    {
        string folder = System.IO.Directory.CreateTempSubdirectory().FullName;
        try
        {
            Result<IEntraDirectory> result = await ConnectorFor("t")
                .ConnectAsync(
                    new UsersConnection(null, folder),
                    CancellationToken.None
                );

            Assert.Equal(ErrorKind.Validation, result.Error!.Kind);
            Assert.Contains("NASHA_ENTRA_TENANT_ID", result.Error!.Message);
        }
        finally
        {
            System.IO.Directory.Delete(folder);
        }
    }
}
