/*
 * Module Name
 *
 *      IPeopleDirectory.cs
 *
 * Reference
 *
 *      docs/architecture/people/people.md section 1
 *      docs/architecture/common/observability.md section 1
 *      docs/architecture/people/people.md section 3
 *
 * Abstract
 *
 *      The people who have signed in and their app roles as of their last
 *      sign-in, and the side that records them. Entra's Graph directory needs a
 *      premium add-on, so the list is built from sign-ins.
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

namespace NashaLib.People;

// Email is personal data: the API returns it to the Owner only, never in a
// public response. Logs may carry it. DisabledAt marks a disabled account: the
// name still reads on their history, but they are not offered for new work.
public sealed record PortalPerson(
    string ObjectId,
    string DisplayName,
    IReadOnlyList<string> Roles,
    string? Email = null,
    DateTimeOffset? DisabledAt = null
);

// What one sign-in tells us about someone. Roles are the app role values the
// token carried.
public sealed record PersonSignIn(
    string ObjectId,
    string DisplayName,
    string? Email,
    IReadOnlyList<string> Roles
);

// Throws on an infrastructure failure: callers answer 5xx and never show a
// made-up list.
public interface IPeopleDirectory
{
    Task<IReadOnlyList<PortalPerson>> ListAsync(
        CancellationToken cancellationToken
    );
}

public enum SignInRecording
{
    Unchanged,
    Created,
    Updated,
}

public interface IPeopleRecorder
{
    // Writes only when the name, email or roles changed, or the last write is a
    // day old (saves Cosmos RUs).
    Task<SignInRecording> RecordAsync(
        PersonSignIn signIn,
        CancellationToken cancellationToken
    );
}
