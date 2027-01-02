/*
 * Module Name
 *
 *      AlertRecipients.cs
 *
 * Reference
 *
 *      docs/architecture/notify/alarm-delivery.md section 6
 *      docs/architecture/notify/alarms.md section 3
 *
 * Abstract
 *
 *      Who an alarm can reach: the people on Nasha:Alerts:Recipients, in that
 *      order (the escalation order), who may be alerted and still have a
 *      channel. The key and the email stay inside the server.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using NashaLib.Common;
using NashaLib.People;
using NashaLib.Settings;

namespace NashaLib.Notify;

public sealed class AlertRecipients(
    IPeopleAlertStore people,
    ISettingsReader settings,
    IAuditLog auditLog,
    TimeProvider timeProvider
) : IAlertRecipients
{
    // The stored list of person ids; an unset list is empty here (the sender
    // treats nobody to alert as its own alarm).
    public static IReadOnlyList<string> ListedIds(SettingsSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);

        List<string> ids = [];
        if (
            snapshot.Stored.TryGetValue(
                SettingKeys.AlertRecipients,
                out JsonNode? stored
            ) && stored is JsonArray list
        )
        {
            foreach (JsonNode? item in list)
            {
                if (
                    item is JsonValue value
                    && value.TryGetValue(out string? id)
                    && id is not null
                )
                {
                    ids.Add(id);
                }
            }
        }

        return ids;
    }

    public const string NoLongerOnTheTeam = "No longer on the team.";

    public const string NoLongerAlertable =
        "No longer has a role that can be alerted.";

    public const string NoChannel = "Has no Pushover key or alert email.";

    public const string UnknownName = "A person no longer on the site";

    public async Task<Result<IReadOnlyList<AlertRecipient>>> ListAsync(
        CancellationToken cancellationToken
    )
    {
        Result<AlertRecipientList> listed = await ListWithSkippedAsync(
            cancellationToken
        );
        return listed.IsFailure
            ? listed.Error
            : Result.Success(listed.Value.Recipients);
    }

    public async Task<Result<AlertRecipientList>> ListWithSkippedAsync(
        CancellationToken cancellationToken
    )
    {
        SettingsSnapshot snapshot = await settings.GetAsync(cancellationToken);
        IReadOnlyList<PersonRecord> records = await people.ListRecordsAsync(
            cancellationToken
        );
        Dictionary<string, PersonRecord> byId = new(StringComparer.Ordinal);
        foreach (PersonRecord record in records)
        {
            byId[record.Id] = record;
        }

        List<AlertRecipient> recipients = [];
        List<SkippedRecipient> skipped = [];
        foreach (string id in ListedIds(snapshot))
        {
            if (!byId.TryGetValue(id, out PersonRecord? person))
            {
                skipped.Add(
                    new SkippedRecipient(id, UnknownName, NoLongerOnTheTeam)
                );
            }
            else if (person.DisabledAt is not null)
            {
                skipped.Add(
                    new SkippedRecipient(
                        id,
                        person.DisplayName,
                        NoLongerOnTheTeam
                    )
                );
            }
            else if (!person.CanBeAlerted)
            {
                skipped.Add(
                    new SkippedRecipient(
                        id,
                        person.DisplayName,
                        NoLongerAlertable
                    )
                );
            }
            else if (
                !person.HasPushover && string.IsNullOrEmpty(person.AlertEmail)
            )
            {
                skipped.Add(
                    new SkippedRecipient(id, person.DisplayName, NoChannel)
                );
            }
            else
            {
                recipients.Add(
                    new AlertRecipient(
                        person.Id,
                        person.DisplayName,
                        person.HasPushover ? person.PushoverKey : null,
                        string.IsNullOrEmpty(person.AlertEmail)
                            ? null
                            : person.AlertEmail
                    )
                );
            }
        }

        return Result.Success(new AlertRecipientList(recipients, skipped));
    }

    public async Task<Result> ClearPushoverKeyAsync(
        string personId,
        string reason,
        CancellationToken cancellationToken
    )
    {
        // The reason is for the caller's own log; the audit says what happened
        // to whom, never a key.
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);

        Result<PersonRecord> cleared = await people.UpdateAsync(
            personId,
            record =>
                record with
                {
                    PushoverKey = null,
                    PushoverSubscribedAt = null,
                },
            cancellationToken
        );
        if (cleared.IsFailure)
        {
            return cleared.Error;
        }

        await AlertAudit.AppendAsync(
            auditLog,
            timeProvider,
            cleared.Value,
            AuditActions.AlertPushoverKeyCleared,
            AlertAudit.SystemActor,
            cancellationToken
        );
        return Result.Success();
    }
}
