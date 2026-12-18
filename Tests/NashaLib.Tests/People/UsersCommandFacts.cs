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

    [Fact]
    public async Task RemoveDryRunWritesNothing()
    {
        UsersHarness harness = WithPeople();

        Result result = await new UsersRemoveCommand(
            harness.Session,
            harness.Console,
            harness.Pause
        ).RunAsync(
            new RemoveOptions(
                harness.Connection,
                "shannon.sample@outlook.com",
                harness.Retirer
            ),
            _none
        );

        Assert.True(result.IsSuccess);
        Assert.Empty(harness.Directory.Writes);
        Assert.Contains("Dry run", harness.Output);
        (RetirePersonOptions Options, string[] EntraWritesSoFar) preview =
            Assert.Single(harness.Retirer.Calls);
        Assert.False(preview.Options.Apply);
        Assert.Equal("crew-1", preview.Options.Person);
    }

    [Fact]
    public async Task RemoveNeedsTheExactEmailTyped()
    {
        UsersHarness harness = WithPeople(true, "yes");

        Result result = await new UsersRemoveCommand(
            harness.Session,
            harness.Console,
            harness.Pause
        ).RunAsync(
            new RemoveOptions(
                harness.Connection,
                "shannon.sample@outlook.com",
                harness.Retirer
            )
            {
                Apply = true,
            },
            _none
        );

        Assert.Equal(ErrorKind.Forbidden, result.Error!.Kind);
        Assert.Empty(harness.Directory.Writes);
    }

    [Fact]
    public async Task RemoveSummaryAndPromptShowTheWholeEmail()
    {
        UsersHarness harness = WithPeople(true, "shannon.sample@outlook.com");

        await new UsersRemoveCommand(
            harness.Session,
            harness.Console,
            harness.Pause
        ).RunAsync(
            new RemoveOptions(
                harness.Connection,
                "shannon.sample@outlook.com",
                harness.Retirer
            )
            {
                Apply = true,
            },
            _none
        );

        Assert.Contains(
            "Would remove: Shannon, shannon.sample@outlook.com,",
            harness.Output,
            StringComparison.Ordinal
        );
        Assert.DoesNotContain(
            "*****",
            harness.Output,
            StringComparison.Ordinal
        );
    }

    [Fact]
    public async Task RemoveDeletesAndPurges()
    {
        UsersHarness harness = WithPeople(true, "shannon.sample@outlook.com");

        Result result = await new UsersRemoveCommand(
            harness.Session,
            harness.Console,
            harness.Pause
        ).RunAsync(
            new RemoveOptions(
                harness.Connection,
                "shannon.sample@outlook.com",
                harness.Retirer
            )
            {
                Apply = true,
            },
            _none
        );

        Assert.True(result.IsSuccess);
        Assert.Equal(
            [
                $"remove-assignment:assign-crew-1-{FakeEntraDirectory.CrewRole}",
                "delete-user:crew-1",
                "purge:crew-1",
            ],
            harness.Directory.Writes
        );
        (RetirePersonOptions Options, string[] EntraWritesSoFar) retire =
            Assert.Single(harness.Retirer.Calls);
        Assert.True(retire.Options.Apply);
        Assert.Equal("crew-1", retire.Options.Person);
        Assert.DoesNotContain(
            "retire-person",
            harness.Output,
            StringComparison.Ordinal
        );
    }

    [Fact]
    public async Task RemoveRetiresOnlyAfterTheEntraAccountIsDeletedAndPurged()
    {
        UsersHarness harness = WithPeople(true, "shannon.sample@outlook.com");

        await new UsersRemoveCommand(
            harness.Session,
            harness.Console,
            harness.Pause
        ).RunAsync(
            new RemoveOptions(
                harness.Connection,
                "shannon.sample@outlook.com",
                harness.Retirer
            )
            {
                Apply = true,
            },
            _none
        );

        Assert.Contains(
            "delete-user:crew-1",
            Assert.Single(harness.Retirer.Calls).EntraWritesSoFar
        );
        Assert.Contains(
            "purge:crew-1",
            harness.Retirer.Calls[0].EntraWritesSoFar
        );
    }

    [Fact]
    public async Task RemoveNeverRetiresWhenNotConfirmedOrRefused()
    {
        UsersHarness declined = WithPeople(true, "no");
        await new UsersRemoveCommand(
            declined.Session,
            declined.Console,
            declined.Pause
        ).RunAsync(
            new RemoveOptions(
                declined.Connection,
                "shannon.sample@outlook.com",
                declined.Retirer
            )
            {
                Apply = true,
            },
            _none
        );
        UsersHarness lastOwner = WithPeople(true, "navin@example.com");
        await new UsersRemoveCommand(
            lastOwner.Session,
            lastOwner.Console,
            lastOwner.Pause
        ).RunAsync(
            new RemoveOptions(
                lastOwner.Connection,
                "navin@example.com",
                lastOwner.Retirer
            )
            {
                Apply = true,
            },
            _none
        );

        Assert.Empty(declined.Retirer.Calls);
        Assert.Empty(lastOwner.Retirer.Calls);
    }

    [Fact]
    public async Task RemoveWithNoRetireSkipsTheLogbookAndPrintsTheCommand()
    {
        UsersHarness harness = WithPeople(true, "shannon.sample@outlook.com");

        Result result = await new UsersRemoveCommand(
            harness.Session,
            harness.Console,
            harness.Pause
        ).RunAsync(
            new RemoveOptions(
                harness.Connection,
                "shannon.sample@outlook.com",
                harness.Retirer
            )
            {
                Apply = true,
                NoRetire = true,
            },
            _none
        );

        Assert.True(result.IsSuccess);
        Assert.Empty(harness.Retirer.Calls);
        Assert.Contains(
            "NashaApp logbook retire-person --person shannon.sample@outlook.com --env prod --apply",
            harness.Output,
            StringComparison.Ordinal
        );
    }

    [Fact]
    public async Task RemoveDryRunWithNoRetireDoesNotTouchTheLogbook()
    {
        UsersHarness harness = WithPeople();

        await new UsersRemoveCommand(
            harness.Session,
            harness.Console,
            harness.Pause
        ).RunAsync(
            new RemoveOptions(
                harness.Connection,
                "shannon.sample@outlook.com",
                harness.Retirer
            )
            {
                NoRetire = true,
            },
            _none
        );

        Assert.Empty(harness.Retirer.Calls);
        Assert.Contains(
            "--no-retire",
            harness.Output,
            StringComparison.Ordinal
        );
    }

    [Fact]
    public async Task RemoveSkipsAGuestWithNoLogbookAccessAtAll()
    {
        UsersHarness harness = WithPeople(true, "pat@example.com");

        Result result = await new UsersRemoveCommand(
            harness.Session,
            harness.Console,
            harness.Pause
        ).RunAsync(
            new RemoveOptions(
                harness.Connection,
                "pat@example.com",
                harness.Retirer
            )
            {
                Apply = true,
            },
            _none
        );

        Assert.True(result.IsSuccess);
        Assert.Empty(harness.Retirer.Calls);
        Assert.Contains(
            "Guest: nothing to retire.",
            harness.Output,
            StringComparison.Ordinal
        );
        Assert.Contains("delete-user:none-1", harness.Directory.Writes);
    }

    [Fact]
    public async Task RemoveDryRunForAGuestDoesNotTouchTheLogbook()
    {
        UsersHarness harness = WithPeople();

        await new UsersRemoveCommand(
            harness.Session,
            harness.Console,
            harness.Pause
        ).RunAsync(
            new RemoveOptions(
                harness.Connection,
                "pat@example.com",
                harness.Retirer
            ),
            _none
        );

        Assert.Empty(harness.Retirer.Calls);
        Assert.Contains(
            "Guest: nothing to retire.",
            harness.Output,
            StringComparison.Ordinal
        );
    }

    [Theory]
    [InlineData(FakeEntraDirectory.OwnerRole)]
    [InlineData(FakeEntraDirectory.EditorRole)]
    [InlineData(FakeEntraDirectory.CrewRole)]
    [InlineData("role-shore")]
    public async Task RemoveRetiresAnyoneHoldingASiteRole(string roleId)
    {
        UsersHarness harness = WithPeople(true, "sam@example.com");
        harness.Directory.WithUser(
            FakeEntraDirectory.CodeUser(
                "sam-1",
                "sam@example.com",
                "sam_example.com#EXT#@svnasha.onmicrosoft.com",
                "Sam"
            ),
            roleId
        );

        Result result = await new UsersRemoveCommand(
            harness.Session,
            harness.Console,
            harness.Pause
        ).RunAsync(
            new RemoveOptions(
                harness.Connection,
                "sam@example.com",
                harness.Retirer
            )
            {
                Apply = true,
            },
            _none
        );

        Assert.True(result.IsSuccess);
        (RetirePersonOptions Options, string[] EntraWritesSoFar) retire =
            Assert.Single(harness.Retirer.Calls);
        Assert.Equal("sam-1", retire.Options.Person);
        Assert.True(retire.Options.Apply);
        Assert.DoesNotContain(
            "Guest:",
            harness.Output,
            StringComparison.Ordinal
        );
    }

    [Fact]
    public async Task RemoveSucceedsPlainlyWhenThePersonHasNoRecord()
    {
        UsersHarness harness = WithPeople(true, "shannon.sample@outlook.com");
        harness.Retirer.Outcome = Error.NotFound(
            "No one with that email or object id has signed in."
        );

        Result result = await new UsersRemoveCommand(
            harness.Session,
            harness.Console,
            harness.Pause
        ).RunAsync(
            new RemoveOptions(
                harness.Connection,
                "shannon.sample@outlook.com",
                harness.Retirer
            )
            {
                Apply = true,
            },
            _none
        );

        Assert.True(result.IsSuccess);
        Assert.Contains(
            "No logbook person record for shannon.sample@outlook.com, so there is nothing to retire.",
            harness.Output,
            StringComparison.Ordinal
        );
        Assert.Empty(harness.Errors);
    }

    [Fact]
    public async Task RemoveReportsLoudlyWhenRetireFailsAfterTheAccountIsDeleted()
    {
        UsersHarness harness = WithPeople(true, "shannon.sample@outlook.com");
        harness.Retirer.Outcome = Error.Forbidden(
            "Production was not confirmed; nothing was done."
        );

        Result result = await new UsersRemoveCommand(
            harness.Session,
            harness.Console,
            harness.Pause
        ).RunAsync(
            new RemoveOptions(
                harness.Connection,
                "shannon.sample@outlook.com",
                harness.Retirer
            )
            {
                Apply = true,
            },
            _none
        );

        Assert.Equal(ErrorKind.Conflict, result.Error!.Kind);
        Assert.Contains(
            "Entra account IS deleted",
            result.Error.Message,
            StringComparison.Ordinal
        );
        Assert.Contains(
            "NOT retired",
            result.Error.Message,
            StringComparison.Ordinal
        );
        Assert.Contains(
            "NashaApp logbook retire-person --person shannon.sample@outlook.com --env prod --apply",
            result.Error.Message,
            StringComparison.Ordinal
        );
        Assert.Contains("WARNING", harness.Errors, StringComparison.Ordinal);
        Assert.Contains("delete-user:crew-1", harness.Directory.Writes);
    }

    [Fact]
    public async Task RemoveDryRunPreviewsWhatWouldBeRetiredAndWritesNothing()
    {
        UsersHarness harness = WithPeople();

        Result result = await new UsersRemoveCommand(
            harness.Session,
            harness.Console,
            harness.Pause
        ).RunAsync(
            new RemoveOptions(
                harness.Connection,
                "shannon.sample@outlook.com",
                harness.Retirer
            ),
            _none
        );

        Assert.True(result.IsSuccess);
        Assert.Empty(harness.Directory.Writes);
        Assert.False(Assert.Single(harness.Retirer.Calls).Options.Apply);
        Assert.Contains(
            "marked as former",
            harness.Output,
            StringComparison.Ordinal
        );
    }

    [Fact]
    public async Task RemoveWithNoPurgeLeavesItInDeletedItems()
    {
        UsersHarness harness = WithPeople(true, "pat@example.com");

        await new UsersRemoveCommand(
            harness.Session,
            harness.Console,
            harness.Pause
        ).RunAsync(
            new RemoveOptions(
                harness.Connection,
                "pat@example.com",
                harness.Retirer
            )
            {
                Apply = true,
                NoPurge = true,
            },
            _none
        );

        Assert.Equal(["delete-user:none-1"], harness.Directory.Writes);
    }

    [Fact]
    public async Task RemoveRefusesTheLastOwnerAndTheSignedInAccount()
    {
        UsersHarness harness = WithPeople(true, "navin@example.com");
        UsersRemoveCommand remove = new(
            harness.Session,
            harness.Console,
            harness.Pause
        );

        Result lastOwner = await remove.RunAsync(
            new RemoveOptions(
                harness.Connection,
                "navin@example.com",
                harness.Retirer
            )
            {
                Apply = true,
            },
            _none
        );
        Assert.Equal(ErrorKind.Forbidden, lastOwner.Error!.Kind);
        Assert.Contains("last Owner", lastOwner.Error!.Message);

        harness.Directory.Context = harness.Directory.Context with
        {
            AdminObjectId = "crew-1",
        };
        Result self = await remove.RunAsync(
            new RemoveOptions(
                harness.Connection,
                "shannon.sample@outlook.com",
                harness.Retirer
            )
            {
                Apply = true,
            },
            _none
        );
        Assert.Equal(ErrorKind.Forbidden, self.Error!.Kind);
        Assert.Contains("signed in", self.Error!.Message);
        Assert.Empty(harness.Directory.Writes);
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
