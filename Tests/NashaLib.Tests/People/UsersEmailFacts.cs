/*
 * Module Name
 *
 *      UsersEmailFacts.cs
 *
 * Abstract
 *
 *      Which address `users` shows and matches, for the three real account
 *      shapes: code, Google and a Microsoft-account guest.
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
using NashaLib.People;
using Xunit;

namespace NashaLib.Tests;

public class UsersEmailFacts
{
    private const string GoogleId = "113115504954935387572";

    private static readonly CancellationToken _none = CancellationToken.None;

    private static readonly DateTimeOffset _created = new(
        2026,
        12,
        1,
        0,
        0,
        0,
        TimeSpan.Zero
    );

    private static readonly DirectoryUser _code = FakeEntraDirectory.CodeUser(
        "code-1",
        "code@example.com",
        "00000000-0000-0000-0000-000000000001@svnasha.onmicrosoft.com",
        "Cody"
    );

    private static readonly DirectoryUser _google = new(
        "google-1",
        "Gabi",
        _created,
        "Member",
        "gabi.sample@gmail.com",
        [new DirectoryIdentity("federated", "google.com", GoogleId)]
    );

    private static readonly DirectoryUser _guest = new(
        "ms-1",
        "Admin",
        _created,
        "Guest",
        null,
        [
            new DirectoryIdentity(
                "federated",
                "MicrosoftAccount",
                string.Empty
            ),
            new DirectoryIdentity(
                "userPrincipalName",
                "svnasha.onmicrosoft.com",
                "admin_live.com#EXT#@svnasha.onmicrosoft.com"
            ),
        ]
    );

    // The custom Microsoft sign-in's real shape: issuer login.live.com, an
    // opaque id, a GUID sign-in name; the address is the user's mail.
    private static readonly DirectoryUser _liveCom = new(
        "live-1",
        "Shannon",
        _created,
        "Member",
        "shannon.sample@outlook.com",
        [
            new DirectoryIdentity(
                "federated",
                "login.live.com",
                "1a2b3c4d5e6f7a8b"
            ),
            new DirectoryIdentity(
                "userPrincipalName",
                "svnasha.onmicrosoft.com",
                "7c1f0a52-0b6e-4c53-9f0e-2d3c5a7b9e11@svnasha.onmicrosoft.com"
            ),
        ]
    );

    private static UsersHarness Harness()
    {
        UsersHarness harness = new();
        harness.Directory.WithUser(_code).WithUser(_google).WithUser(_guest);
        return harness;
    }

    [Fact]
    public void EmailOfUsesTheIdentityOnlyForCodeAndPasswordAccounts()
    {
        DirectoryUser password = new(
            "pw-1",
            null,
            _created,
            "Member",
            null,
            [
                new DirectoryIdentity(
                    "emailAddress",
                    "svnasha.onmicrosoft.com",
                    "pw@example.com"
                ),
            ]
        );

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
        UsersHarness harness = Harness();

        await new UsersListCommand(harness.Session, harness.Console).RunAsync(
            harness.Connection,
            _none
        );

        Assert.Contains("gabi.sample@gmail.com", harness.Output);
        Assert.DoesNotContain(GoogleId, harness.Output);
        Assert.Contains("code@example.com", harness.Output);
        Assert.Contains("(no email)", harness.Output);
    }

    [Fact]
    public void LoginLiveComIsAMicrosoftAccountWhoseAddressIsTheMail()
    {
        Assert.Equal(
            IdentityKind.MicrosoftAccount,
            UserRules.Classify(_liveCom)
        );
        Assert.Equal(
            "microsoft",
            UserRules.Describe(UserRules.Classify(_liveCom))
        );
        Assert.Equal("shannon.sample@outlook.com", UserRules.EmailOf(_liveCom));
        Assert.True(UserRules.HasEmail(_liveCom, "SHANNON.sample@outlook.com"));
        Assert.False(UserRules.HasEmail(_liveCom, "1a2b3c4d5e6f7a8b"));
    }

    [Fact]
    public async Task ListShowsALoginLiveComAccountAsMicrosoft()
    {
        UsersHarness harness = new();
        harness.Directory.WithUser(_liveCom);

        await new UsersListCommand(harness.Session, harness.Console).RunAsync(
            harness.Connection,
            _none
        );

        Assert.Contains("microsoft", harness.Output);
        Assert.DoesNotContain("other", harness.Output);
        Assert.Contains("shannon.sample@outlook.com", harness.Output);
    }

    [Fact]
    public async Task TheTenantAdminIsLabelledAdminAndALoginLiveComAccountIsAGuest()
    {
        UsersHarness harness = new();
        harness.Directory.WithUser(_guest).WithUser(_liveCom);

        await new UsersListCommand(harness.Session, harness.Console).RunAsync(
            harness.Connection,
            _none
        );

        string[] lines = harness.Output.Split('\n');
        Assert.EndsWith(
            "enabled  admin (tenant)",
            lines
                .First(line =>
                    line.StartsWith("Admin ", StringComparison.Ordinal)
                )
                .TrimEnd(),
            StringComparison.Ordinal
        );
        Assert.EndsWith(
            "microsoft  enabled  guest",
            lines
                .First(line =>
                    line.Contains(
                        "shannon.sample@outlook.com",
                        StringComparison.Ordinal
                    )
                )
                .TrimEnd(),
            StringComparison.Ordinal
        );
        Assert.True(UserRules.IsTenantAdmin(_guest));
        Assert.False(UserRules.IsTenantAdmin(_liveCom));
        Assert.False(UserRules.IsTenantAdmin(_code));
    }

    [Fact]
    public async Task StatusCountsTheTenantAdminSeparatelyFromGuests()
    {
        UsersHarness harness = new();
        harness.Directory.WithUser(_guest).WithUser(_liveCom);

        await new UsersStatusCommand(harness.Session, harness.Console).RunAsync(
            harness.Connection,
            _none
        );

        Assert.Contains("guest        1", harness.Output);
        Assert.Contains("admin        1", harness.Output);
    }

    [Fact]
    public async Task AssignAndDisableFindAGoogleAccountByItsMail()
    {
        UsersHarness harness = Harness();

        Result assign = await new UsersAssignCommand(
            harness.Session,
            harness.Console
        ).RunAsync(
            new RoleVerbInput(
                harness.Connection,
                "gabi.sample@gmail.com",
                "crew",
                Apply: true
            ),
            _none
        );
        Result remove = await new UsersDisableCommand(
            harness.Session,
            harness.Console
        ).RunAsync(
            new DisableOptions(
                harness.Connection,
                "gabi.sample@gmail.com",
                true,
                harness.Mirror
            ),
            _none
        );

        Assert.True(assign.IsSuccess);
        Assert.Contains(
            $"add-assignment:google-1:{FakeEntraDirectory.CrewRole}",
            harness.Directory.Writes
        );
        Assert.True(remove.IsSuccess);
        Assert.Contains("Dry run", harness.Output);
    }
}
