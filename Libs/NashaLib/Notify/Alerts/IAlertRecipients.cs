/*
 * Module Name
 *
 *      IAlertRecipients.cs
 *
 * Abstract
 *
 *      Who can be alerted (N1, N5): the people with a Pushover key or an alert email, in the order of
 *      Nasha:Alerts:Recipients (the escalation order), and the informational email seam.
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

// The key and the email are personal data: they stay inside the server and are never in an answer to a browser.
public sealed record AlertRecipient(string PersonId, string DisplayName, string? PushoverKey, string? AlertEmail);

public interface IAlertRecipients
{
    Task<Result<IReadOnlyList<AlertRecipient>>> ListAsync(CancellationToken cancellationToken);

    // Used when a stored key no longer works (the person left Pushover): the card says so, and nothing is sent to it.
    Task<Result> ClearPushoverKeyAsync(string personId, string reason, CancellationToken cancellationToken);
}

// Informational only: an email cannot be acknowledged and never decides an alarm's outcome.
public sealed record AlertEmail(string To, string Subject, string PlainText);

public interface IAlertMailer
{
    Task<Result> SendAsync(AlertEmail email, CancellationToken cancellationToken);
}
