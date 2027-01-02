/*
 * Module Name
 *
 *      PeopleListings.cs
 *
 * Reference
 *
 *      docs/architecture/common/security.md section 1
 *
 * Abstract
 *
 *      The settings page's "Who has which role" list as a query: counts for
 *      every role plus a page of names for one role or for all, filtered by a
 *      name search. Names only, so the answer never carries an email, an object
 *      id or a sign-in time. Pure: no I/O.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using NashaLib.Common;
using NashaLib.Settings;

namespace NashaLib.People;

// Roles holds every app role the person has, so a Crew and Lookout person is
// listed once, under Lookout (the higher), and reads "also crew".
public sealed record PersonRow(string Name, IReadOnlyList<string> Roles);

// Included is false for a group whose rows were left out on purpose (Guests,
// until asked for); Next is null on the last page.
public sealed record PeopleGroupPage(
    string Role,
    int Total,
    int Matching,
    bool Included,
    IReadOnlyList<PersonRow> People,
    string? Next
);

public sealed record PeopleList(
    int Total,
    int Matching,
    IReadOnlyList<PeopleGroupPage> Groups
);

// Search and After are as the caller sent them; the listing validates them.
public sealed record PeopleQuery
{
    public Role? Role { get; init; }

    public string? Search { get; init; }

    public int Take { get; init; } = PeopleListings.DefaultTake;

    public string? After { get; init; }
}

public static class PeopleListings
{
    public const int DefaultTake = 10;

    [FixedLimit(
        FixedLimitArea.Requests,
        "Most people one people list call returns",
        "people"
    )]
    public const int MaxTake = 50;

    public const int MaxSearchLength = 50;

    // The cursor holds a name and a hash, so a longer one is not ours.
    private const int MaxCursorLength = 400;

    // The groups in the order the page shows them; a person sits in the first
    // one they hold.
    private static readonly Role[] _groups =
    [
        Role.Owner,
        Role.Editor,
        Role.Lookout,
        Role.Crew,
        Role.Guest,
    ];

    private const char CursorSeparator = '\u001F';

    public static IReadOnlyList<Role> Groups => _groups;

    // The URL's name for a group; null for anything that is not one (Public and
    // unknown names too).
    public static bool TryParseGroup(string? text, out Role role)
    {
        role = Role.Public;
        if (text == RoleRules.GuestName)
        {
            role = Role.Guest;
            return true;
        }

        return RoleRules.TryParseSiteRoleName(text, out role);
    }

    public static string GroupName(Role group) =>
        group == Role.Guest
            ? RoleRules.GuestName
            : RoleRules.ToSiteRoleName(group);

    // Lower case with accents removed, so "jose" finds "José" and sorting
    // ignores case.
    public static string Fold(string text)
    {
        ArgumentNullException.ThrowIfNull(text);

        StringBuilder builder = new(text.Length);
        foreach (char character in text.Normalize(NormalizationForm.FormD))
        {
            if (
                CharUnicodeInfo.GetUnicodeCategory(character)
                != UnicodeCategory.NonSpacingMark
            )
            {
                builder.Append(char.ToLowerInvariant(character));
            }
        }

        return builder.ToString().Normalize(NormalizationForm.FormC);
    }

    public static Result<PeopleList> Build(
        IEnumerable<PortalPerson> directory,
        PeopleQuery query
    )
    {
        ArgumentNullException.ThrowIfNull(directory);
        ArgumentNullException.ThrowIfNull(query);

        if (query.Take is < 1 or > MaxTake)
        {
            return Error.Validation(
                "take",
                $"take must be from 1 to {MaxTake}."
            );
        }

        string search = query.Search?.Trim() ?? string.Empty;
        if (search.Length > MaxSearchLength)
        {
            return Error.Validation(
                "q",
                $"The search can be at most {MaxSearchLength} characters."
            );
        }

        if (query.Role is { } asked && !_groups.Contains(asked))
        {
            return Error.Validation(
                "role",
                "role must be owner, editor, crew, lookout or guest."
            );
        }

        if (query.After is not null && query.Role is null)
        {
            return Error.Validation(
                "after",
                "after needs a role: a page marker belongs to one group."
            );
        }

        Key? after = null;
        if (query.After is not null)
        {
            after = DecodeCursor(query.After);
            if (after is null)
            {
                return Error.Validation(
                    "after",
                    "That page marker isn't valid."
                );
            }
        }

        string folded = Fold(search);
        List<Entry> entries = directory
            .Where(person => person.DisabledAt is null)
            .Select(person => Entry.From(person))
            .ToList();
        List<PeopleGroupPage> pages = new(_groups.Length);
        foreach (Role group in _groups)
        {
            if (query.Role is { } only && only != group)
            {
                continue;
            }

            List<Entry> inGroup = entries
                .Where(entry => entry.Group == group)
                .ToList();
            List<Entry> matching =
                folded.Length == 0
                    ? inGroup
                    : inGroup
                        .Where(entry =>
                            entry.Key.SortName.Contains(
                                folded,
                                StringComparison.Ordinal
                            )
                        )
                        .ToList();
            // Guests are many and rarely wanted: their rows come only when
            // asked for, or when a search is looking for someone.
            bool included =
                query.Role is not null
                || group != Role.Guest
                || folded.Length > 0;
            pages.Add(
                included
                    ? Page(group, inGroup.Count, matching, query.Take, after)
                    : new PeopleGroupPage(
                        GroupName(group),
                        inGroup.Count,
                        matching.Count,
                        false,
                        [],
                        null
                    )
            );
        }

        int matchingTotal =
            folded.Length == 0
                ? entries.Count
                : entries.Count(entry =>
                    entry.Key.SortName.Contains(
                        folded,
                        StringComparison.Ordinal
                    )
                );
        return new PeopleList(entries.Count, matchingTotal, pages);
    }

    private static PeopleGroupPage Page(
        Role group,
        int total,
        List<Entry> matching,
        int take,
        Key? after
    )
    {
        // Past the cursor on the sort key, not an offset, so a person who signs
        // in meanwhile can't repeat or hide a row.
        List<Entry> rest = matching
            .Where(entry =>
                after is null || entry.Key.CompareTo(after.Value) > 0
            )
            .OrderBy(entry => entry.Key)
            .Take(take + 1)
            .ToList();
        bool more = rest.Count > take;
        List<Entry> page = rest.Take(take).ToList();
        return new PeopleGroupPage(
            GroupName(group),
            total,
            matching.Count,
            true,
            [.. page.Select(entry => entry.Row)],
            more ? EncodeCursor(page[^1].Key) : null
        );
    }

    private static string EncodeCursor(Key key) =>
        Convert
            .ToBase64String(
                Encoding.UTF8.GetBytes(
                    key.SortName + CursorSeparator + key.IdHash
                )
            )
            .Replace('+', '-')
            .Replace('/', '_')
            .TrimEnd('=');

    private static Key? DecodeCursor(string cursor)
    {
        if (cursor.Length is 0 or > MaxCursorLength)
        {
            return null;
        }

        try
        {
            string padded = cursor.Replace('-', '+').Replace('_', '/');
            padded = padded.PadRight(
                padded.Length + ((4 - (padded.Length % 4)) % 4),
                '='
            );
            string text = new UTF8Encoding(false, true).GetString(
                Convert.FromBase64String(padded)
            );
            int at = text.LastIndexOf(CursorSeparator);
            return at < 0 ? null : new Key(text[..at], text[(at + 1)..]);
        }
        catch (FormatException)
        {
            return null;
        }
        catch (ArgumentException)
        {
            return null;
        }
    }

    // The sort key within a group: the folded name, then a one-way hash of the
    // id (so the id itself never leaves the server).
    private readonly record struct Key(string SortName, string IdHash)
        : IComparable<Key>
    {
        public int CompareTo(Key other)
        {
            int byName = string.CompareOrdinal(SortName, other.SortName);
            return byName != 0
                ? byName
                : string.CompareOrdinal(IdHash, other.IdHash);
        }
    }

    private sealed record Entry(Role Group, Key Key, PersonRow Row)
    {
        public static Entry From(PortalPerson person)
        {
            List<Role> roles = person
                .Roles.Select(name =>
                    RoleRules.TryParseSiteRoleName(name, out Role role)
                        ? role
                        : (Role?)null
                )
                .OfType<Role>()
                .Distinct()
                .ToList();
            Role group = _groups.FirstOrDefault(
                candidate =>
                    candidate != Role.Guest && roles.Contains(candidate),
                Role.Guest
            );
            string hash = Convert.ToHexString(
                SHA256.HashData(Encoding.UTF8.GetBytes(person.ObjectId)),
                0,
                8
            );
            List<string> names = _groups
                .Where(roles.Contains)
                .Select(GroupName)
                .ToList();
            return new Entry(
                group,
                new Key(Fold(person.DisplayName), hash),
                new PersonRow(person.DisplayName, names)
            );
        }
    }
}
