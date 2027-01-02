/*
 * Module Name
 *
 *      UsersFakes.cs
 *
 * Abstract
 *
 *      Fakes for the users verbs: an in-memory tenant, a connector that returns
 *      it, and a pause that moves a fake clock. Nothing here touches the
 *      network.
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
using Microsoft.Extensions.Options;
using NashaLib.Common;
using NashaLib.Logbook;
using NashaLib.People;
using NashaLib.Settings;

namespace NashaLib.Tests;

internal sealed class FakeEntraDirectory : IEntraDirectory
{
    public const string TenantId = "tenant-1";

    public const string AdminId = "admin-1";

    public const string OwnerRole = "role-owner";

    public const string CrewRole = "role-crew";

    public const string EditorRole = "role-editor";

    public List<string> Calls { get; } = [];

    public List<DirectoryUser> Users { get; } = [];

    public List<RoleAssignment> Assignments { get; } = [];

    public bool SignUpAllowed { get; set; }

    public string FlowName { get; set; } = UserRules.SignUpFlowName;

    // Called at the start of every user listing, so a test can make a person
    // "sign up" at a chosen poll.
    public Action<FakeEntraDirectory>? OnListUsers { get; set; }

    public Func<bool, Exception?>? FailSetSignUp { get; set; }

    public bool IgnoreClose { get; set; }

    public int ListCount { get; private set; }

    public int AssignFailures { get; set; }

    public TenantContext Context { get; set; } =
        new(
            TenantId,
            "svnasha",
            "svnasha.onmicrosoft.com",
            AdminId,
            "Admin Name"
        )
        {
            AdminAddress = "admin@example.com",
        };

    public WebApp App { get; } =
        new(
            "sp-1",
            [
                new AppRoleInfo(OwnerRole, "owner"),
                new AppRoleInfo(EditorRole, "editor"),
                new AppRoleInfo(CrewRole, "crew"),
                new AppRoleInfo("role-shore", "lookout"),
            ]
        );

    public IEnumerable<string> Writes =>
        Calls.Where(call => !call.StartsWith("get:", StringComparison.Ordinal));

    public static DirectoryUser CodeUser(
        string id,
        string email,
        string upn,
        string name = "Someone"
    ) =>
        new(
            id,
            name,
            new DateTimeOffset(2026, 12, 1, 0, 0, 0, TimeSpan.Zero),
            "Member",
            null,
            [
                new DirectoryIdentity("federated", "mail", email),
                new DirectoryIdentity(
                    "userPrincipalName",
                    "svnasha.onmicrosoft.com",
                    upn
                ),
            ]
        );

    public FakeEntraDirectory WithUser(
        DirectoryUser user,
        string? roleId = null
    )
    {
        Users.Add(user);
        if (roleId is not null)
        {
            Assignments.Add(
                new RoleAssignment(
                    $"assign-{user.Id}-{roleId}",
                    user.Id,
                    roleId
                )
            );
        }

        return this;
    }

    public Task<TenantContext> GetContextAsync(
        CancellationToken cancellationToken
    )
    {
        Calls.Add("get:context");
        return Task.FromResult(Context);
    }

    public Task<SignUpFlow?> FindSignUpFlowAsync(
        string displayName,
        CancellationToken cancellationToken
    )
    {
        Calls.Add("get:flow");
        return Task.FromResult<SignUpFlow?>(
            displayName == FlowName
                ? new SignUpFlow("flow-1", displayName, SignUpAllowed)
                : null
        );
    }

    public Task SetSignUpAllowedAsync(
        string flowId,
        bool allowed,
        CancellationToken cancellationToken
    )
    {
        Calls.Add($"set-signup:{allowed}");
        if (FailSetSignUp?.Invoke(allowed) is { } failure)
        {
            throw failure;
        }

        if (!(IgnoreClose && !allowed))
        {
            SignUpAllowed = allowed;
        }

        return Task.CompletedTask;
    }

    public Task<IReadOnlyList<DirectoryUser>> ListUsersAsync(
        CancellationToken cancellationToken
    )
    {
        cancellationToken.ThrowIfCancellationRequested();
        Calls.Add("get:users");
        ListCount++;
        OnListUsers?.Invoke(this);
        return Task.FromResult<IReadOnlyList<DirectoryUser>>(Users.ToList());
    }

    public Task<DirectoryUser> CreateUserAsync(
        NewMember member,
        CancellationToken cancellationToken
    )
    {
        Calls.Add("create-user");
        DirectoryUser user = new(
            $"user-{Users.Count + 1}",
            member.DisplayName,
            DateTimeOffset.UnixEpoch,
            "Member",
            null,
            member.Identities,
            member.AccountEnabled
        );
        Users.Add(user);
        return Task.FromResult(user);
    }

    public Task SetAccountEnabledAsync(
        string userId,
        bool enabled,
        CancellationToken cancellationToken
    )
    {
        Calls.Add($"{(enabled ? "enable" : "disable")}-user:{userId}");
        int index = Users.FindIndex(user => user.Id == userId);
        Users[index] = Users[index] with { AccountEnabled = enabled };
        return Task.CompletedTask;
    }

    public Task<WebApp?> FindWebAppAsync(
        string displayName,
        CancellationToken cancellationToken
    )
    {
        Calls.Add("get:app");
        return Task.FromResult<WebApp?>(
            displayName == UserRules.WebAppName ? App : null
        );
    }

    public Task<IReadOnlyList<RoleAssignment>> ListAssignmentsAsync(
        string servicePrincipalId,
        CancellationToken cancellationToken
    )
    {
        Calls.Add("get:assignments");
        return Task.FromResult<IReadOnlyList<RoleAssignment>>(
            Assignments.ToList()
        );
    }

    public Task<RoleAssignment> AddAssignmentAsync(
        string servicePrincipalId,
        string userId,
        string appRoleId,
        CancellationToken cancellationToken
    )
    {
        if (AssignFailures > 0)
        {
            AssignFailures--;
            Calls.Add("add-assignment-failed");
            throw new EntraDirectoryException(
                "Resource does not exist yet.",
                404
            );
        }

        Calls.Add($"add-assignment:{userId}:{appRoleId}");
        RoleAssignment assignment = new(
            $"assign-{userId}-{appRoleId}",
            userId,
            appRoleId
        );
        Assignments.Add(assignment);
        return Task.FromResult(assignment);
    }

    public Task RemoveAssignmentAsync(
        string servicePrincipalId,
        string assignmentId,
        CancellationToken cancellationToken
    )
    {
        Calls.Add($"remove-assignment:{assignmentId}");
        Assignments.RemoveAll(assignment => assignment.Id == assignmentId);
        return Task.CompletedTask;
    }
}

internal sealed class FakeEntraConnector(IEntraDirectory directory)
    : IEntraConnector
{
    public List<UsersConnection> Connections { get; } = [];

    public Task<Result<IEntraDirectory>> ConnectAsync(
        UsersConnection connection,
        CancellationToken cancellationToken
    )
    {
        Connections.Add(connection);
        return Task.FromResult(Result.Success(directory));
    }
}

// Pausing moves the fake clock instead of waiting, so a ten-second poll costs
// nothing.
internal sealed class FakePause(FixedTimeProvider clock) : IPause
{
    public List<TimeSpan> Pauses { get; } = [];

    public Action<int>? OnPause { get; set; }

    public Task PauseAsync(
        TimeSpan duration,
        CancellationToken cancellationToken
    )
    {
        cancellationToken.ThrowIfCancellationRequested();
        Pauses.Add(duration);
        clock.Now += duration;
        OnPause?.Invoke(Pauses.Count);
        return Task.CompletedTask;
    }
}

// Everything a verb needs, wired by hand around the fakes.
internal sealed class FakePersonDisabledMirror(FakeEntraDirectory directory)
    : IPersonDisabledMirror
{
    public List<(
        SetPersonDisabledOptions Options,
        string[] EntraWritesSoFar
    )> Calls { get; } = [];

    // What the next call returns.
    public Result Outcome { get; set; } = Result.Success();

    public Task<Result> SetAsync(
        SetPersonDisabledOptions options,
        CancellationToken cancellationToken
    )
    {
        Calls.Add((options, [.. directory.Writes]));
        return Task.FromResult(Outcome);
    }
}

internal sealed class UsersHarness
{
    public const string Tenant = FakeEntraDirectory.TenantId;

    public UsersHarness(bool interactive = true, params string?[] input)
    {
        Console = new FakeConsole(interactive, input);
        Clock = new FixedTimeProvider(
            new DateTimeOffset(2026, 12, 9, 15, 0, 0, TimeSpan.Zero)
        );
        Pause = new FakePause(Clock);
        Connector = new FakeEntraConnector(Directory);
        Mirror = new FakePersonDisabledMirror(Directory);
        Session = new UsersSession(
            Connector,
            Options.Create(new EntraOptions { TenantId = Tenant }),
            Console
        );
    }

    public FakeEntraDirectory Directory { get; } = new();

    public FakeConsole Console { get; }

    public FixedTimeProvider Clock { get; }

    public FakePause Pause { get; }

    public FakeEntraConnector Connector { get; }

    public FakePersonDisabledMirror Mirror { get; }

    public UsersSession Session { get; }

    public UsersConnection Connection { get; } = new(null, null);

    public string Output => Console.OutWriter.ToString();

    public string Errors => Console.ErrorWriter.ToString();
}

internal sealed class FixedGuids : IGuidSource
{
    private int _next;

    public Guid NewGuid() => new($"00000000-0000-4000-8000-{++_next:D12}");
}
