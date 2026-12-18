/*
 * Module Name
 *
 *      IPeopleAlertStore.cs
 *
 * Reference
 *
 *      docs/architecture/notify/alarm-delivery.md section 6
 *
 * Abstract
 *
 *      Reads and changes the alarm fields of a person record (Pushover key,
 *      alert email, pending attempt; alarm-delivery section 6). A sign-in never
 *      goes through here and never touches them; these never touch the sign-in
 *      fields.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using NashaLib.Common;

namespace NashaLib.People;

// The whole record leaves this interface, so callers are server code only:
// nothing here goes to a browser as is.
public interface IPeopleAlertStore
{
    Task<IReadOnlyList<PersonRecord>> ListRecordsAsync(
        CancellationToken cancellationToken
    );

    // Null when the person has never signed in.
    Task<PersonRecord?> GetAsync(
        string personId,
        CancellationToken cancellationToken
    );

    // Read, change, write as one step that retries on a concurrent write;
    // change may run more than once. A failure from change writes nothing and
    // comes back unchanged. NotFound when there is no such person.
    Task<Result<PersonRecord>> UpdateAsync(
        string personId,
        Func<PersonRecord, Result<PersonRecord>> change,
        CancellationToken cancellationToken
    );
}
