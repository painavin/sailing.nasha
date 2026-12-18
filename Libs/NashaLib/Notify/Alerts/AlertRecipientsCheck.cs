/*
 * Module Name
 *
 *      AlertRecipientsCheck.cs
 *
 * Reference
 *
 *      docs/architecture/notify/alarm-delivery.md section 6
 *      docs/architecture/notify/alarms.md section 3
 *
 * Abstract
 *
 *      The rule for saving the alert list: a person can be added only when they
 *      may be alerted and have subscribed to Pushover alarms. Someone already
 *      on the list stays savable, so the Owner can always remove others.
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
using NashaLib.Settings;

namespace NashaLib.Notify;

public sealed class AlertRecipientsCheck(
    IPeopleAlertStore people,
    ISettingsReader settings
)
{
    public const string NotSubscribedMessage =
        "Only people who have subscribed to Pushover alarms can be added to the alert list.";

    public async Task<Error?> CheckAsync(
        IReadOnlyList<string> proposed,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(proposed);

        IReadOnlyList<string> current = AlertRecipients.ListedIds(
            await settings.GetAsync(cancellationToken)
        );
        List<string> added = proposed
            .Where(id => !current.Contains(id, StringComparer.Ordinal))
            .ToList();
        if (added.Count == 0)
        {
            return null;
        }

        IReadOnlyList<PersonRecord> records = await people.ListRecordsAsync(
            cancellationToken
        );
        foreach (string id in added)
        {
            PersonRecord? person = records.FirstOrDefault(record =>
                record.Id == id
            );
            if (person is null || !person.CanBeAlerted || !person.HasPushover)
            {
                return Error.Validation("value", NotSubscribedMessage);
            }
        }

        return null;
    }
}
