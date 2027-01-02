/*
 * Module Name
 *
 *      PersonRecord.cs
 *
 * Reference
 *
 *      docs/architecture/people/people.md section 1
 *      docs/architecture/people/people.md section 3
 *      docs/architecture/notify/alarm-delivery.md section 6
 *
 * Abstract
 *
 *      What is stored for someone who has signed in (document
 *      `person:{objectId}`, people section 1), and the rule for when a sign-in
 *      is worth a write.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Serialization;
using NashaLib.Common;
using NashaLib.Settings;

namespace NashaLib.People;

// Id is the lower-case object id. Email is personal data (lower case) and is
// never in a response. DisabledAt mirrors a disabled Entra account, set by
// `users disable` and cleared by `users enable` or a sign-in.
public sealed record PersonRecord(
    string Id,
    string DisplayName,
    string? Email,
    IReadOnlyList<string> Roles,
    DateTimeOffset LastSeen,
    DateTimeOffset? DisabledAt = null
)
{
    // The alarm channels. Personal data, never in a response. A
    // sign-in write must keep them (they are not part of the sign-in).
    public string? PushoverKey { get; init; }

    public DateTimeOffset? PushoverSubscribedAt { get; init; }

    public string? AlertEmail { get; init; }

    // One subscribe or unsubscribe attempt at a time: only a hash of the random
    // value is stored.
    public PendingPushoverAttempt? PendingPushover { get; init; }

    // Records only the last sign-in's day, so an unchanged person costs one
    // write a day.
    [FixedLimit(
        FixedLimitArea.Time,
        "A person record is rewritten when the new sign-in is more than this later than the stored one"
    )]
    public static readonly TimeSpan RefreshAfter = TimeSpan.FromDays(1);

    public static PersonRecord From(PersonSignIn signIn, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(signIn);

        if (!IdentityKey.TryParse(signIn.ObjectId, out IdentityKey? id))
        {
            throw new ArgumentException(
                "A sign-in needs an object id.",
                nameof(signIn)
            );
        }

        return new PersonRecord(
            id.Value,
            signIn.DisplayName,
            PersonNames.NormalizeEmail(signIn.Email),
            [
                .. signIn
                    .Roles.Distinct(StringComparer.Ordinal)
                    .Order(StringComparer.Ordinal),
            ],
            now.ToUniversalTime()
        );
    }

    // A sign-in never clears DisabledAt (a stale session still signs in after
    // a disable); only `users enable` does. A lastSeen in the future (clock
    // moved back) isn't old, so it doesn't force a write.
    public bool NeedsWrite(PersonRecord signedIn) =>
        DisplayName != signedIn.DisplayName
        || Email != signedIn.Email
        || !Roles.SequenceEqual(signedIn.Roles)
        || signedIn.LastSeen - LastSeen > RefreshAfter;

    public PortalPerson ToPerson() =>
        new(Id, DisplayName, Roles, Email, DisabledAt);

    // A sign-in builds a fresh record from claims; the alarm channels and
    // DisabledAt are not in a sign-in, so the stored ones are carried over.
    public PersonRecord WithStoredFieldsOf(PersonRecord? stored) =>
        stored is null
            ? this
            : this with
            {
                PushoverKey = stored.PushoverKey,
                PushoverSubscribedAt = stored.PushoverSubscribedAt,
                AlertEmail = stored.AlertEmail,
                PendingPushover = stored.PendingPushover,
                DisabledAt = stored.DisabledAt,
            };

    // A disabled person is never alerted, whatever they still hold; only the four
    // app roles can be.
    [JsonIgnore]
    public bool CanBeAlerted =>
        DisabledAt is null
        && Roles.Any(role => RoleRules.TryParseSiteRoleName(role, out _));

    [JsonIgnore]
    public bool HasPushover => !string.IsNullOrEmpty(PushoverKey);
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum PendingPushoverKind
{
    Subscribe,
    Unsubscribe,
}

public sealed record PendingPushoverAttempt(
    string RandHash,
    DateTimeOffset ExpiresAt,
    PendingPushoverKind Kind
);
