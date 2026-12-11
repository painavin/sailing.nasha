/*
 * Module Name
 *
 *      UsersInviteFacts.cs
 *
 * Abstract
 *
 *      "users invite" against a fake tenant and a fake clock: the window is opened, the email goes out after it is open and
 *      before the wait, and the window is closed on success, timeout, error and cancellation (decision #55).
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NashaLib.Common;
using NashaLib.People;
using Xunit;

namespace NashaLib.Tests;

public class UsersInviteFacts
{
    private const string Email = "new.person@example.org";

    private static UsersHarness Harness(params string?[] input)
    {
        UsersHarness harness = new(true, input);
        harness.Directory.WithUser(
            FakeEntraDirectory.CodeUser("owner-1", "navin@example.com", "navin_example.com#EXT#@svnasha.onmicrosoft.com", "Navin"), FakeEntraDirectory.OwnerRole);
        return harness;
    }

    private static InviteOptions Options(UsersHarness harness, bool apply = true, bool noEmail = false, int minutes = 15, bool wait = true) =>
        new(harness.Connection, Email, "crew") { Apply = apply, NoEmail = noEmail, WindowMinutes = minutes, Yes = true, Wait = wait };

    [Fact]
    public async Task ByDefaultInviteOpensEmailsAndReturnsWithTheWindowOn()
    {
        UsersHarness harness = Harness();

        Result result = await harness.Invite().RunAsync(Options(harness, minutes: 30, wait: false), CancellationToken.None);

        Assert.True(result.IsSuccess, result.ToString());
        Assert.Empty(harness.Pause.Pauses);
        Assert.Equal(1, harness.Directory.ListCount); // the one up-front load, no polling
        Assert.Equal(["set-signup:True"], harness.Directory.Writes);
        Assert.True(harness.Directory.SignUpAllowed);
        Assert.Single(harness.Mailer.Sent);
        // 15:00 UTC plus 30 minutes is 10:30 in New York.
        Assert.Contains("closed by 10:30 boat time", harness.Output);
        Assert.Contains($"users finish --email <their email, {Email}> --role crew --apply", harness.Output, StringComparison.Ordinal);
        Assert.Contains("Sign-up is ON until you do", harness.Output);
        Assert.Contains(Email, harness.Output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task DetachedInviteWithASendFailureKeepsTheWindowOnAndPrintsTheLink()
    {
        UsersHarness harness = Harness();
        harness.Mailer.SendFailure = Error.Conflict("refused");

        Result result = await harness.Invite().RunAsync(Options(harness, wait: false), CancellationToken.None);

        Assert.True(result.IsSuccess);
        Assert.True(harness.Directory.SignUpAllowed);
        Assert.Contains($"Share this link yourself: {UserRules.SignUpUrl}", harness.Output);
    }

    [Fact]
    public async Task DetachedInviteWhoseOpenFailsStillTriesToClose()
    {
        UsersHarness harness = Harness();
        harness.Directory.FailSetSignUp = allowed => allowed ? new EntraDirectoryException("Microsoft Graph answered 500.", 500) : null;

        Result result = await harness.Invite().RunAsync(Options(harness, wait: false), CancellationToken.None);

        Assert.True(result.IsFailure);
        Assert.Equal("set-signup:False", harness.Directory.Writes.Last());
        Assert.Empty(harness.Mailer.Sent);
    }

    [Fact]
    public async Task TheDryRunLineAppearsOnlyOnDryRuns()
    {
        UsersHarness dry = Harness();
        await dry.Invite().RunAsync(Options(dry, apply: false, wait: false), CancellationToken.None);
        UsersHarness live = Harness();
        await live.Invite().RunAsync(Options(live, wait: false), CancellationToken.None);

        Assert.Contains("NOT sent (dry run)", dry.Output);
        Assert.Contains("Return at once", dry.Output);
        Assert.DoesNotContain("NOT sent (dry run)", live.Output);
        Assert.Contains("Email subject:", live.Output);
    }

    // Makes the person sign up when the third poll happens.
    private static void SignUpOnPoll(UsersHarness harness, int poll = 3) =>
        harness.Directory.OnListUsers = directory =>
        {
            if (directory.ListCount == poll + 1)
            {
                directory.Users.Add(FakeEntraDirectory.CodeUser("new-1", Email, "new.person_example.org#EXT#@svnasha.onmicrosoft.com"));
            }
        };

    [Fact]
    public async Task HappyPathOpensEmailsWaitsAssignsAndCloses()
    {
        UsersHarness harness = Harness();
        SignUpOnPoll(harness);
        harness.Mailer.OnSend = () => harness.Directory.Calls.Add("email-sent");

        Result result = await harness.Invite().RunAsync(Options(harness), CancellationToken.None);

        Assert.True(result.IsSuccess, result.ToString());
        List<string> order = harness.Directory.Calls
            .SkipWhile(call => call != "set-signup:True")
            .Where(call => !call.StartsWith("get:", StringComparison.Ordinal) || call == "get:users")
            .ToList();
        Assert.Equal("set-signup:True", order[0]);
        Assert.Equal("email-sent", order[1]);
        Assert.Equal("get:users", order[2]);
        Assert.Contains($"add-assignment:new-1:{FakeEntraDirectory.CrewRole}", order);
        Assert.Equal("set-signup:False", order[^1]);
        Assert.False(harness.Directory.SignUpAllowed);
        Assert.Single(harness.Mailer.Sent);
        Assert.Equal(Email, harness.Mailer.Sent[0].To);
        Assert.All(harness.Pause.Pauses, pause => Assert.Equal(UsersInviteCommand.PollEvery, pause));
        Assert.Contains("Sign-up is OFF", harness.Output);
        Assert.Contains("sign in again", harness.Output);
        Assert.Contains(Email, harness.Output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task DryRunSendsNothingChangesNothingAndShowsTheEmail()
    {
        UsersHarness harness = Harness();

        Result result = await harness.Invite().RunAsync(Options(harness, apply: false), CancellationToken.None);

        Assert.True(result.IsSuccess);
        Assert.Empty(harness.Directory.Writes);
        Assert.Empty(harness.Mailer.Sent);
        Assert.Contains("NOT sent", harness.Output);
        Assert.Contains("You're invited to SV Nasha", harness.Output);
        Assert.Contains(UserRules.SignUpUrl, harness.Output);
    }

    [Fact]
    public async Task NoEmailSkipsTheSendAndPrintsTheLink()
    {
        UsersHarness harness = Harness();
        SignUpOnPoll(harness, poll: 1);

        Result result = await harness.Invite().RunAsync(Options(harness, noEmail: true), CancellationToken.None);

        Assert.True(result.IsSuccess);
        Assert.Empty(harness.Mailer.Sent);
        Assert.Contains($"Share this link: {UserRules.SignUpUrl}", harness.Output);
    }

    [Fact]
    public async Task ASendFailureKeepsTheWindowOpenAndKeepsWaiting()
    {
        UsersHarness harness = Harness();
        harness.Mailer.SendFailure = Error.Conflict("Azure Communication Services refused the email (HTTP 403, Forbidden).");
        SignUpOnPoll(harness);

        Result result = await harness.Invite().RunAsync(Options(harness), CancellationToken.None);

        Assert.True(result.IsSuccess);
        Assert.Contains("WARNING: the invitation email was NOT sent", harness.Errors);
        Assert.Contains($"Share this link yourself: {UserRules.SignUpUrl}", harness.Output);
        Assert.Contains($"add-assignment:new-1:{FakeEntraDirectory.CrewRole}", harness.Directory.Calls);
        Assert.DoesNotContain(Email, harness.Errors);
    }

    [Fact]
    public async Task MissingMailSettingsStopBeforeTheWindowOpens()
    {
        UsersHarness harness = Harness();
        harness.Mailer.SettingsProblem = Error.Validation("To send the invitation set: NASHA_ACS_ENDPOINT.");

        Result result = await harness.Invite().RunAsync(Options(harness), CancellationToken.None);

        Assert.Equal(ErrorKind.Validation, result.Error!.Kind);
        Assert.Empty(harness.Connector.Connections);
        Assert.Empty(harness.Directory.Writes);
    }

    [Fact]
    public async Task ATimeoutClosesTheWindow()
    {
        UsersHarness harness = Harness();

        Result result = await harness.Invite().RunAsync(Options(harness, minutes: 1), CancellationToken.None);

        Assert.Equal(ErrorKind.Conflict, result.Error!.Kind);
        Assert.Contains("Timed out after 1 minutes", result.Error!.Message);
        Assert.Equal("set-signup:False", harness.Directory.Writes.Last());
        Assert.False(harness.Directory.SignUpAllowed);
    }

    [Fact]
    public async Task AnErrorWhileWaitingClosesTheWindow()
    {
        UsersHarness harness = Harness();
        harness.Directory.OnListUsers = directory =>
        {
            if (directory.ListCount >= 3)
            {
                throw new EntraDirectoryException("Microsoft Graph answered 500.", 500);
            }
        };

        Result result = await harness.Invite().RunAsync(Options(harness), CancellationToken.None);

        Assert.True(result.IsFailure);
        Assert.False(harness.Directory.SignUpAllowed);
        Assert.Equal("set-signup:False", harness.Directory.Writes.Last());
    }

    [Fact]
    public async Task CancellationClosesTheWindowWithAFreshToken()
    {
        UsersHarness harness = Harness();
        using CancellationTokenSource source = new();
        harness.Pause.OnPause = count =>
        {
            if (count == 2)
            {
                source.Cancel();
            }
        };

        Result result = await harness.Invite().RunAsync(Options(harness), source.Token);

        Assert.True(result.IsFailure);
        Assert.False(harness.Directory.SignUpAllowed);
        Assert.Equal("set-signup:False", harness.Directory.Writes.Last());
    }

    [Fact]
    public async Task ACloseThatCannotBeConfirmedIsLoud()
    {
        UsersHarness harness = Harness();
        harness.Directory.IgnoreClose = true;
        SignUpOnPoll(harness, poll: 1);

        Result result = await harness.Invite().RunAsync(Options(harness), CancellationToken.None);

        Assert.True(result.IsFailure);
        Assert.Contains("close-window --apply", harness.Errors);
        Assert.Contains("SIGN-UP MAY STILL BE ON", harness.Errors);
    }

    [Fact]
    public async Task AFailedOpenStillTriesToClose()
    {
        UsersHarness harness = Harness();
        harness.Directory.FailSetSignUp = allowed => allowed ? new EntraDirectoryException("Microsoft Graph answered 500.", 500) : null;

        Result result = await harness.Invite().RunAsync(Options(harness), CancellationToken.None);

        Assert.True(result.IsFailure);
        Assert.Equal(["set-signup:True", "set-signup:False"], harness.Directory.Writes.Where(call => call.StartsWith("set-signup", StringComparison.Ordinal)));
        Assert.Empty(harness.Mailer.Sent);
    }

    [Fact]
    public async Task ARoleAssignmentThatIsNotVisibleYetIsRetried()
    {
        UsersHarness harness = Harness();
        harness.Directory.AssignFailures = 2;
        SignUpOnPoll(harness, poll: 1);

        Result result = await harness.Invite().RunAsync(Options(harness), CancellationToken.None);

        Assert.True(result.IsSuccess);
        Assert.Contains($"add-assignment:new-1:{FakeEntraDirectory.CrewRole}", harness.Directory.Calls);
    }

    [Fact]
    public async Task SomeoneWhoAlreadyHasAnAccountIsNotInvited()
    {
        UsersHarness harness = Harness();
        harness.Directory.WithUser(FakeEntraDirectory.CodeUser("have-1", Email, "x#EXT#@svnasha.onmicrosoft.com"));

        Result result = await harness.Invite().RunAsync(Options(harness), CancellationToken.None);

        Assert.Equal(ErrorKind.Validation, result.Error!.Kind);
        Assert.Empty(harness.Directory.Writes);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(61)]
    public async Task TheWindowLengthIsLimited(int minutes)
    {
        UsersHarness harness = Harness();

        Result result = await harness.Invite().RunAsync(Options(harness, minutes: minutes), CancellationToken.None);

        Assert.Equal(ErrorKind.Validation, result.Error!.Kind);
    }

    [Fact]
    public async Task TheEmailsDeadlineUsesTheBoatsZone()
    {
        UsersHarness harness = Harness();
        SignUpOnPoll(harness, poll: 1);

        await harness.Invite().RunAsync(Options(harness, minutes: 15), CancellationToken.None);

        // 15:00 UTC plus 15 minutes is 10:15 in New York in December (UTC-05:00).
        Assert.Contains("10:15 boat time (America/New_York, UTC-05:00)", harness.Mailer.Sent[0].PlainText);
    }
}
