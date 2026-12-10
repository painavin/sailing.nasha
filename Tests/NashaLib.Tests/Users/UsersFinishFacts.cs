/*
 * Module Name
 *
 *      UsersFinishFacts.cs
 *
 * Abstract
 *
 *      "users finish" against a fake tenant: the role is given and sign-up closed, a person who hasn't signed up leaves
 *      everything as it was, and the last line always says whether sign-up is ON (decision #59).
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using NashaLib.Commands;
using NashaLib.Entra;

using Xunit;

namespace NashaLib.Tests;

public class UsersFinishFacts
{
    private const string Email = "new.person@example.org";

    private static UsersHarness Harness(bool signedUp = true, bool signUpOn = true, string? heldRole = null)
    {
        var harness = new UsersHarness(true);
        harness.Directory.WithUser(
            FakeEntraDirectory.CodeUser("owner-1", "navin@example.com", "navin_example.com#EXT#@svnasha.onmicrosoft.com", "Navin"), FakeEntraDirectory.OwnerRole);
        if (signedUp)
        {
            harness.Directory.WithUser(FakeEntraDirectory.CodeUser("new-1", Email, "new.person_example.org#EXT#@svnasha.onmicrosoft.com"), heldRole);
        }

        harness.Directory.SignUpAllowed = signUpOn;
        return harness;
    }

    private static FinishOptions Options(UsersHarness harness, bool apply = true, bool keepOpen = false) =>
        new(harness.Connection, Email, "crew") { Apply = apply, Yes = true, KeepOpen = keepOpen };

    private static string LastLine(UsersHarness harness) => harness.Output.TrimEnd().Split('\n').Last().Trim();

    [Fact]
    public async Task AnExistingPersonGetsTheRoleAndSignUpCloses()
    {
        var harness = Harness();

        var result = await harness.Finish().RunAsync(Options(harness), CancellationToken.None);

        Assert.True(result.IsSuccess, result.ToString());
        Assert.Equal([$"add-assignment:new-1:{FakeEntraDirectory.CrewRole}", "set-signup:False"], harness.Directory.Writes);
        Assert.False(harness.Directory.SignUpAllowed);
        Assert.Contains("sign in again at", harness.Output);
        Assert.Equal("Sign-up is OFF.", LastLine(harness));
        Assert.Contains(Email, harness.Output, System.StringComparison.Ordinal);
    }

    [Fact]
    public async Task APersonWhoHasNotSignedUpLeavesEverythingAsItWas()
    {
        var harness = Harness(signedUp: false);

        var result = await harness.Finish().RunAsync(Options(harness), CancellationToken.None);

        Assert.True(result.IsSuccess);
        Assert.Empty(harness.Directory.Writes);
        Assert.True(harness.Directory.SignUpAllowed);
        Assert.Contains("has not signed up yet", harness.Output);
        Assert.Contains("close-window --apply", harness.Output);
        Assert.StartsWith("Sign-up is ON", LastLine(harness));
    }

    [Fact]
    public async Task AMissingPersonWithSignUpOffSaysOff()
    {
        var harness = Harness(signedUp: false, signUpOn: false);

        await harness.Finish().RunAsync(Options(harness), CancellationToken.None);

        Assert.Empty(harness.Directory.Writes);
        Assert.Equal("Sign-up is OFF.", LastLine(harness));
    }

    [Fact]
    public async Task ARoleAlreadyHeldIsNotGivenAgainButSignUpStillCloses()
    {
        var harness = Harness(heldRole: FakeEntraDirectory.CrewRole);

        var result = await harness.Finish().RunAsync(Options(harness), CancellationToken.None);

        Assert.True(result.IsSuccess, result.ToString());
        Assert.DoesNotContain(harness.Directory.Calls, call => call.StartsWith("add-assignment", System.StringComparison.Ordinal));
        Assert.Contains("already hold", harness.Output);
        Assert.False(harness.Directory.SignUpAllowed);
    }

    [Fact]
    public async Task ADryRunWritesNothingAndSaysTheState()
    {
        var harness = Harness();

        var result = await harness.Finish().RunAsync(Options(harness, apply: false), CancellationToken.None);

        Assert.True(result.IsSuccess);
        Assert.Empty(harness.Directory.Writes);
        Assert.True(harness.Directory.SignUpAllowed);
        Assert.Contains("Dry run", harness.Output);
        Assert.StartsWith("Sign-up is ON", LastLine(harness));
    }

    [Fact]
    public async Task KeepOpenGivesTheRoleAndLeavesSignUpOn()
    {
        var harness = Harness();

        var result = await harness.Finish().RunAsync(Options(harness, keepOpen: true), CancellationToken.None);

        Assert.True(result.IsSuccess);
        Assert.Contains($"add-assignment:new-1:{FakeEntraDirectory.CrewRole}", harness.Directory.Calls);
        Assert.DoesNotContain("set-signup:False", harness.Directory.Calls);
        Assert.True(harness.Directory.SignUpAllowed);
        Assert.StartsWith("Sign-up is ON", LastLine(harness));
    }

    [Fact]
    public async Task ACloseThatCannotBeConfirmedIsLoud()
    {
        var harness = Harness();
        harness.Directory.IgnoreClose = true;

        var result = await harness.Finish().RunAsync(Options(harness), CancellationToken.None);

        Assert.True(result.IsFailure);
        Assert.Contains("SIGN-UP MAY STILL BE ON", harness.Errors);
        Assert.Contains("close-window --apply", harness.Errors);
    }

    [Fact]
    public async Task AFailedRoleAssignmentFailsAndSaysSignUpIsStillOn()
    {
        var harness = Harness();
        harness.Directory.AssignFailures = 5;

        var result = await harness.Finish().RunAsync(Options(harness), CancellationToken.None);

        Assert.True(result.IsFailure);
        Assert.True(harness.Directory.SignUpAllowed);
        Assert.StartsWith("Sign-up is ON", LastLine(harness));
    }

    [Fact]
    public async Task AnUnknownRoleIsRefusedBeforeAnythingChanges()
    {
        var harness = Harness();

        var result = await harness.Finish().RunAsync(new FinishOptions(harness.Connection, Email, "captain") { Apply = true, Yes = true }, CancellationToken.None);

        Assert.True(result.IsFailure);
        Assert.Empty(harness.Directory.Writes);
    }
}
