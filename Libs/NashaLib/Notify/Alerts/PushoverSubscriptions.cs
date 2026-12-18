/*
 * Module Name
 *
 *      PushoverSubscriptions.cs
 *
 * Reference
 *
 *      docs/architecture/notify/alarm-delivery.md section 6
 *
 * Abstract
 *
 *      A person subscribing to, or leaving, Pushover alarms: the address to
 *      send them to, and what Pushover's return is allowed to change. Self
 *      service: the caller names only their own record. The key and the random
 *      value never leave the server, are never logged and never audited. Flow:
 *      alarm-delivery.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Options;
using NashaLib.Common;
using NashaLib.People;
using NashaLib.Settings;

namespace NashaLib.Notify;

// What Pushover sent back to the return page; every field is as the browser
// read it.
public sealed record PushoverReturn(
    string? Rand,
    string? PushoverUserKey,
    bool Unsubscribed,
    bool Declined
);

public enum PushoverReturnOutcome
{
    Subscribed,
    Unsubscribed,
    Declined,
}

public sealed record PushoverStatus(bool Subscribed, DateTimeOffset? Since);

public sealed partial class PushoverSubscriptions(
    IPeopleAlertStore people,
    ISettingsReader settings,
    IOptionsMonitor<SiteOptions> site,
    IPushoverClient pushover,
    IAuditLog auditLog,
    TimeProvider timeProvider
)
{
    // The one address Pushover gives an application's users; the setting's
    // pattern and this check are the same.
    public const string UrlPattern =
        @"^https://pushover\.net/subscribe/[A-Za-z0-9-]{8,80}$";

    // The route the person returns to, under the site's public address.
    public const string ReturnPath = "alerts/subscribed/";

    // One message for every refusal of a return, so it never says which check
    // failed.
    public const string InvalidLinkMessage =
        "That link is no longer valid. Go back to your account and press Subscribe again.";

    public const string NoAddressMessage =
        "The Owner must set the Pushover subscription address first.";

    public async Task<Result<string>> BeginAsync(
        string personId,
        PendingPushoverKind kind,
        CancellationToken cancellationToken
    )
    {
        SettingsSnapshot snapshot = await settings.GetAsync(cancellationToken);
        string address = snapshot.Get<string>(
            SettingKeys.AlertPushoverSubscriptionUrl
        ) ?? string.Empty;
        if (!IsSubscriptionAddress(address))
        {
            return Error.Validation(NoAddressMessage);
        }

        (string rand, PendingPushoverAttempt attempt) = PushoverAttempts.Begin(
            kind,
            timeProvider.GetUtcNow()
        );
        Result<PersonRecord> stored = await people.UpdateAsync(
            personId,
            record =>
            {
                if (!record.CanBeAlerted)
                {
                    return Error.Forbidden(
                        "This needs the Crew, Lookout, Editor or Owner role."
                    );
                }

                return
                    kind == PendingPushoverKind.Unsubscribe
                    && !record.HasPushover
                    ? Error.Validation("You are not subscribed.")
                    : record with
                    {
                        PendingPushover = attempt,
                    };
            },
            cancellationToken
        );
        return stored.IsFailure ? stored.Error : ReturnAddress(address, rand);
    }

    public async Task<Result<PushoverReturnOutcome>> CompleteAsync(
        string personId,
        PushoverReturn returned,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(returned);

        PersonRecord? record = await people.GetAsync(
            personId,
            cancellationToken
        );
        if (
            record is null
            || !record.CanBeAlerted
            || record.PendingPushover is not { } pending
            || !PushoverAttempts.Matches(pending, returned.Rand)
            || !PushoverAttempts.IsLive(pending, timeProvider.GetUtcNow())
        )
        {
            return Error.Validation(InvalidLinkMessage);
        }

        string key = returned.PushoverUserKey?.Trim() ?? string.Empty;
        if (returned.Declined)
        {
            return await ApplyAsync(
                personId,
                pending,
                PushoverReturnOutcome.Declined,
                null,
                cancellationToken
            );
        }

        // A blank key is Pushover saying the person left: only after an
        // unsubscribe attempt, or when it says so.
        if (key.Length == 0)
        {
            return
                pending.Kind == PendingPushoverKind.Unsubscribe
                || returned.Unsubscribed
                ? await ApplyAsync(
                    personId,
                    pending,
                    PushoverReturnOutcome.Unsubscribed,
                    null,
                    cancellationToken
                )
                : Error.Validation(InvalidLinkMessage);
        }

        if (
            pending.Kind != PendingPushoverKind.Subscribe
            || returned.Unsubscribed
            || !PushoverAttempts.IsKeyShape(key)
        )
        {
            return Error.Validation(InvalidLinkMessage);
        }

        // A key that does not work would be a dead alarm channel, so it is
        // refused here, loudly, and never stored.
        Result<PushoverUserCheck> checkedKey = await pushover.ValidateAsync(
            key,
            cancellationToken
        );
        if (checkedKey.IsFailure)
        {
            return checkedKey.Error;
        }

        return checkedKey.Value.Valid
            ? await ApplyAsync(
                personId,
                pending,
                PushoverReturnOutcome.Subscribed,
                key,
                cancellationToken
            )
            : Error.Validation(
                "Pushover did not accept that subscription. Go back to your account and press Subscribe again."
            );
    }

    public async Task<PushoverStatus> StatusAsync(
        string personId,
        CancellationToken cancellationToken
    )
    {
        PersonRecord? record = await people.GetAsync(
            personId,
            cancellationToken
        );
        return record is { HasPushover: true }
            ? new PushoverStatus(true, record.PushoverSubscribedAt)
            : new PushoverStatus(false, null);
    }

    // The pattern's $ also matches before a final newline, which would break
    // the link.
    public static bool IsSubscriptionAddress(string? address) =>
        address is not null
        && address.All(character => !char.IsWhiteSpace(character))
        && SubscriptionAddress().IsMatch(address);

    // Both return links start with the site's public address, which Pushover
    // requires to begin with the subscription's own base address.
    public string ReturnAddress(string subscriptionAddress, string rand)
    {
        string back =
            new Uri(site.CurrentValue.PublicUrl, ReturnPath).AbsoluteUri
            + "?rand="
            + rand;
        return subscriptionAddress
            + "?success="
            + Uri.EscapeDataString(back)
            + "&failure="
            + Uri.EscapeDataString(back + "&declined=1");
    }

    // The change re-checks the stored attempt, so two returns at once cannot
    // both apply it.
    private async Task<Result<PushoverReturnOutcome>> ApplyAsync(
        string personId,
        PendingPushoverAttempt expected,
        PushoverReturnOutcome outcome,
        string? key,
        CancellationToken cancellationToken
    )
    {
        DateTimeOffset now = timeProvider.GetUtcNow();
        Result<PersonRecord> written = await people.UpdateAsync(
            personId,
            record =>
            {
                if (
                    record.PendingPushover != expected
                    || !PushoverAttempts.IsLive(expected, now)
                )
                {
                    return Error.Validation(InvalidLinkMessage);
                }

                return outcome switch
                {
                    PushoverReturnOutcome.Subscribed => record with
                    {
                        PushoverKey = key,
                        PushoverSubscribedAt = now,
                        PendingPushover = null,
                    },
                    PushoverReturnOutcome.Unsubscribed => record with
                    {
                        PushoverKey = null,
                        PushoverSubscribedAt = null,
                        PendingPushover = null,
                    },
                    _ => record with { PendingPushover = null },
                };
            },
            cancellationToken
        );
        if (written.IsFailure)
        {
            return written.Error;
        }

        if (outcome != PushoverReturnOutcome.Declined)
        {
            await AlertAudit.AppendAsync(
                auditLog,
                timeProvider,
                written.Value,
                outcome == PushoverReturnOutcome.Subscribed
                    ? AuditActions.AlertPushoverSubscribed
                    : AuditActions.AlertPushoverUnsubscribed,
                personId,
                cancellationToken
            );
        }

        return outcome;
    }

    [GeneratedRegex(UrlPattern, RegexOptions.CultureInvariant)]
    private static partial Regex SubscriptionAddress();
}
