/*
 * Module Name
 *
 *      ImportAccounts.cs
 *
 * Reference
 *
 *      docs/architecture/export/sqlite-archive.md section 7.2
 *      docs/architecture/people/people.md section 3
 *
 * Abstract
 *
 *      The seam between the import and the sign-in tenant (so tests use a
 *      fake) and the plan that decides, per person in the archive, whether an
 *      account exists already or must be created disabled.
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

namespace NashaLib.Export;

// Email is lower case and trimmed; it is shown only on the Owner's terminal.
public sealed record ImportAccount(string ObjectId, string Email, bool Enabled);

public sealed record ImportAccountList(
    string TenantName,
    IReadOnlyList<ImportAccount> Accounts
);

// A failure of the tenant side; the import stops and says so.
public sealed class ImportAccountsException(string message)
    : Exception(message);

// Never deletes an account: the only writes are creating one, disabled and
// with no invitation.
public interface IImportAccounts
{
    Task<ImportAccountList> ListAsync(CancellationToken cancellationToken);

    // Returns the new object id.
    Task<string> CreateDisabledAsync(
        string email,
        string displayName,
        CancellationToken cancellationToken
    );
}

public sealed record ImportAccountPlan(
    IReadOnlyList<PersonMapEntry> Matched,
    IReadOnlyList<PersonMapEntry> ToCreate,
    IReadOnlyList<PersonMapEntry> NoEmail,
    IReadOnlyList<PersonMapEntry> Ambiguous,
    int AlreadyHere,
    IReadOnlySet<string> DisabledMatched
)
{
    // A person with no email cannot get an account, and two accounts with
    // one email cannot be told apart: the import stops.
    public bool Blocked => NoEmail.Count > 0 || Ambiguous.Count > 0;

    public static ImportAccountPlan Create(
        IReadOnlyList<PersonMapEntry> archivePeople,
        IReadOnlyList<ImportAccount> accounts
    )
    {
        ArgumentNullException.ThrowIfNull(archivePeople);
        ArgumentNullException.ThrowIfNull(accounts);

        List<PersonMapEntry> matched = [];
        List<PersonMapEntry> toCreate = [];
        List<PersonMapEntry> noEmail = [];
        List<PersonMapEntry> ambiguous = [];
        int alreadyHere = 0;
        foreach (
            PersonMapEntry person in archivePeople.OrderBy(
                person => person.OldId,
                StringComparer.Ordinal
            )
        )
        {
            // The same id here is the same person in the same tenant.
            if (
                accounts.Any(account =>
                    string.Equals(
                        account.ObjectId,
                        person.OldId,
                        StringComparison.OrdinalIgnoreCase
                    )
                )
            )
            {
                alreadyHere++;
                continue;
            }

            if (string.IsNullOrWhiteSpace(person.Email))
            {
                noEmail.Add(person);
                continue;
            }

            List<ImportAccount> found =
            [
                .. accounts.Where(account =>
                    PersonMapBuilder.SameEmail(account.Email, person.Email)
                ),
            ];
            switch (found.Count)
            {
                case 0:
                    toCreate.Add(person);
                    break;
                case 1:
                    matched.Add(
                        person with
                        {
                            NewId = found[0].ObjectId,
                            MatchedBy = PersonMapFormat.MatchedByEmail,
                        }
                    );
                    break;
                default:
                    ambiguous.Add(person);
                    break;
            }
        }

        return new ImportAccountPlan(
            matched,
            toCreate,
            noEmail,
            ambiguous,
            alreadyHere,
            accounts
                .Where(account => !account.Enabled)
                .Select(account => account.ObjectId)
                .ToHashSet(StringComparer.OrdinalIgnoreCase)
        );
    }

    // The map with each account still to create given the id in created;
    // the dry run passes ids that are never written.
    public PersonMapFile ToMap(
        string archiveVesselId,
        IReadOnlyDictionary<string, string> created
    )
    {
        ArgumentNullException.ThrowIfNull(created);

        List<PersonMapEntry> entries =
        [
            .. Matched,
            .. ToCreate.Select(person =>
                person with
                {
                    NewId = created[person.OldId],
                    MatchedBy = PersonMapFormat.MatchedByEmail,
                }
            ),
        ];
        return new PersonMapFile(
            PersonMapFormat.Format,
            PersonMapFormat.Version,
            archiveVesselId,
            [.. entries.OrderBy(entry => entry.OldId, StringComparer.Ordinal)]
        );
    }
}
