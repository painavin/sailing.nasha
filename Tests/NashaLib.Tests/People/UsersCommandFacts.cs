/*
 * Module Name
 *
 *      UsersCommandFacts.cs
 *
 * Reference
 *
 *      docs/architecture/people/people.md section 2
 *
 * Abstract
 *
 *      The users verbs against a fake tenant: dry runs write nothing, the
 *      last-Owner and self guards, role replacement, status and list output,
 *      and the experimental create.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NashaLib.Common;
using NashaLib.Logbook;
using NashaLib.People;
using Xunit;

namespace NashaLib.Tests;

public class UsersCommandFacts
{
    private static readonly CancellationToken _none = CancellationToken.None;

    private static UsersHarness WithPeople(
        bool interactive = true,
        params string?[] input
    )
    {
        UsersHarness harness = new(interactive, input);
        harness
            .Directory.WithUser(
                FakeEntraDirectory.CodeUser(
                    "owner-1",
                    "navin@example.com",
                    "navin_example.com#EXT#@svnasha.onmicrosoft.com",
                    "Navin"
                ),
                FakeEntraDirectory.OwnerRole
            )
            .WithUser(
                FakeEntraDirectory.CodeUser(
                    "crew-1",
                    "shannon.sample@outlook.com",
                    "shannon.sample_outlook.com#EXT#@svnasha.onmicrosoft.com",
                    "Shannon"
                ),
                FakeEntraDirectory.CrewRole
            )
            .WithUser(
                FakeEntraDirectory.CodeUser(
                    "none-1",
                    "pat@example.com",
                    "pat_example.com#EXT#@svnasha.onmicrosoft.com",
                    "Pat"
                )
            );
        return harness;
    }

    [Fact]
    public async Task StatusWarnsLoudlyWhenSignUpIsOn()
    {
        UsersHarness harness = WithPeople();
        harness.Directory.SignUpAllowed = true;

        Result result = await new UsersStatusCommand(
            harness.Session,
            harness.Console
        ).RunAsync(harness.Connection, _none);

        Assert.True(result.IsSuccess);
        Assert.Contains("WARNING: sign-up is ON", harness.Output);
        Assert.Contains(
            "close it with: NashaApp users close-window --apply",
            harness.Output
        );
        Assert.DoesNotContain("users finish", harness.Output);
        Assert.Contains("owner        1", harness.Output);
        Assert.Contains("guest        1", harness.Output);
        Assert.Contains("Tenant: svnasha", harness.Output);
        Assert.Contains(
            "Signed in as: Admin Name (admin@example.com)",
            harness.Output
        );
    }

    [Fact]
    public async Task TheOperatorsOwnSignInIsShownInFullButWithoutAnAddressOnlyTheName()
    {
        UsersHarness harness = WithPeople();
        harness.Directory.Context = harness.Directory.Context with
        {
            AdminAddress = null,
        };

        await new UsersStatusCommand(harness.Session, harness.Console).RunAsync(
            harness.Connection,
            _none
        );

        Assert.Contains("Signed in as: Admin Name", harness.Output);
        Assert.DoesNotContain("Admin Name (", harness.Output);
    }

    [Fact]
    public async Task StatusSaysOffWithoutAWarning()
    {
        UsersHarness harness = WithPeople();

        await new UsersStatusCommand(harness.Session, harness.Console).RunAsync(
            harness.Connection,
            _none
        );

        Assert.Contains("Sign-up: OFF", harness.Output);
        Assert.DoesNotContain("WARNING", harness.Output);
    }

    [Fact]
    public async Task ListShowsWholeEmailsAlways()
    {
        UsersHarness harness = WithPeople();
        UsersListCommand list = new(harness.Session, harness.Console);

        await list.RunAsync(harness.Connection, _none);

        Assert.Contains("shannon.sample@outlook.com", harness.Output);
        Assert.DoesNotContain("*****", harness.Output);
        Assert.DoesNotContain("Guest (no role)", harness.Output);
        Assert.Matches(@"(?m)\s\sguest\s*$", harness.Output);
        Assert.Contains("code", harness.Output);
        Assert.Contains(
            "3 people, 1 guests (signed in, no role).",
            harness.Output
        );
    }

    [Fact]
    public async Task RolesNeedNoSignIn()
    {
        UsersHarness harness = new();

        Result result = await new UsersRolesCommand(harness.Console).RunAsync(
            _none
        );

        Assert.True(result.IsSuccess);
        Assert.Empty(harness.Connector.Connections);
        Assert.Contains("lookout", harness.Output);
    }

    [Fact]
    public async Task RolesListsGuestAsImplicit()
    {
        UsersHarness harness = new();

        await new UsersRolesCommand(harness.Console).RunAsync(_none);

        Assert.Contains("guest", harness.Output);
        Assert.Contains("never assigned", harness.Output);
    }

    [Theory]
    [InlineData("assign", "guest", "can't be assigned")]
    [InlineData("assign", "GUEST", "can't be assigned")]
    [InlineData("assign", "shorecontact", "renamed to lookout")]
    [InlineData("set-role", "guest", "can't be assigned")]
    [InlineData("set-role", "shorecontact", "renamed to lookout")]
    public async Task GuestAndTheRetiredShoreContactNameAreRefusedWithAClearMessage(
        string verb,
        string role,
        string wording
    )
    {
        UsersHarness harness = WithPeople(true, "yes");
        RoleVerbInput input = new(
            harness.Connection,
            "pat@example.com",
            role,
            Apply: true
        );

        Result result =
            verb == "assign"
                ? await new UsersAssignCommand(
                    harness.Session,
                    harness.Console
                ).RunAsync(input, _none)
                : await new UsersSetRoleCommand(
                    harness.Session,
                    harness.Console
                ).RunAsync(input, _none);

        Assert.Equal(ErrorKind.Validation, result.Error!.Kind);
        Assert.Contains(
            wording,
            result.Error.Message,
            StringComparison.Ordinal
        );
        Assert.Empty(harness.Directory.Writes);
    }

    [Fact]
    public async Task LookoutCanBeAssigned()
    {
        UsersHarness harness = WithPeople(true, "yes");

        Result result = await new UsersAssignCommand(
            harness.Session,
            harness.Console
        ).RunAsync(
            new RoleVerbInput(
                harness.Connection,
                "pat@example.com",
                "lookout",
                Apply: false
            ),
            _none
        );

        Assert.True(result.IsSuccess);
    }

    [Fact]
    public async Task AssignDryRunWritesNothingAndApplyAddsTheRole()
    {
        UsersHarness harness = WithPeople(true, "yes");
        UsersAssignCommand assign = new(harness.Session, harness.Console);
        RoleVerbInput input = new(
            harness.Connection,
            "pat@example.com",
            "editor",
            Apply: false
        );

        Assert.True((await assign.RunAsync(input, _none)).IsSuccess);
        Assert.Empty(harness.Directory.Writes);
        Assert.Contains("Dry run", harness.Output);

        Assert.True(
            (
                await assign.RunAsync(input with { Apply = true }, _none)
            ).IsSuccess
        );
        Assert.Contains(
            $"add-assignment:none-1:{FakeEntraDirectory.EditorRole}",
            harness.Directory.Writes
        );
    }

    [Fact]
    public async Task SetRoleReplacesEveryOtherAssignment()
    {
        UsersHarness harness = WithPeople(true, "yes");
        harness.Directory.Assignments.Add(
            new RoleAssignment("extra", "crew-1", FakeEntraDirectory.EditorRole)
        );

        Result result = await new UsersSetRoleCommand(
            harness.Session,
            harness.Console
        ).RunAsync(
            new RoleVerbInput(
                harness.Connection,
                "shannon.sample@outlook.com",
                "crew",
                Apply: true
            ),
            _none
        );

        Assert.True(result.IsSuccess);
        Assert.Equal(
            [FakeEntraDirectory.CrewRole],
            harness
                .Directory.Assignments.Where(assignment =>
                    assignment.PrincipalId == "crew-1"
                )
                .Select(assignment => assignment.AppRoleId)
        );
    }

    [Fact]
    public async Task TheLastOwnerCannotBeDemotedOrUnassigned()
    {
        UsersHarness harness = WithPeople(true, "yes");

        Result demote = await new UsersSetRoleCommand(
            harness.Session,
            harness.Console
        ).RunAsync(
            new RoleVerbInput(
                harness.Connection,
                "navin@example.com",
                "crew",
                Apply: true
            ),
            _none
        );
        Result unassign = await new UsersUnassignCommand(
            harness.Session,
            harness.Console
        ).RunAsync(
            new RoleVerbInput(
                harness.Connection,
                "navin@example.com",
                "owner",
                Apply: true
            ),
            _none
        );

        Assert.Equal(ErrorKind.Forbidden, demote.Error!.Kind);
        Assert.Equal(ErrorKind.Forbidden, unassign.Error!.Kind);
        Assert.Empty(harness.Directory.Writes);
    }

    [Fact]
    public async Task AnOwnerCanBeDemotedWhenAnotherRemains()
    {
        UsersHarness harness = WithPeople(true, "yes");
        harness.Directory.Assignments.Add(
            new RoleAssignment(
                "second-owner",
                "crew-1",
                FakeEntraDirectory.OwnerRole
            )
        );

        Result result = await new UsersSetRoleCommand(
            harness.Session,
            harness.Console
        ).RunAsync(
            new RoleVerbInput(
                harness.Connection,
                "navin@example.com",
                "editor",
                Apply: true
            ),
            _none
        );

        Assert.True(result.IsSuccess);
    }

    [Fact]
    public async Task ApplyAloneMakesTheChangeWithNoTypedYes()
    {
        UsersHarness harness = WithPeople(true, "no");

        Result result = await new UsersAssignCommand(
            harness.Session,
            harness.Console
        ).RunAsync(
            new RoleVerbInput(
                harness.Connection,
                "pat@example.com",
                "crew",
                Apply: true
            ),
            _none
        );

        Assert.True(result.IsSuccess, result.ToString());
        Assert.NotEmpty(harness.Directory.Writes);
    }

    [Theory]
    [InlineData("nobody@example.com", ErrorKind.NotFound)]
    [InlineData("not-an-address", ErrorKind.Validation)]
    public async Task APersonMustBeFoundByAValidEmail(
        string email,
        ErrorKind kind
    )
    {
        UsersHarness harness = WithPeople();

        Result result = await new UsersAssignCommand(
            harness.Session,
            harness.Console
        ).RunAsync(
            new RoleVerbInput(harness.Connection, email, "crew", Apply: true),
            _none
        );

        Assert.Equal(kind, result.Error!.Kind);
    }

    [Fact]
    public async Task SeveralMatchesAreAnError()
    {
        UsersHarness harness = WithPeople();
        harness.Directory.WithUser(
            FakeEntraDirectory.CodeUser(
                "dup-1",
                "pat@example.com",
                "pat2_example.com#EXT#@svnasha.onmicrosoft.com"
            )
        );

        Result result = await new UsersAssignCommand(
            harness.Session,
            harness.Console
        ).RunAsync(
            new RoleVerbInput(
                harness.Connection,
                "pat@example.com",
                "crew",
                Apply: true
            ),
            _none
        );

        Assert.Equal(ErrorKind.Validation, result.Error!.Kind);
    }

    private static Task<Result> Disable(
        UsersHarness harness,
        string email,
        bool disable = true,
        bool apply = false,
        bool noMirror = false
    ) =>
        new UsersDisableCommand(harness.Session, harness.Console).RunAsync(
            new DisableOptions(
                harness.Connection,
                email,
                disable,
                harness.Mirror
            )
            {
                Apply = apply,
                NoMirror = noMirror,
            },
            _none
        );

    [Fact]
    public async Task DisableDryRunWritesNothingAndPreviewsTheLogbook()
    {
        UsersHarness harness = WithPeople();

        Result result = await Disable(harness, "shannon.sample@outlook.com");

        Assert.True(result.IsSuccess);
        Assert.Empty(harness.Directory.Writes);
        Assert.Contains("Dry run", harness.Output);
        (SetPersonDisabledOptions Options, string[] EntraWritesSoFar) preview =
            Assert.Single(harness.Mirror.Calls);
        Assert.False(preview.Options.Apply);
        Assert.True(preview.Options.Disabled);
        Assert.Equal("crew-1", preview.Options.Person);
    }

    [Fact]
    public async Task DisableNeedsTheExactEmailTyped()
    {
        UsersHarness harness = WithPeople(true, "yes");

        Result result = await Disable(
            harness,
            "shannon.sample@outlook.com",
            apply: true
        );

        Assert.Equal(ErrorKind.Forbidden, result.Error!.Kind);
        Assert.Empty(harness.Directory.Writes);
        Assert.Empty(harness.Mirror.Calls);
        Assert.Contains("shannon.sample@outlook.com", harness.Output);
    }

    [Fact]
    public async Task DisableSwitchesTheAccountOffKeepsRolesAndNeverDeletes()
    {
        UsersHarness harness = WithPeople(true, "shannon.sample@outlook.com");

        Result result = await Disable(
            harness,
            "shannon.sample@outlook.com",
            apply: true
        );

        Assert.True(result.IsSuccess, result.Error?.Message);
        Assert.Equal(["disable-user:crew-1"], harness.Directory.Writes);
        Assert.Contains(harness.Directory.Assignments, assignment =>
            assignment.PrincipalId == "crew-1"
        );
        Assert.DoesNotContain(harness.Directory.Calls, call =>
            call.StartsWith("delete", StringComparison.Ordinal)
            || call.StartsWith("purge", StringComparison.Ordinal)
        );
        Assert.False(
            harness
                .Directory.Users.Single(user => user.Id == "crew-1")
                .AccountEnabled
        );
    }

    [Fact]
    public async Task TheLogbookIsMarkedOnlyAfterTheEntraAccountIsDisabled()
    {
        UsersHarness harness = WithPeople(true, "shannon.sample@outlook.com");

        await Disable(harness, "shannon.sample@outlook.com", apply: true);

        (SetPersonDisabledOptions Options, string[] EntraWritesSoFar) call =
            Assert.Single(harness.Mirror.Calls);
        Assert.True(call.Options.Apply);
        Assert.True(call.Options.Disabled);
        Assert.Equal(["disable-user:crew-1"], call.EntraWritesSoFar);
    }

    [Fact]
    public async Task EnableSwitchesTheAccountOnAndMarksTheLogbookEnabled()
    {
        UsersHarness harness = WithPeople(true, "shannon.sample@outlook.com");
        harness.Directory.Users[1] = harness.Directory.Users[1] with
        {
            AccountEnabled = false,
        };

        Result result = await Disable(
            harness,
            "shannon.sample@outlook.com",
            disable: false,
            apply: true
        );

        Assert.True(result.IsSuccess, result.Error?.Message);
        Assert.Equal(["enable-user:crew-1"], harness.Directory.Writes);
        (SetPersonDisabledOptions Options, string[] _) call = Assert.Single(
            harness.Mirror.Calls
        );
        Assert.False(call.Options.Disabled);
        Assert.True(call.Options.Apply);
    }

    [Fact]
    public async Task DisableNeverMarksTheLogbookWhenNotConfirmedOrRefused()
    {
        UsersHarness declined = WithPeople(true, "wrong@example.com");
        UsersHarness lastOwner = WithPeople(true, "navin@example.com");

        await Disable(declined, "shannon.sample@outlook.com", apply: true);
        Result refused = await Disable(
            lastOwner,
            "navin@example.com",
            apply: true
        );

        Assert.Equal(ErrorKind.Forbidden, refused.Error!.Kind);
        Assert.Empty(declined.Mirror.Calls);
        Assert.Empty(lastOwner.Mirror.Calls);
        Assert.Empty(declined.Directory.Writes);
        Assert.Empty(lastOwner.Directory.Writes);
    }

    [Fact]
    public async Task DisableWithNoMirrorChangesEntraOnlyAndPrintsTheCommand()
    {
        UsersHarness harness = WithPeople(true, "shannon.sample@outlook.com");

        Result result = await Disable(
            harness,
            "shannon.sample@outlook.com",
            apply: true,
            noMirror: true
        );

        Assert.True(result.IsSuccess);
        Assert.Empty(harness.Mirror.Calls);
        Assert.Contains(
            "NashaApp users disable --email shannon.sample@outlook.com --apply",
            harness.Output
        );
    }

    [Fact]
    public async Task DisableSkipsTheLogbookForAGuestAndSucceedsWithNoPersonRecord()
    {
        UsersHarness guest = WithPeople(true, "pat@example.com");
        UsersHarness noRecord = WithPeople(true, "shannon.sample@outlook.com");
        noRecord.Mirror.Outcome = Error.NotFound("No person record.");

        Result guestResult = await Disable(
            guest,
            "pat@example.com",
            apply: true
        );
        Result noRecordResult = await Disable(
            noRecord,
            "shannon.sample@outlook.com",
            apply: true
        );

        Assert.True(guestResult.IsSuccess);
        Assert.Empty(guest.Mirror.Calls);
        Assert.Equal(["disable-user:none-1"], guest.Directory.Writes);
        Assert.True(noRecordResult.IsSuccess);
        Assert.Contains("nothing to mark", noRecord.Output);
    }

    [Fact]
    public async Task DisableReportsLoudlyWhenTheLogbookMarkFailsAfterTheAccountChanged()
    {
        UsersHarness harness = WithPeople(true, "shannon.sample@outlook.com");
        harness.Mirror.Outcome = Error.Forbidden("Not the Owner.");

        Result result = await Disable(
            harness,
            "shannon.sample@outlook.com",
            apply: true
        );

        Assert.Equal(ErrorKind.Conflict, result.Error!.Kind);
        Assert.Contains("NOT marked", harness.Errors);
        Assert.Contains("users disable --email", harness.Errors);
        Assert.Equal(["disable-user:crew-1"], harness.Directory.Writes);
    }

    [Fact]
    public async Task DisableRefusesTheLastEnabledOwnerAndTheSignedInAccount()
    {
        UsersHarness harness = WithPeople(true, "navin@example.com");

        Result lastOwner = await Disable(
            harness,
            "navin@example.com",
            apply: true
        );
        Assert.Equal(ErrorKind.Forbidden, lastOwner.Error!.Kind);
        Assert.Contains("last enabled Owner", lastOwner.Error!.Message);

        harness.Directory.Context = harness.Directory.Context with
        {
            AdminObjectId = "crew-1",
        };
        Result self = await Disable(
            harness,
            "shannon.sample@outlook.com",
            apply: true
        );
        Assert.Equal(ErrorKind.Forbidden, self.Error!.Kind);
        Assert.Contains("signed in", self.Error!.Message);
        Assert.Empty(harness.Directory.Writes);
    }

    [Fact]
    public async Task AnOwnerCanBeDisabledWhenAnotherOwnerIsEnabledButNotWhenTheOtherIsDisabled()
    {
        UsersHarness harness = WithPeople(true, "navin@example.com");
        harness.Directory.WithUser(
            FakeEntraDirectory.CodeUser(
                "owner-2",
                "second@example.com",
                "second_example.com#EXT#@svnasha.onmicrosoft.com",
                "Second"
            ),
            FakeEntraDirectory.OwnerRole
        );
        int second = harness.Directory.Users.FindIndex(user =>
            user.Id == "owner-2"
        );
        harness.Directory.Users[second] = harness.Directory.Users[second] with
        {
            AccountEnabled = false,
        };

        Result blocked = await Disable(
            harness,
            "navin@example.com",
            apply: true
        );
        harness.Directory.Users[second] = harness.Directory.Users[second] with
        {
            AccountEnabled = true,
        };
        Result allowed = await Disable(
            harness,
            "navin@example.com",
            apply: true
        );

        Assert.Equal(ErrorKind.Forbidden, blocked.Error!.Kind);
        Assert.True(allowed.IsSuccess, allowed.Error?.Message);
    }

    [Fact]
    public async Task CreateRefusesWithoutTheExperimentalFlag()
    {
        UsersHarness harness = WithPeople();

        Result result = await new UsersCreateCommand(
            harness.Session,
            harness.Console,
            new FixedGuids()
        ).RunAsync(
            new CreateOptions(
                harness.Connection,
                "new@example.com",
                "New Person",
                "crew"
            )
            {
                Apply = true,
            },
            _none
        );

        Assert.Equal(ErrorKind.Validation, result.Error!.Kind);
        Assert.Contains("EXPERIMENTAL", result.Error!.Message);
        Assert.Empty(harness.Connector.Connections);
    }

    [Fact]
    public async Task CreateRefusesWhenThereIsNoCodeAccountToCopy()
    {
        UsersHarness harness = new();

        Result result = await new UsersCreateCommand(
            harness.Session,
            harness.Console,
            new FixedGuids()
        ).RunAsync(
            new CreateOptions(
                harness.Connection,
                "new@example.com",
                "New Person",
                "crew"
            )
            {
                Experimental = true,
                Apply = true,
            },
            _none
        );

        Assert.Equal(ErrorKind.Validation, result.Error!.Kind);
        Assert.Contains("No code account exists", result.Error!.Message);
        Assert.Empty(harness.Directory.Writes);
    }

    [Fact]
    public async Task CreateMakesACodeShapedAccountWithTheDerivedName()
    {
        UsersHarness harness = WithPeople();

        Result result = await new UsersCreateCommand(
            harness.Session,
            harness.Console,
            new FixedGuids()
        ).RunAsync(
            new CreateOptions(
                harness.Connection,
                "New.Person@Example.org",
                "New Person",
                "crew"
            )
            {
                Experimental = true,
                Apply = true,
            },
            _none
        );

        Assert.True(result.IsSuccess);
        DirectoryUser created = harness.Directory.Users.Single(user =>
            user.DisplayName == "New Person"
        );
        Assert.Equal("Member", created.UserType);
        Assert.Equal(
            new DirectoryIdentity(
                "federated",
                "mail",
                "new.person@example.org"
            ),
            created.Identities[0]
        );
        Assert.Equal(
            new DirectoryIdentity(
                "userPrincipalName",
                "svnasha.onmicrosoft.com",
                "new.person_example.org#EXT#@svnasha.onmicrosoft.com"
            ),
            created.Identities[1]
        );
        Assert.Contains(
            $"add-assignment:{created.Id}:{FakeEntraDirectory.CrewRole}",
            harness.Directory.Writes
        );
        Assert.Contains("private browser window", harness.Output);
        Assert.Contains("unproven", harness.Output);
    }

    private static UsersHarness WithGuidPeople(bool withCode = true)
    {
        UsersHarness harness = new(true);
        harness.Directory.WithUser(
            new DirectoryUser(
                "admin-1",
                "Admin",
                null,
                "Member",
                null,
                [
                    new DirectoryIdentity(
                        "federated",
                        "MicrosoftAccount",
                        "admin@outlook.com"
                    ),
                    new DirectoryIdentity(
                        "userPrincipalName",
                        "svnasha.onmicrosoft.com",
                        "admin_outlook.com#EXT#@svnasha.onmicrosoft.com"
                    ),
                ]
            ),
            FakeEntraDirectory.OwnerRole
        );
        if (withCode)
        {
            harness.Directory.WithUser(
                FakeEntraDirectory.CodeUser(
                    "crew-1",
                    "shannon.sample@outlook.com",
                    "7c9e6679-7425-40de-944b-e07fc1f90ae7@svnasha.onmicrosoft.com",
                    "Shannon"
                ),
                FakeEntraDirectory.CrewRole
            );
        }

        return harness;
    }

    [Fact]
    public async Task CreateFromAGuidShapedCodeAccountMakesTwoDifferentFreshGuids()
    {
        UsersHarness harness = WithGuidPeople();
        UsersCreateCommand command = new(
            harness.Session,
            harness.Console,
            new FixedGuids()
        );

        await command.RunAsync(
            new CreateOptions(
                harness.Connection,
                "one@example.org",
                "One",
                "crew"
            )
            {
                Experimental = true,
                Apply = true,
            },
            _none
        );
        await command.RunAsync(
            new CreateOptions(
                harness.Connection,
                "two@example.org",
                "Two",
                "crew"
            )
            {
                Experimental = true,
                Apply = true,
            },
            _none
        );

        string[] upns = harness
            .Directory.Users.Where(user => user.DisplayName is "One" or "Two")
            .Select(user => user.Identities[1].IssuerAssignedId)
            .ToArray();
        Assert.Equal(
            [
                "00000000-0000-4000-8000-000000000001@svnasha.onmicrosoft.com",
                "00000000-0000-4000-8000-000000000002@svnasha.onmicrosoft.com",
            ],
            upns
        );
        Assert.Contains(
            "99999999-9999-9999-9999-999999999999@svnasha.onmicrosoft.com",
            harness.Output
        );
        Assert.DoesNotContain(
            "7c9e6679",
            harness.Output,
            StringComparison.Ordinal
        );
    }

    [Fact]
    public async Task CreateDryRunWithAGuidTemplateWritesNothing()
    {
        UsersHarness harness = WithGuidPeople();

        Result result = await new UsersCreateCommand(
            harness.Session,
            harness.Console,
            new FixedGuids()
        ).RunAsync(
            new CreateOptions(
                harness.Connection,
                "one@example.org",
                "One",
                "crew"
            )
            {
                Experimental = true,
            },
            _none
        );

        Assert.True(result.IsSuccess);
        Assert.Empty(harness.Directory.Writes);
        Assert.Contains("Dry run", harness.Output);
    }

    [Fact]
    public async Task CreateNeverUsesAMicrosoftAdminAsTheTemplate()
    {
        UsersHarness harness = WithGuidPeople(withCode: false);

        Result result = await new UsersCreateCommand(
            harness.Session,
            harness.Console,
            new FixedGuids()
        ).RunAsync(
            new CreateOptions(
                harness.Connection,
                "one@example.org",
                "One",
                "crew"
            )
            {
                Experimental = true,
                Apply = true,
            },
            _none
        );

        Assert.Contains("No code account exists", result.Error!.Message);
        Assert.Empty(harness.Directory.Writes);
    }

    [Fact]
    public async Task CreateSaysTheShapeCannotBeCopiedWithoutShowingTheEmail()
    {
        UsersHarness harness = new(true);
        harness.Directory.WithUser(
            FakeEntraDirectory.CodeUser(
                "crew-1",
                "shannon.sample@outlook.com",
                "zz9-weird@svnasha.onmicrosoft.com",
                "Shannon"
            ),
            FakeEntraDirectory.CrewRole
        );

        Result result = await new UsersCreateCommand(
            harness.Session,
            harness.Console,
            new FixedGuids()
        ).RunAsync(
            new CreateOptions(
                harness.Connection,
                "one@example.org",
                "One",
                "crew"
            )
            {
                Experimental = true,
            },
            _none
        );

        Assert.Contains(
            "can't copy (shape: aa9-aaaaa@svnasha.onmicrosoft.com)",
            result.Error!.Message
        );
        Assert.DoesNotContain(
            "shannon",
            result.Error!.Message,
            StringComparison.OrdinalIgnoreCase
        );
    }

    [Fact]
    public async Task CreateDryRunWritesNothing()
    {
        UsersHarness harness = WithPeople();

        Result result = await new UsersCreateCommand(
            harness.Session,
            harness.Console,
            new FixedGuids()
        ).RunAsync(
            new CreateOptions(
                harness.Connection,
                "new@example.com",
                "New Person",
                "crew"
            )
            {
                Experimental = true,
            },
            _none
        );

        Assert.True(result.IsSuccess);
        Assert.Empty(harness.Directory.Writes);
    }

    [Fact]
    public async Task OpenWindowDryRunWritesNothingAndApplyOpensAndChecks()
    {
        UsersHarness harness = WithPeople(true, "yes");
        UsersOpenWindowCommand open = new(harness.Session, harness.Console);

        await open.RunAsync(harness.Connection, apply: false, _none);
        Assert.Empty(harness.Directory.Writes);

        Result result = await open.RunAsync(
            harness.Connection,
            apply: true,
            _none
        );
        Assert.True(result.IsSuccess);
        Assert.True(harness.Directory.SignUpAllowed);
        Assert.Contains(
            "Sign-up is ON (checked by reading it back)",
            harness.Output
        );
        Assert.Contains(
            "Remember to close it again: NashaApp users close-window --apply",
            harness.Output
        );
    }

    [Fact]
    public async Task CloseWindowReportsWhenTheTenantStillSaysOn()
    {
        UsersHarness harness = WithPeople();
        harness.Directory.SignUpAllowed = true;
        harness.Directory.IgnoreClose = true;

        Result result = await new UsersCloseWindowCommand(
            harness.Session,
            harness.Console
        ).RunAsync(harness.Connection, apply: true, _none);

        Assert.Equal(ErrorKind.Conflict, result.Error!.Kind);
        Assert.Contains("still ON", result.Error!.Message);
    }

    [Fact]
    public async Task ATenantThatIsNotTheOneAskedForIsRefused()
    {
        UsersHarness harness = WithPeople();
        harness.Directory.Context = harness.Directory.Context with
        {
            TenantId = "some-other-tenant",
        };

        Result result = await new UsersStatusCommand(
            harness.Session,
            harness.Console
        ).RunAsync(harness.Connection, _none);

        Assert.Equal(ErrorKind.Forbidden, result.Error!.Kind);
        Assert.Empty(harness.Directory.Writes);
    }

    [Fact]
    public async Task GraphTroubleBecomesAResultNotAnException()
    {
        UsersHarness harness = WithPeople();
        harness.Directory.Users.Clear();
        harness.Directory.OnListUsers = _ =>
            throw new EntraDirectoryException(
                "Microsoft Graph answered 403 Forbidden.",
                403
            );

        Result result = await new UsersListCommand(
            harness.Session,
            harness.Console
        ).RunAsync(harness.Connection, _none);

        Assert.Equal(ErrorKind.Forbidden, result.Error!.Kind);
    }
}
