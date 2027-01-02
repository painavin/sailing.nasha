/*
 * Module Name
 *
 *      EntraImportAccounts.cs
 *
 * Reference
 *
 *      docs/architecture/export/sqlite-archive.md section 7.2
 *      docs/architecture/people/people.md section 3
 *
 * Abstract
 *
 *      IImportAccounts over the users verbs' own Graph session: lists the
 *      tenant's accounts and creates a disabled one with no invitation. The
 *      create shape copies `users create` and is unproven until the trial in
 *      the people document passes.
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

namespace NashaLib.Export;

internal sealed class EntraImportAccounts(
    UsersSession session,
    IGuidSource guids
) : IImportAccounts
{
    private UsersConnected? _connected;

    private PeopleSnapshot? _snapshot;

    public async Task<ImportAccountList> ListAsync(
        CancellationToken cancellationToken
    )
    {
        UsersConnected connected = await ConnectAsync(cancellationToken);
        Result<PeopleSnapshot> loaded = await connected.People.LoadAsync(
            cancellationToken
        );
        _snapshot = loaded.IsFailure
            ? throw new ImportAccountsException(loaded.Error.Message)
            : loaded.Value;
        return new ImportAccountList(
            connected.Context.TenantName,
            [
                .. _snapshot
                    .Users.Select(user =>
                        (User: user, Email: UserRules.EmailOf(user))
                    )
                    .Where(pair => pair.Email is not null)
                    .Select(pair => new ImportAccount(
                        pair.User.Id,
                        pair.Email!.Trim().ToLowerInvariant(),
                        pair.User.AccountEnabled
                    )),
            ]
        );
    }

    public async Task<string> CreateDisabledAsync(
        string email,
        string displayName,
        CancellationToken cancellationToken
    )
    {
        UsersConnected connected = await ConnectAsync(cancellationToken);
        PeopleSnapshot snapshot = _snapshot
            ?? throw new InvalidOperationException(
                "List the accounts before creating one."
            );
        Result<(string Pattern, string SampleEmail)> pattern =
            UsersCreateCommand.DerivePattern(
                snapshot.Users,
                connected.Context.DefaultDomain
            );
        if (pattern.IsFailure)
        {
            throw new ImportAccountsException(pattern.Error.Message);
        }

        string upn = UserRules.ApplyUpnPattern(
            pattern.Value.Pattern,
            email,
            guids.NewGuid()
        );
        DirectoryUser created =
            await connected.People.Directory.CreateUserAsync(
                new NewMember(
                    displayName,
                    [
                        new DirectoryIdentity("federated", "mail", email),
                        new DirectoryIdentity(
                            "userPrincipalName",
                            connected.Context.DefaultDomain,
                            upn
                        ),
                    ],
                    AccountEnabled: false
                ),
                cancellationToken
            );
        return created.Id;
    }

    private async Task<UsersConnected> ConnectAsync(
        CancellationToken cancellationToken
    )
    {
        if (_connected is not null)
        {
            return _connected;
        }

        Result<UsersConnected> connected = await session.ConnectAsync(
            new UsersConnection(null, null),
            cancellationToken
        );
        _connected = connected.IsFailure
            ? throw new ImportAccountsException(connected.Error.Message)
            : connected.Value;
        return _connected;
    }
}
