/*
 * Module Name
 *
 *      LogbookPeople.cs
 *
 * Reference
 *
 *      docs/architecture/people/people.md section 1
 *      docs/architecture/common/security.md section 1
 *      docs/architecture/people/people.md section 3
 *
 * Abstract
 *
 *      Who can be assigned tasks and how people are named in the logbook: read
 *      from the people list once per request, keyed by an opaque person key so
 *      object ids never leave the server.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Buffers.Text;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using NashaLib.Common;
using NashaLib.People;

namespace NashaLib.Logbook;

public static class PersonKeys
{
    // Versioned, so a later change of derivation can't collide with keys
    // already in sites' caches.
    private const string Prefix = "svnasha.person-key.v1:";

    private const int KeyBytes = 12;

    // SHA-256 is one-way, so the key can't be turned back into the object id;
    // there is no secret to keep.
    public static string For(IdentityKey objectId)
    {
        ArgumentNullException.ThrowIfNull(objectId);

        byte[] hash = SHA256.HashData(
            Encoding.UTF8.GetBytes(Prefix + objectId.Value)
        );
        return Base64Url.EncodeToString(hash.AsSpan(0, KeyBytes));
    }
}

// Someone tasks can be assigned to, as the site sees them.
public sealed record LogbookAssignable(string Key, string Name);

public sealed class LogbookPeople
{
    // Shown for a task assignee the directory no longer lists.
    public const string FormerMember = "Former member";

    // For a directory entry with no display name.
    public const string UnnamedMember = "Unnamed member";

    private readonly Dictionary<string, string> _nameByObjectId;

    private readonly Dictionary<string, IdentityKey> _assignableByKey;

    private readonly HashSet<string> _formerObjectIds;

    private readonly HashSet<string> _formerKeys;

    private LogbookPeople(
        Dictionary<string, string> nameByObjectId,
        Dictionary<string, IdentityKey> assignableByKey,
        HashSet<string> formerObjectIds,
        IReadOnlyList<LogbookAssignable> assignable
    )
    {
        _nameByObjectId = nameByObjectId;
        _assignableByKey = assignableByKey;
        _formerObjectIds = formerObjectIds;
        _formerKeys =
        [
            .. formerObjectIds.Select(objectId =>
                PersonKeys.For(
                    IdentityKey.TryParse(objectId, out IdentityKey? id)
                        ? id
                        : throw new InvalidOperationException(
                            "A stored object id no longer parses."
                        )
                )
            ),
        ];
        Assignable = assignable;
    }

    // Sorted by name; what the settings response and the "Tasks for" switch
    // list.
    public IReadOnlyList<LogbookAssignable> Assignable { get; }

    // A person whose object id doesn't parse is left out: that isn't an Entra
    // object id. The first of a repeated id wins.
    public static LogbookPeople From(
        IReadOnlyList<PortalPerson> people,
        LogbookOptions options
    )
    {
        ArgumentNullException.ThrowIfNull(people);
        ArgumentNullException.ThrowIfNull(options);

        HashSet<string> assignableRoles =
            options.EffectiveAssignableRoles.ToHashSet(StringComparer.Ordinal);
        Dictionary<string, string> names = new(StringComparer.Ordinal);
        Dictionary<string, IdentityKey> assignableByKey = new(
            StringComparer.Ordinal
        );
        HashSet<string> former = new(StringComparer.Ordinal);
        List<LogbookAssignable> assignable = new();
        foreach (PortalPerson? person in people)
        {
            if (
                person is null
                || !IdentityKey.TryParse(person.ObjectId, out IdentityKey? id)
                || names.ContainsKey(id.Value)
            )
            {
                continue;
            }

            string name = string.IsNullOrWhiteSpace(person.DisplayName)
                ? UnnamedMember
                : person.DisplayName;
            names[id.Value] = name;

            // A former person keeps their name on their history but is never
            // offered for new work.
            if (person.LeftAt is not null)
            {
                former.Add(id.Value);
                continue;
            }

            if ((person.Roles ?? []).Any(assignableRoles.Contains))
            {
                string key = PersonKeys.For(id);
                assignableByKey[key] = id;
                assignable.Add(new LogbookAssignable(key, name));
            }
        }

        List<LogbookAssignable> sorted = assignable
            .OrderBy(
                person => person.Name,
                StringComparer.CurrentCultureIgnoreCase
            )
            .ThenBy(person => person.Key, StringComparer.Ordinal)
            .ToList();
        return new LogbookPeople(names, assignableByKey, former, sorted);
    }

    // A request's key back to the object id it stands for, only for someone who
    // may be assigned now.
    public bool IsFormerKey(string? key) =>
        key is not null && _formerKeys.Contains(key);

    public IdentityKey? AssignableObjectId(string? key) =>
        key is not null ? _assignableByKey.GetValueOrDefault(key) : null;

    // True for someone retired from the people list; false for anyone else,
    // listed or not.
    public bool IsFormer(string? objectId) =>
        IdentityKey.TryParse(objectId, out IdentityKey? id)
        && _formerObjectIds.Contains(id.Value);

    // Anyone the directory lists, assignable or not; null once they're gone
    // from it.
    public string? NameOf(string? objectId) =>
        IdentityKey.TryParse(objectId, out IdentityKey? id)
            ? _nameByObjectId.GetValueOrDefault(id.Value)
            : null;
}
