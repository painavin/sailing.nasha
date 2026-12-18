/*
 * Module Name
 *
 *      PersonNames.cs
 *
 * Reference
 *
 *      docs/architecture/people/people.md section 1
 *      docs/architecture/people/people.md section 3
 *
 * Abstract
 *
 *      The display name and email recorded for a sign-in: the sign-in's name
 *      claim, else the part of the email before the "@", else the role's name.
 *      Nothing here is a person's real name by default.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.Linq;
using NashaLib.Common;

namespace NashaLib.People;

public static class PersonNames
{
    public const int MaxNameLength = 100;

    // RFC 5321's limit for a whole address.
    public const int MaxEmailLength = 254;

    // For someone with a name of nothing and no role.
    public const string Unnamed = "Unnamed member";

    // What `logbook retire-person --erase` leaves as the name.
    public const string ErasedName = "Former crew member";

    // Entra's placeholder when it has no name.
    private const string UnknownName = "unknown";

    public static string Derive(
        string? nameClaim,
        string? email,
        IReadOnlySet<Role> roles
    )
    {
        ArgumentNullException.ThrowIfNull(roles);

        // A name claim that is an address is not a name: use its local part, as
        // for a missing claim.
        string? claim = Clean(nameClaim);
        if (
            claim is not null
            && !claim.Equals(UnknownName, StringComparison.OrdinalIgnoreCase)
        )
        {
            return claim.Contains('@')
                ? LocalPart(claim) ?? FromRole(roles)
                : claim;
        }

        return LocalPart(email) ?? FromRole(roles);
    }

    // Trimmed and lower case; null for anything that isn't shaped like an
    // address, so odd input is never stored.
    public static string? NormalizeEmail(string? email)
    {
        string? text = email?.Trim();
        if (
            string.IsNullOrEmpty(text)
            || text.Length > MaxEmailLength
            || text.Any(character =>
                char.IsControl(character) || char.IsWhiteSpace(character)
            )
        )
        {
            return null;
        }

        int at = text.IndexOf('@', StringComparison.Ordinal);
        return at > 0 && at < text.Length - 1 && at == text.LastIndexOf('@')
            ? text.ToLowerInvariant()
            : null;
    }

    // The part before the "@" of a well-formed address; the address itself is
    // never the name.
    private static string? LocalPart(string? email)
    {
        string? normalized = NormalizeEmail(email);
        return normalized is null
            ? null
            : Clean(
                normalized[..normalized.IndexOf('@', StringComparison.Ordinal)]
            );
    }

    // The highest role's name ("Owner"), so a name is never hard-coded and
    // never blank.
    private static string FromRole(IReadOnlySet<Role> roles)
    {
        List<Role> known = roles.Where(role => role != Role.Public).ToList();
        return known.Count == 0 ? Unnamed : known.Max().ToString();
    }

    private static string? Clean(string? text)
    {
        string cleaned = new string(
            (text ?? string.Empty)
                .Where(character => !char.IsControl(character))
                .ToArray()
        ).Trim();
        if (cleaned.Length > MaxNameLength)
        {
            cleaned = cleaned[..MaxNameLength].TrimEnd();
        }

        return cleaned.Length == 0 ? null : cleaned;
    }
}
