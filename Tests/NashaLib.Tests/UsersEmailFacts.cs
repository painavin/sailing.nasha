/*
 * Module Name
 *
 *      UsersEmailFacts.cs
 *
 * Abstract
 *
 *      Which address `users` shows and matches, for the three real account shapes: code, Google and a Microsoft-account guest.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Threading;
using System.Threading.Tasks;

using NashaLib.Commands;
using NashaLib.Users;

using Xunit;

namespace NashaLib.Tests;

public class UsersEmailFacts
{
    private const string GoogleId = "113115504954935387572";

    private static readonly CancellationToken _none = CancellationToken.None;

    private static readonly DateTimeOffset _created = new(2026, 12, 1, 0, 0, 0, TimeSpan.Zero);

    private static readonly DirectoryUser _code = FakeEntraDirectory.CodeUser("code-1", "code@example.com", "00000000-0000-0000-0000-000000000001@svnasha.onmicrosoft.com", "Cody");

    private static readonly DirectoryUser _google = new("google-1", "Gabi", _created, "Member", "gabi.sample@gmail.com",
        [new DirectoryIdentity("federated", "google.com", GoogleId)]);

    private static readonly DirectoryUser _guest = new("ms-1", "Admin", _created, "Guest", null,
        [new DirectoryIdentity("federated", "MicrosoftAccount", string.Empty), new DirectoryIdentity("userPrincipalName", "svnasha.onmicrosoft.com", "admin_live.com#EXT#@svnasha.onmicrosoft.com")]);

    private static UsersHarness Harness()
    {
        var harness = new UsersHarness();
        harness.Directory.WithUser(_code).WithUser(_google).WithUser(_guest);
        return harness;
    }

    [Fact]
    public void EmailOfUsesTheIdentityOnlyForCodeAndPasswordAccounts()
    {
        var password = new DirectoryUser("pw-1", null, _created, "Member", null, [new DirectoryIdentity("emailAddress", "svnasha.onmicrosoft.com", "pw@example.com")]);

        Assert.Equal("code@example.com", UserRules.EmailOf(_code));
        Assert.Equal("pw@example.com", UserRules.EmailOf(password));
        Assert.Equal("gabi.sample@gmail.com", UserRules.EmailOf(_google));
        Assert.Null(UserRules.EmailOf(_guest));
    }

    [Fact]
    public void HasEmailMatchesGoogleByMailAndNeverByNumericId()
    {
        Assert.True(UserRules.HasEmail(_google, "GABI.sample@gmail.com"));
        Assert.False(UserRules.HasEmail(_google, GoogleId));
        Assert.False(UserRules.HasEmail(_guest, string.Empty));
        Assert.True(UserRules.HasEmail(_code, "code@example.com"));
    }

    [Fact]
    public async Task ListShowsTheGoogleAddressNotTheNumericId()
    {
        var harness = Harness();

        await new UsersListCommand(harness.Session, harness.Console).RunAsync(harness.Connection, _none);

        Assert.Contains("gabi.sample@gmail.com", harness.Output);
        Assert.DoesNotContain(GoogleId, harness.Output);
        Assert.Contains("code@example.com", harness.Output);
        Assert.Contains("(no email)", harness.Output);
    }

    [Fact]
    public async Task AssignAndRemoveFindAGoogleAccountByItsMail()
    {
        var harness = Harness();

        var assign = await new UsersAssignCommand(harness.Session, harness.Console)
            .RunAsync(new RoleVerbInput(harness.Connection, "gabi.sample@gmail.com", "crew", Apply: true, Yes: true), _none);
        var remove = await new UsersRemoveCommand(harness.Session, harness.Console, harness.Pause)
            .RunAsync(new RemoveOptions(harness.Connection, "gabi.sample@gmail.com"), _none);

        Assert.True(assign.IsSuccess);
        Assert.Contains($"add-assignment:google-1:{FakeEntraDirectory.CrewRole}", harness.Directory.Writes);
        Assert.True(remove.IsSuccess);
        Assert.Contains("Dry run", harness.Output);
    }
}
