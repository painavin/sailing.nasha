/*
 * Module Name
 *
 *      AlertPeopleAdmin.cs
 *
 * Reference
 *
 *      docs/architecture/notify/alarm-delivery.md section 6
 *      docs/architecture/common/security.md section 1
 *
 * Abstract
 *
 *      What the Owner does about who is alerted: the card's list, a person's
 *      alert email, removing a subscriber, checking every stored key, and the
 *      write-only Pushover application token. The key, the token and an
 *      unmasked email never leave here.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using NashaLib.Common;
using NashaLib.People;
using NashaLib.Settings;

namespace NashaLib.Notify;

public sealed record AlertPushoverView(bool Subscribed, DateTimeOffset? Since);

// Email is the masked form (s•••@example.com) or null; Position is 1-based and
// only for someone on the list.
public sealed record AlertPersonView(
    string PersonId,
    string Name,
    IReadOnlyList<string> Roles,
    AlertPushoverView Pushover,
    string? Email,
    bool OnList,
    int? Position,
    bool Eligible
);

public sealed record AlertPeopleResponse(IReadOnlyList<AlertPersonView> People);

// Status is ok, cleared or error; Detail is Pushover's own text for an error,
// never a key.
public sealed record SubscriberCheck(
    string PersonId,
    string Name,
    string Status,
    string? Detail
);

public sealed record SubscriberChecksResponse(
    IReadOnlyList<SubscriberCheck> People
);

public sealed record PushoverTokenStatus(bool Set, DateTimeOffset? UpdatedAt);

public sealed partial class AlertPeopleAdmin(
    IPeopleAlertStore people,
    ISettingsReader settings,
    ISettingsStore settingsStore,
    ISecretStore secrets,
    IPushoverClient pushover,
    IAlertRecipients recipients,
    IAuditLog auditLog,
    TimeProvider timeProvider
)
{
    // The small non-secret record beside the settings: when the token was last
    // replaced, and by whom.
    public const string TokenDocumentId = "alerts:pushover-token";

    public const int MaxEmailLength = 254;

    public const string KeyClearedMessage =
        "Their stored Pushover key is removed, so alarms no longer ring their phone. This does not unsubscribe them at Pushover; they can do that themselves.";

    public async Task<Result<AlertPeopleResponse>> ListAsync(
        CancellationToken cancellationToken
    )
    {
        SettingsSnapshot snapshot = await settings.GetAsync(cancellationToken);
        IReadOnlyList<string> listed = AlertRecipients.ListedIds(snapshot);
        IReadOnlyList<PersonRecord> records = await people.ListRecordsAsync(
            cancellationToken
        );

        List<AlertPersonView> views = [];
        foreach (PersonRecord record in records)
        {
            int index = listed.ToList().IndexOf(record.Id);
            bool onList = index >= 0;
            bool hasChannel =
                record.HasPushover || !string.IsNullOrEmpty(record.AlertEmail);
            if (onList || (record.CanBeAlerted && hasChannel))
            {
                views.Add(
                    new AlertPersonView(
                        record.Id,
                        record.DisplayName,
                        record.Roles,
                        new AlertPushoverView(
                            record.HasPushover,
                            record.HasPushover
                                ? record.PushoverSubscribedAt
                                : null
                        ),
                        string.IsNullOrEmpty(record.AlertEmail)
                            ? null
                            : MaskEmail(record.AlertEmail),
                        onList,
                        onList ? index + 1 : null,
                        record.CanBeAlerted
                    )
                );
            }
        }

        // The list in its order first, then everyone else by name.
        return new AlertPeopleResponse([
            .. views
                .OrderBy(view => view.Position ?? int.MaxValue)
                .ThenBy(
                    view => view.Name,
                    StringComparer.CurrentCultureIgnoreCase
                ),
        ]);
    }

    // s•••@example.com: enough for the Owner to tell addresses apart, not
    // enough to write to.
    public static string MaskEmail(string email)
    {
        ArgumentNullException.ThrowIfNull(email);

        int at = email.LastIndexOf('@');
        return at <= 0 ? "•••" : email[0] + "•••" + email[at..];
    }

    public async Task<Result<AlertPersonView>> SetEmailAsync(
        string actorId,
        string personId,
        string? email,
        CancellationToken cancellationToken
    )
    {
        string normalised = email?.Trim().ToLowerInvariant() ?? string.Empty;
        if (
            normalised.Length == 0
            || normalised.Length > MaxEmailLength
            || !EmailShape().IsMatch(normalised)
            || normalised.Any(char.IsControl)
        )
        {
            return Error.Validation(
                "email",
                "Enter an email address like name@example.com."
            );
        }

        return await ChangeAsync(
            actorId,
            personId,
            record =>
                record.CanBeAlerted
                    ? record with
                    {
                        AlertEmail = normalised,
                    }
                    : Error.Validation("That person cannot be alerted."),
            AuditActions.AlertEmailSet,
            cancellationToken
        );
    }

    public Task<Result<AlertPersonView>> ClearEmailAsync(
        string actorId,
        string personId,
        CancellationToken cancellationToken
    ) =>
        ChangeAsync(
            actorId,
            personId,
            record => record with { AlertEmail = null },
            AuditActions.AlertEmailCleared,
            cancellationToken
        );

    // Clears the stored key only: Pushover keeps the subscription until the
    // person leaves it themselves.
    public Task<Result<AlertPersonView>> RemoveSubscriberAsync(
        string actorId,
        string personId,
        CancellationToken cancellationToken
    ) =>
        ChangeAsync(
            actorId,
            personId,
            record =>
                record with
                {
                    PushoverKey = null,
                    PushoverSubscribedAt = null,
                    PendingPushover = null,
                },
            AuditActions.AlertPushoverKeyCleared,
            cancellationToken
        );

    public async Task<Result<SubscriberChecksResponse>> CheckSubscribersAsync(
        CancellationToken cancellationToken
    )
    {
        IReadOnlyList<PersonRecord> records = await people.ListRecordsAsync(
            cancellationToken
        );
        List<SubscriberCheck> results = [];
        foreach (
            PersonRecord record in records
                .Where(person => person.HasPushover)
                .OrderBy(
                    person => person.DisplayName,
                    StringComparer.CurrentCultureIgnoreCase
                )
        )
        {
            string key = record.PushoverKey!;
            Result<PushoverUserCheck> checkedKey = await pushover.ValidateAsync(
                key,
                cancellationToken
            );
            if (checkedKey.IsFailure)
            {
                // Pushover's text, with the key taken out in case it was
                // repeated.
                results.Add(
                    new SubscriberCheck(
                        record.Id,
                        record.DisplayName,
                        "error",
                        checkedKey.Error.Message.Replace(
                            key,
                            "…",
                            StringComparison.Ordinal
                        )
                    )
                );
            }
            else if (checkedKey.Value.Valid)
            {
                results.Add(
                    new SubscriberCheck(
                        record.Id,
                        record.DisplayName,
                        "ok",
                        null
                    )
                );
            }
            else
            {
                Result cleared = await recipients.ClearPushoverKeyAsync(
                    record.Id,
                    "Pushover says the key no longer works",
                    cancellationToken
                );
                results.Add(
                    cleared.IsSuccess
                        ? new SubscriberCheck(
                            record.Id,
                            record.DisplayName,
                            "cleared",
                            "Pushover no longer accepts their subscription, so it was removed."
                        )
                        : new SubscriberCheck(
                            record.Id,
                            record.DisplayName,
                            "error",
                            cleared.Error.Message
                        )
                );
            }
        }

        return new SubscriberChecksResponse(results);
    }

    public async Task<Result<PushoverTokenStatus>> GetTokenAsync(
        CancellationToken cancellationToken
    )
    {
        Result<string?> secret = await secrets.GetAsync(
            SecretNames.PushoverToken,
            cancellationToken
        );
        if (secret.IsFailure)
        {
            return secret.Error;
        }

        Result<JsonObject?> meta = await settingsStore.ReadAsync(
            Vessels.Nasha,
            TokenDocumentId,
            cancellationToken
        );
        if (meta.IsFailure)
        {
            return meta.Error;
        }

        DateTimeOffset? updated =
            meta.Value?["updatedAt"] is JsonValue at
            && at.TryGetValue(out long milliseconds)
            && StoredInstant.TryFromMilliseconds(
                milliseconds,
                out DateTimeOffset instant
            )
                ? instant
                : null;
        return new PushoverTokenStatus(
            !string.IsNullOrEmpty(secret.Value),
            string.IsNullOrEmpty(secret.Value) ? null : updated
        );
    }

    public async Task<Result<PushoverTokenStatus>> SetTokenAsync(
        string actorId,
        string? token,
        CancellationToken cancellationToken
    )
    {
        if (token is null || !PushoverAttempts.IsKeyShape(token))
        {
            return Error.Validation(
                "token",
                "That is not a Pushover application token: it is 30 letters and digits."
            );
        }

        // An unchecked token is never saved: a wrong one would make every alarm
        // fail. The answers carry no token text.
        Result<PushoverAppLimits> checkedToken = await pushover.CheckTokenAsync(
            token,
            cancellationToken
        );
        if (checkedToken.IsFailure)
        {
            return PushoverErrors.KindOf(checkedToken.Error) switch
            {
                PushoverFailureKind.InvalidToken => Error.Validation(
                    "token",
                    "Pushover says that application token is not valid. Nothing was changed."
                ),
                PushoverFailureKind.Rejected
                or PushoverFailureKind.LimitReached => Error.Conflict(
                    "Pushover would not confirm that application token, so it was not saved. Nothing was changed."
                ),
                _ => Error.Conflict(
                    "Pushover could not be reached to check the token, so it was not saved. Nothing was changed. Try again in a moment."
                ),
            };
        }

        DateTimeOffset now = timeProvider.GetUtcNow();
        PersonRecord? actor = await people.GetAsync(actorId, cancellationToken);
        string by = actor?.DisplayName ?? "Owner";

        // security section 1, audit first: the name of who is changing it,
        // never the token. If this cannot be written the secret stays as it
        // was.
        await auditLog.AppendAsync(
            new AuditEntry(
                now,
                actorId,
                Vessels.Nasha,
                AuditActions.AlertPushoverTokenChanged,
                "setting",
                "alerts:pushover-token",
                [$"name: {by}"]
            ),
            cancellationToken
        );

        Result stored = await secrets.SetAsync(
            SecretNames.PushoverToken,
            token,
            cancellationToken
        );
        if (stored.IsFailure)
        {
            await AuditIncompleteAsync(
                actorId,
                by,
                "the secret was not saved",
                now
            );
            return stored.Error;
        }

        Result written = await settingsStore.UpdateAsync(
            Vessels.Nasha,
            TokenDocumentId,
            body =>
            {
                body["updatedAt"] = StoredInstant.ToEpochMilliseconds(now);
                body["by"] = by;
                return Result.Success();
            },
            cancellationToken
        );
        if (written.IsFailure)
        {
            await AuditIncompleteAsync(
                actorId,
                by,
                "the secret was saved but its date was not",
                now
            );
            return Error.Conflict(
                $"The new token was saved, but the record of when and by whom could not be written ({written.Error.Message}). Save the token again to settle it."
            );
        }

        return new PushoverTokenStatus(true, now);
    }

    // Written with no cancellation, so the second entry is not lost because the
    // caller gave up.
    private async Task AuditIncompleteAsync(
        string actorId,
        string by,
        string what,
        DateTimeOffset at
    ) =>
        await auditLog.AppendAsync(
            new AuditEntry(
                at,
                actorId,
                Vessels.Nasha,
                AuditActions.AlertPushoverTokenChangeFailed,
                "setting",
                "alerts:pushover-token",
                [$"name: {by}", $"did not complete: {what}"]
            ),
            CancellationToken.None
        );

    private async Task<Result<AlertPersonView>> ChangeAsync(
        string actorId,
        string personId,
        Func<PersonRecord, Result<PersonRecord>> change,
        string action,
        CancellationToken cancellationToken
    )
    {
        Result<PersonRecord> changed = await people.UpdateAsync(
            personId,
            change,
            cancellationToken
        );
        if (changed.IsFailure)
        {
            return changed.Error;
        }

        await AlertAudit.AppendAsync(
            auditLog,
            timeProvider,
            changed.Value,
            action,
            actorId,
            cancellationToken
        );
        Result<AlertPeopleResponse> all = await ListAsync(cancellationToken);
        AlertPersonView? view = all.IsSuccess
            ? all.Value.People.FirstOrDefault(person =>
                person.PersonId == personId
            )
            : null;
        return view
            ?? new AlertPersonView(
                changed.Value.Id,
                changed.Value.DisplayName,
                changed.Value.Roles,
                new AlertPushoverView(
                    changed.Value.HasPushover,
                    changed.Value.PushoverSubscribedAt
                ),
                string.IsNullOrEmpty(changed.Value.AlertEmail)
                    ? null
                    : MaskEmail(changed.Value.AlertEmail),
                false,
                null,
                changed.Value.CanBeAlerted
            );
    }

    [GeneratedRegex(
        @"^[^@\s]+@[^@\s]+\.[^@\s]+\z",
        RegexOptions.CultureInvariant
    )]
    private static partial Regex EmailShape();
}
