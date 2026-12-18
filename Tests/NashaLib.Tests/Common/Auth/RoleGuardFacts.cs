/*
 * Module Name
 *
 *      RoleGuardFacts.cs
 *
 * Reference
 *
 *      docs/architecture/people/people.md section 5
 *
 * Abstract
 *
 *      RoleGuard: roles come only from the signed-in principal (the app roles
 *      Static Web Apps set at sign-in, people section 5); anonymous callers get
 *      Public only; higher roles include lower ones.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using NashaApi.Helpers;
using NashaLib.Common;
using Xunit;

namespace NashaLib.Tests;

public class RoleGuardFacts
{
    private static readonly RoleGuard _guard = new();

    [Fact]
    public void AnonymousCallersAreForbiddenAnythingButPublic()
    {
        Assert.True(
            _guard.RequireRole(NashaPrincipal.Anonymous, Role.Public).IsSuccess
        );

        Result<IReadOnlySet<Role>> crew = _guard.RequireRole(
            NashaPrincipal.Anonymous,
            Role.Crew
        );
        Assert.Equal(ErrorKind.Forbidden, crew.Error?.Kind);
        Assert.Contains(
            "Sign in",
            crew.Error?.Message,
            StringComparison.Ordinal
        );
    }

    [Fact]
    public void AnAnonymousPrincipalCarryingRolesStillHasNone()
    {
        // Roles without an account can't come from Static Web Apps, so they
        // never count.
        NashaPrincipal odd = NashaPrincipal.Anonymous with
        {
            Roles = new HashSet<Role> { Role.Owner },
        };

        Assert.Empty(_guard.GetEffectiveRoles(odd));
        Assert.Equal(
            ErrorKind.Forbidden,
            _guard.RequireRole(odd, Role.Owner).Error?.Kind
        );
    }

    [Fact]
    public void GuestIsForbiddenWhereAnonymousIsAndAllowedWhereAnonymousIs()
    {
        NashaPrincipal guest = ApiHarness.SignedIn(ApiHarness.CrewId);

        Assert.Equal(new HashSet<Role> { Role.Guest }, guest.Roles);
        foreach (
            Role required in new[]
            {
                Role.Public,
                Role.Crew,
                Role.Lookout,
                Role.Editor,
                Role.Owner,
            }
        )
        {
            Assert.Equal(
                _guard
                    .RequireRole(NashaPrincipal.Anonymous, required)
                    .IsSuccess,
                _guard.RequireRole(guest, required).IsSuccess
            );
        }
    }

    [Fact]
    public void SignedInWithoutAnAppRoleIsForbiddenEverythingButPublic()
    {
        NashaPrincipal principal = ApiHarness.SignedIn(ApiHarness.CrewId);

        Assert.True(_guard.RequireRole(principal, Role.Public).IsSuccess);
        Assert.All([Role.Crew, Role.Lookout, Role.Editor, Role.Owner], role =>
            Assert.Equal(
                ErrorKind.Forbidden,
                _guard.RequireRole(principal, role).Error?.Kind
            )
        );
    }

    [Theory]
    [InlineData(Role.Owner, Role.Owner)]
    [InlineData(Role.Owner, Role.Editor)]
    [InlineData(Role.Owner, Role.Crew)]
    [InlineData(Role.Owner, Role.Lookout)]
    [InlineData(Role.Editor, Role.Editor)]
    [InlineData(Role.Editor, Role.Crew)]
    [InlineData(Role.Crew, Role.Crew)]
    [InlineData(Role.Lookout, Role.Lookout)]
    public void AHeldRoleAndTheRolesItIncludesAreAllowed(
        Role held,
        Role required
    )
    {
        Result<IReadOnlySet<Role>> result = _guard.RequireRole(
            ApiHarness.SignedIn(ApiHarness.OwnerId, held),
            required
        );

        Assert.True(result.IsSuccess);
        Assert.Contains(held, result.Value);
    }

    [Fact]
    public void ALowerRoleIsForbiddenAHigherOne()
    {
        Assert.True(
            _guard
                .RequireRole(
                    ApiHarness.SignedIn(ApiHarness.CrewId, Role.Crew),
                    Role.Editor
                )
                .IsFailure
        );
        Assert.True(
            _guard
                .RequireRole(
                    ApiHarness.SignedIn(ApiHarness.CrewId, Role.Crew),
                    Role.Lookout
                )
                .IsFailure
        );
        Assert.True(
            _guard
                .RequireRole(
                    ApiHarness.SignedIn(ApiHarness.OwnerId, Role.Editor),
                    Role.Owner
                )
                .IsFailure
        );
    }

    [Fact]
    public void ForbiddenNamesTheMissingRole()
    {
        Result<IReadOnlySet<Role>> result = _guard.RequireRole(
            ApiHarness.SignedIn(ApiHarness.CrewId, Role.Crew),
            Role.Owner
        );

        Assert.Equal(ErrorKind.Forbidden, result.Error?.Kind);
        Assert.Contains(
            "Owner",
            result.Error?.Message,
            StringComparison.Ordinal
        );
    }

    [Fact]
    public void ARoleRemovedInEntraCountsUntilTheNextSignIn()
    {
        // The principal is fixed for the session; a new sign-in brings the new
        // roles.
        NashaPrincipal beforeRemoval = ApiHarness.SignedIn(
            ApiHarness.OwnerId,
            Role.Owner
        );
        NashaPrincipal afterSignInAgain = ApiHarness.SignedIn(
            ApiHarness.OwnerId
        );

        Assert.True(_guard.RequireRole(beforeRemoval, Role.Owner).IsSuccess);
        Assert.True(_guard.RequireRole(afterSignInAgain, Role.Owner).IsFailure);
    }
}
