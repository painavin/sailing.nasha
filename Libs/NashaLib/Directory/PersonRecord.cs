/*
 * Module Name
 *
 *      PersonRecord.cs
 *
 * Abstract
 *
 *      What is stored for someone who has signed in (document `person:{objectId}`, decision #43), and the rule
 *      for when a sign-in is worth a write.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.Linq;

using NashaLib.Domain;

namespace NashaLib.Directory;

// Id is the lower-case object id. Email is personal data (lower case); only the Owner's responses carry it.
public sealed record PersonRecord(string Id, string DisplayName, string? Email, IReadOnlyList<string> Roles, DateTimeOffset LastSeen)
{
    // Records only the last sign-in's day, so an unchanged person costs one write a day.
    public static readonly TimeSpan RefreshAfter = TimeSpan.FromDays(1);

    public static PersonRecord From(PersonSignIn signIn, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(signIn);

        if (!IdentityKey.TryParse(signIn.ObjectId, out var id))
        {
            throw new ArgumentException("A sign-in needs an object id.", nameof(signIn));
        }

        return new PersonRecord(
            id.Value,
            signIn.DisplayName,
            PersonNames.NormalizeEmail(signIn.Email),
            [.. signIn.Roles.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)],
            now.ToUniversalTime());
    }

    // A lastSeen in the future (clock moved back) isn't old, so it doesn't force a write.
    public bool NeedsWrite(PersonRecord signedIn) =>
        DisplayName != signedIn.DisplayName
        || Email != signedIn.Email
        || !Roles.SequenceEqual(signedIn.Roles)
        || signedIn.LastSeen - LastSeen > RefreshAfter;

    public PortalPerson ToPerson() => new(Id, DisplayName, Roles, Email);
}
