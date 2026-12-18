/*
 * Module Name
 *
 *      IAlertRecipients.cs
 *
 * Reference
 *
 *      docs/architecture/notify/alarm-delivery.md section 6
 *      docs/architecture/notify/alarms.md section 3
 *
 * Abstract
 *
 *      Who can be alerted: the people with a Pushover key or an alert email, in
 *      the order of Nasha:Alerts:Recipients (the escalation order), and the
 *      informational email seam.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using NashaLib.Common;

namespace NashaLib.Notify;

// The key and the email are personal data: they stay inside the server and are
// never in an answer to a browser.
public sealed record AlertRecipient(
    string PersonId,
    string DisplayName,
    string? PushoverKey,
    string? AlertEmail
);

// Someone on the list who cannot be alerted, and why in plain words. The name
// is the stored display name, never an id, a key or an email.
public sealed record SkippedRecipient(
    string PersonId,
    string DisplayName,
    string Reason
);

public sealed record AlertRecipientList(
    IReadOnlyList<AlertRecipient> Recipients,
    IReadOnlyList<SkippedRecipient> Skipped
);

public interface IAlertRecipients
{
    // Only the people who can be alerted, in the list's order.
    Task<Result<IReadOnlyList<AlertRecipient>>> ListAsync(
        CancellationToken cancellationToken
    );

    // The same, plus every listed person who was left out and why: a test alarm
    // must name them.
    Task<Result<AlertRecipientList>> ListWithSkippedAsync(
        CancellationToken cancellationToken
    );

    // Used when a stored key no longer works (the person left Pushover): the
    // card says so, and nothing is sent to it.
    Task<Result> ClearPushoverKeyAsync(
        string personId,
        string reason,
        CancellationToken cancellationToken
    );
}

// Informational only: an email cannot be acknowledged and never decides an
// alarm's outcome.
public sealed record AlertEmail(string To, string Subject, string PlainText);

public interface IAlertMailer
{
    Task<Result> SendAsync(
        AlertEmail email,
        CancellationToken cancellationToken
    );
}
