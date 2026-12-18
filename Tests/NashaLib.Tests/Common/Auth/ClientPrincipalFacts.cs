/*
 * Module Name
 *
 *      ClientPrincipalFacts.cs
 *
 * Reference
 *
 *      docs/architecture/people/people.md section 5
 *
 * Abstract
 *
 *      x-ms-client-principal parsing is strict (anything malformed, missing or
 *      unknown is anonymous), and only the four app role names in userRoles
 *      count, with an account, as Static Web Apps set them.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Microsoft.AspNetCore.Http;
using NashaApi.Apis;
using NashaApi.Helpers;
using NashaLib.Common;
using Xunit;

namespace NashaLib.Tests;

public class ClientPrincipalFacts
{
    private const string OwnerOid = "aaaaaaaa-0000-4000-8000-000000000001";

    private static string Header(
        string provider = SignInProviders.Entra,
        string userDetails = OwnerOid,
        object? userRoles = null
    ) =>
        ApiHarness.EncodeHeader(
            new
            {
                identityProvider = provider,
                userId = "d41d8cd98f00b204e9800998ecf8427e",
                userDetails,
                userRoles = userRoles ?? new[] { "anonymous", "authenticated" },
            }
        );

    [Fact]
    public void AnEntraPrincipalIsSignedIn()
    {
        NashaPrincipal principal = ClientPrincipalHeader.Parse(
            Header(),
            NashaEnvironment.Prod
        );

        Assert.True(principal.IsAuthenticated);
        Assert.Equal(OwnerOid, principal.User?.Value);
        Assert.Equal(SignInProviders.Entra, principal.IdentityProvider);
        Assert.Equal(new HashSet<Role> { Role.Guest }, principal.Roles);
    }

    // Security review finding 3: an email-shaped principal (forged, or a wrong
    // nameClaimType) gets no identity at all.
    [Theory]
    [InlineData("someone@example.com")]
    [InlineData("Someone@Example.com")]
    public void AnEmailUserDetailsIsAnonymous(string userDetails)
    {
        Assert.False(
            ClientPrincipalHeader
                .Parse(Header(userDetails: userDetails), NashaEnvironment.Prod)
                .IsAuthenticated
        );
    }

    [Theory]
    [InlineData(NashaEnvironment.Local, true)]
    [InlineData(NashaEnvironment.Test, false)]
    [InlineData(NashaEnvironment.Prod, false)]
    public void TheDevelopmentProviderCountsOnlyInLocal(
        NashaEnvironment environment,
        bool accepted
    )
    {
        Assert.Equal(
            accepted,
            ClientPrincipalHeader
                .Parse(Header(SignInProviders.Dev), environment)
                .IsAuthenticated
        );
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("not base64!")]
    [InlineData("e30")] // "{}" without padding
    [InlineData("e30=")] // {}
    [InlineData("W10=")] // []
    [InlineData("bnVsbA==")] // null
    [InlineData("eyJpZGVudGl0eVByb3ZpZGVyIjoi")] // truncated JSON
    public void MalformedHeadersAreAnonymous(string? encoded)
    {
        Assert.Same(
            NashaPrincipal.Anonymous,
            ClientPrincipalHeader.Parse(encoded, NashaEnvironment.Local)
        );
    }

    [Fact]
    public void InvalidUtf8IsAnonymous()
    {
        string encoded = Convert.ToBase64String([
            0x7b,
            0x22,
            0xff,
            0xfe,
            0x22,
            0x7d,
        ]);

        Assert.False(
            ClientPrincipalHeader
                .Parse(encoded, NashaEnvironment.Local)
                .IsAuthenticated
        );
    }

    [Fact]
    public void AnOversizedHeaderIsRefusedUnread()
    {
        string huge = ApiHarness.EncodeHeader(
            new
            {
                identityProvider = SignInProviders.Entra,
                userId = "x",
                userDetails = OwnerOid,
                padding = new string(
                    'a',
                    ClientPrincipalHeader.MaxEncodedLength
                ),
            }
        );

        Assert.False(
            ClientPrincipalHeader
                .Parse(huge, NashaEnvironment.Prod)
                .IsAuthenticated
        );
    }

    [Theory]
    [InlineData("github")]
    [InlineData("aad")]
    [InlineData("Entra")]
    [InlineData("entramfa")]
    [InlineData("")]
    public void UnknownProvidersAreAnonymous(string provider)
    {
        Assert.False(
            ClientPrincipalHeader
                .Parse(Header(provider), NashaEnvironment.Prod)
                .IsAuthenticated
        );
    }

    [Theory]
    [InlineData("")]
    [InlineData("someone")]
    [InlineData("00000000-0000-0000-0000-000000000000")]
    [InlineData("Someone <someone@example.com>")]
    public void UserDetailsThatIsNotAnObjectIdIsAnonymous(string userDetails)
    {
        Assert.False(
            ClientPrincipalHeader
                .Parse(Header(userDetails: userDetails), NashaEnvironment.Prod)
                .IsAuthenticated
        );
    }

    [Theory]
    [InlineData(
        """{"identityProvider":"entra","userDetails":"aaaaaaaa-0000-4000-8000-000000000001"}"""
    )]
    [InlineData("""{"identityProvider":"entra","userId":"x"}""")]
    [InlineData(
        """{"userId":"x","userDetails":"aaaaaaaa-0000-4000-8000-000000000001"}"""
    )]
    [InlineData(
        """{"identityProvider":5,"userId":"x","userDetails":"aaaaaaaa-0000-4000-8000-000000000001"}"""
    )]
    [InlineData(
        """{"identityProvider":"entra","userId":"x","userDetails":["aaaaaaaa-0000-4000-8000-000000000001"]}"""
    )]
    [InlineData(
        """{"identityProvider":"entra","userId":"x","userDetails":"aaaaaaaa-0000-4000-8000-000000000001","userRoles":"owner"}"""
    )]
    public void MissingOrMistypedFieldsAreAnonymous(string json)
    {
        string encoded = Convert.ToBase64String(Encoding.UTF8.GetBytes(json));

        Assert.False(
            ClientPrincipalHeader
                .Parse(encoded, NashaEnvironment.Prod)
                .IsAuthenticated
        );
    }

    [Fact]
    public void DuplicatePropertiesAreTamperingAndAnonymous()
    {
        const string json =
            """{"identityProvider":"entra","identityProvider":"dev","userId":"x","userDetails":"aaaaaaaa-0000-4000-8000-000000000001"}""";
        string encoded = Convert.ToBase64String(Encoding.UTF8.GetBytes(json));

        Assert.False(
            ClientPrincipalHeader
                .Parse(encoded, NashaEnvironment.Prod)
                .IsAuthenticated
        );
    }

    // UserRoles is what Static Web Apps set from the roles function at sign-in.
    [Fact]
    public void TheAppRolesInUserRolesCount()
    {
        NashaPrincipal principal = ClientPrincipalHeader.Parse(
            Header(
                userRoles: new[]
                {
                    "anonymous",
                    "authenticated",
                    "owner",
                    "crew",
                }
            ),
            NashaEnvironment.Prod
        );

        Assert.Equal(
            new HashSet<Role> { Role.Owner, Role.Crew },
            principal.Roles
        );
    }

    [Fact]
    public void UnknownOrMiscasedRoleNamesDontCount()
    {
        NashaPrincipal principal = ClientPrincipalHeader.Parse(
            Header(
                userRoles: new[]
                {
                    "anonymous",
                    "authenticated",
                    "Owner",
                    "admin",
                    "public",
                    "owner ",
                    "shorecontact",
                }
            ),
            NashaEnvironment.Prod
        );

        Assert.True(principal.IsAuthenticated);
        Assert.Equal(new HashSet<Role> { Role.Guest }, principal.Roles);
    }

    // Guest is derived from "no app role", never read from the header; a real
    // role replaces it.
    [Fact]
    public void GuestIsDerivedAndAnAppRoleReplacesIt()
    {
        NashaPrincipal guest = ClientPrincipalHeader.Parse(
            Header(userRoles: new[] { "anonymous", "authenticated", "guest" }),
            NashaEnvironment.Prod
        );
        NashaPrincipal crew = ClientPrincipalHeader.Parse(
            Header(userRoles: new[] { "authenticated", "guest", "crew" }),
            NashaEnvironment.Prod
        );

        Assert.Equal(new HashSet<Role> { Role.Guest }, guest.Roles);
        Assert.Equal(new HashSet<Role> { Role.Crew }, crew.Roles);
        Assert.Empty(NashaPrincipal.Anonymous.Roles);
    }

    [Fact]
    public void NoUserRolesMeansSignedInWithNoRoles()
    {
        string encoded = ApiHarness.EncodeHeader(
            new
            {
                identityProvider = SignInProviders.Entra,
                userId = "x",
                userDetails = OwnerOid,
            }
        );
        NashaPrincipal principal = ClientPrincipalHeader.Parse(
            encoded,
            NashaEnvironment.Prod
        );

        Assert.True(principal.IsAuthenticated);
        Assert.Equal(new HashSet<Role> { Role.Guest }, principal.Roles);
    }

    [Theory]
    [InlineData(
        """{"identityProvider":"entra","userId":"x","userDetails":"aaaaaaaa-0000-4000-8000-000000000001","userRoles":["owner",4]}"""
    )]
    [InlineData(
        """{"identityProvider":"entra","userId":"x","userDetails":"aaaaaaaa-0000-4000-8000-000000000001","userRoles":[["owner"]]}"""
    )]
    [InlineData(
        """{"identityProvider":"entra","userId":"x","userDetails":"aaaaaaaa-0000-4000-8000-000000000001","userRoles":{"owner":true}}"""
    )]
    public void MalformedUserRolesMakeTheWholeHeaderAnonymous(string json)
    {
        NashaPrincipal principal = ClientPrincipalHeader.Parse(
            Convert.ToBase64String(Encoding.UTF8.GetBytes(json)),
            NashaEnvironment.Prod
        );

        Assert.Same(NashaPrincipal.Anonymous, principal);
    }

    [Fact]
    public void TooManyUserRolesIsAnonymous()
    {
        string[] roles = Enumerable
            .Repeat("crew", ClientPrincipalHeader.MaxRoles + 1)
            .Prepend("owner")
            .ToArray();

        Assert.False(
            ClientPrincipalHeader
                .Parse(Header(userRoles: roles), NashaEnvironment.Prod)
                .IsAuthenticated
        );
    }

    [Fact]
    public void RolesNeverCountWithoutAnAccount()
    {
        // Same roles, but userDetails isn't an object id: no account, so no
        // roles either.
        NashaPrincipal principal = ClientPrincipalHeader.Parse(
            Header(
                userDetails: "someone@example.com",
                userRoles: new[] { "authenticated", "owner" }
            ),
            NashaEnvironment.Prod
        );

        Assert.Same(NashaPrincipal.Anonymous, principal);
        Assert.Empty(principal.Roles);
    }

    [Fact]
    public void TheDevelopmentProvidersRolesCountOnlyInLocal()
    {
        string header = Header(
            SignInProviders.Dev,
            userRoles: new[] { "authenticated", "owner" }
        );

        Assert.Contains(
            Role.Owner,
            ClientPrincipalHeader.Parse(header, NashaEnvironment.Local).Roles
        );
        Assert.Empty(
            ClientPrincipalHeader.Parse(header, NashaEnvironment.Test).Roles
        );
        Assert.Empty(
            ClientPrincipalHeader.Parse(header, NashaEnvironment.Prod).Roles
        );
    }

    [Fact]
    public void MeReportsTheHeadersRoles()
    {
        using ApiHarness harness = new ApiHarness(NashaEnvironment.Prod);
        NashaPrincipal principal = ClientPrincipalHeader.Parse(
            Header(userRoles: new[] { "authenticated", "editor" }),
            NashaEnvironment.Prod
        );

        MeResponse me = harness.Get<MeApi>().Get(principal);

        Assert.True(me.SignedIn);
        Assert.Equal(OwnerOid, me.Id);
        Assert.Equal(["editor"], me.Roles);
    }

    [Fact]
    public void MeForAnAnonymousCallerHasNoIdAndNoRoles()
    {
        using ApiHarness harness = new ApiHarness(NashaEnvironment.Prod);

        MeResponse me = harness.Get<MeApi>().Get(NashaPrincipal.Anonymous);

        Assert.False(me.SignedIn);
        Assert.Null(me.Id);
        Assert.Empty(me.Roles);
    }

    [Fact]
    public void TheReaderRefusesRepeatedHeaders()
    {
        using ApiHarness harness = new ApiHarness(NashaEnvironment.Prod);
        PrincipalReader reader = harness.Get<PrincipalReader>();
        DefaultHttpContext context = new();

        context.Request.Headers[ClientPrincipalHeader.Name] = Header();
        Assert.True(reader.Read(context.Request).IsAuthenticated);

        context.Request.Headers[ClientPrincipalHeader.Name] = new[]
        {
            Header(),
            Header(),
        };
        Assert.False(reader.Read(context.Request).IsAuthenticated);

        context.Request.Headers.Remove(ClientPrincipalHeader.Name);
        Assert.False(reader.Read(context.Request).IsAuthenticated);
    }

    [Fact]
    public void EncodeProducesWhatParseAccepts()
    {
        string encoded = ClientPrincipalHeader.Encode(
            SignInProviders.Entra,
            "x",
            OwnerOid,
            [Role.Owner, Role.Crew, Role.Owner]
        );
        NashaPrincipal principal = ClientPrincipalHeader.Parse(
            encoded,
            NashaEnvironment.Prod
        );

        Assert.Equal(OwnerOid, principal.User?.Value);
        Assert.Equal(
            new HashSet<Role> { Role.Owner, Role.Crew },
            principal.Roles
        );
    }
}
