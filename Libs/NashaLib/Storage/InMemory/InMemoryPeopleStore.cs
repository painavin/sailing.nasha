/*
 * Module Name
 *
 *      InMemoryPeopleStore.cs
 *
 * Abstract
 *
 *      The people list in memory, for Local and for tests (decision #43): the same write rule as
 *      CosmosPeopleStore. Lost when the host stops, so Local never holds anyone real.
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

using NashaLib.Directory;
using NashaLib.Storage.Cosmos;

namespace NashaLib.Storage.InMemory;

public sealed class InMemoryPeopleStore(TimeProvider time) : IPeopleDirectory, IPeopleRecorder
{
    private readonly Lock _gate = new();

    private readonly Dictionary<string, PersonRecord> _people = new(StringComparer.Ordinal);

    // Writes made, so tests can show an unchanged sign-in made none.
    public int Writes { get; private set; }

    // Test seam: stores a record as is (a retired person, say), as `logbook retire-person` does on stored documents.
    public void Put(PersonRecord person)
    {
        ArgumentNullException.ThrowIfNull(person);
        lock (_gate)
        {
            _people[person.Id] = person;
        }
    }

    public Task<IReadOnlyList<PortalPerson>> ListAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_gate)
        {
            return Task.FromResult<IReadOnlyList<PortalPerson>>([.. _people.Values.OrderBy(person => person.Id, StringComparer.Ordinal).Select(person => person.ToPerson())]);
        }
    }

    public Task<SignInRecording> RecordAsync(PersonSignIn signIn, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var signedIn = PersonRecord.From(signIn, time.GetUtcNow());
        lock (_gate)
        {
            var found = _people.TryGetValue(signedIn.Id, out var stored);
            if (found && !stored!.NeedsWrite(signedIn))
            {
                return Task.FromResult(SignInRecording.Unchanged);
            }

            _people[signedIn.Id] = signedIn;
            Writes++;
            return Task.FromResult(found ? SignInRecording.Updated : SignInRecording.Created);
        }
    }
}
