/*
 * Module Name
 *
 *      UsersCliFacts.cs
 *
 * Reference
 *
 *      docs/architecture/people/people.md section 2
 *
 * Abstract
 *
 *      The users verbs in the command tree: --apply is what makes a run count
 *      as writing for the production guard, and the verbs refuse --env because
 *      they only ever act on the real tenant.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.CommandLine;
using System.Linq;
using NashaLib.Common;
using NashaLib.People;
using Xunit;

namespace NashaLib.Tests;

public class UsersCliFacts
{
    private static NashaCli NewCli() =>
        new(_ => throw new InvalidOperationException("not built in this test"));

    private static ParseResult Parse(NashaCli cli, string commandLine) =>
        cli.RootCommand.Parse(
            commandLine.Split(' ', StringSplitOptions.RemoveEmptyEntries)
        );

    [Theory]
    [InlineData("users open-window --apply", true)]
    [InlineData("users close-window", false)]
    [InlineData("users assign --email a@b.co --role crew --apply", true)]
    [InlineData("users unassign --email a@b.co --role crew", false)]
    [InlineData("users set-role --email a@b.co --role crew --apply", true)]
    [InlineData("users disable --email a@b.co --apply", true)]
    [InlineData("users disable --email a@b.co", false)]
    [InlineData("users enable --email a@b.co --apply", true)]
    [InlineData(
        "users create --email a@b.co --display-name X --role crew --experimental --apply",
        true
    )]
    [InlineData("users status", false)]
    [InlineData("users list", false)]
    [InlineData("users roles", false)]
    public void ApplyIsWhatCountsAsWriting(string commandLine, bool writes)
    {
        NashaCli cli = NewCli();

        ParseResult parsed = Parse(cli, commandLine);

        Assert.Empty(parsed.Errors);
        GuardedVerbAction action = Assert.IsType<GuardedVerbAction>(
            parsed.CommandResult.Command.Action
        );
        Assert.Equal(writes, action.WritesFor(parsed));
    }

    [Fact]
    public void EveryUsersVerbIsRegisteredBehindTheGuard()
    {
        NashaCli cli = NewCli();

        Command users = cli.RootCommand.Subcommands.Single(command =>
            command.Name == "users"
        );

        Assert.Equal(
            [
                "assign",
                "close-window",
                "create",
                "disable",
                "enable",
                "list",
                "open-window",
                "roles",
                "set-role",
                "status",
                "unassign",
            ],
            users
                .Subcommands.Select(command => command.Name)
                .Order(StringComparer.Ordinal)
        );
        Assert.All(users.Subcommands, command =>
            Assert.IsType<GuardedVerbAction>(command.Action)
        );
    }

    [Fact]
    public void NamingAnEnvironmentIsRefused()
    {
        NashaCli cli = NewCli();

        Assert.NotNull(
            UsersSession.RefuseEnv(cli, Parse(cli, "users status --env prod"))
        );
        Assert.Null(UsersSession.RefuseEnv(cli, Parse(cli, "users status")));
    }
}
