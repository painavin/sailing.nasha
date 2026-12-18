/*
 * Module Name
 *
 *      InMemoryPeopleStore.cs
 *
 * Reference
 *
 *      docs/architecture/people/people.md section 1
 *
 * Abstract
 *
 *      The people list in memory, for Local and for tests: the same write rule
 *      as CosmosPeopleStore. Lost when the host stops, so Local never holds
 *      anyone real.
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

namespace NashaLib.People;

public sealed class InMemoryPeopleStore(TimeProvider time)
    : IPeopleDirectory,
        IPeopleRecorder,
        IPeopleAlertStore
{
    private readonly Lock _gate = new();

    private readonly Dictionary<string, PersonRecord> _people = new(
        StringComparer.Ordinal
    );

    // Writes made, so tests can show an unchanged sign-in made none.
    public int Writes { get; private set; }

    // Test seam: stores a record as is (a retired person, say), as
    // `logbook retire-person` does on stored documents.
    public void Put(PersonRecord person)
    {
        ArgumentNullException.ThrowIfNull(person);
        lock (_gate)
        {
            _people[person.Id] = person;
        }
    }

    public Task<IReadOnlyList<PortalPerson>> ListAsync(
        CancellationToken cancellationToken
    )
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_gate)
        {
            return Task.FromResult<IReadOnlyList<PortalPerson>>([
                .. _people
                    .Values.OrderBy(person => person.Id, StringComparer.Ordinal)
                    .Select(person => person.ToPerson()),
            ]);
        }
    }

    public Task<SignInRecording> RecordAsync(
        PersonSignIn signIn,
        CancellationToken cancellationToken
    )
    {
        cancellationToken.ThrowIfCancellationRequested();
        PersonRecord signedIn = PersonRecord.From(signIn, time.GetUtcNow());
        lock (_gate)
        {
            bool found = _people.TryGetValue(
                signedIn.Id,
                out PersonRecord? stored
            );
            if (found && !stored!.NeedsWrite(signedIn))
            {
                return Task.FromResult(SignInRecording.Unchanged);
            }

            _people[signedIn.Id] = signedIn.WithAlertFieldsOf(stored);
            Writes++;
            return Task.FromResult(
                found ? SignInRecording.Updated : SignInRecording.Created
            );
        }
    }

    public Task<IReadOnlyList<PersonRecord>> ListRecordsAsync(
        CancellationToken cancellationToken
    )
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_gate)
        {
            return Task.FromResult<IReadOnlyList<PersonRecord>>([
                .. _people.Values.OrderBy(
                    person => person.Id,
                    StringComparer.Ordinal
                ),
            ]);
        }
    }

    public Task<PersonRecord?> GetAsync(
        string personId,
        CancellationToken cancellationToken
    )
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_gate)
        {
            return Task.FromResult(_people.GetValueOrDefault(personId));
        }
    }

    public Task<Result<PersonRecord>> UpdateAsync(
        string personId,
        Func<PersonRecord, Result<PersonRecord>> change,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(change);
        cancellationToken.ThrowIfCancellationRequested();
        lock (_gate)
        {
            if (!_people.TryGetValue(personId, out PersonRecord? stored))
            {
                return Task.FromResult<Result<PersonRecord>>(
                    Error.NotFound("There is no such person.")
                );
            }

            Result<PersonRecord> changed = change(stored);
            if (changed.IsSuccess)
            {
                _people[personId] = changed.Value;
                Writes++;
            }

            return Task.FromResult(changed);
        }
    }
}
