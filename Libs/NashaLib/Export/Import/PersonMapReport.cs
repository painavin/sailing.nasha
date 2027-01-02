/*
 * Module Name
 *
 *      PersonMapReport.cs
 *
 * Reference
 *
 *      docs/architecture/export/sqlite-archive.md section 7.2
 *
 * Abstract
 *
 *      The people map as the import's dry run shows it: who was matched, who
 *      is not matched and why, as text lines for the console.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.Linq;
using NashaLib.People;

namespace NashaLib.Export;

public enum UnmatchedReason
{
    NoEmail,
    Ambiguous,
    NotSignedInYet,
}

public sealed record MappedPerson(
    string OldName,
    string OldShortId,
    string NewName,
    string NewShortId,
    string MatchedBy
);

public sealed record UnmatchedPerson(
    string Name,
    string ShortId,
    UnmatchedReason Reason
);

public sealed record PersonMapReport(
    PersonMapFile Map,
    IReadOnlyList<MappedPerson> Matched,
    IReadOnlyList<UnmatchedPerson> Unmatched,
    int AlreadyHere
)
{
    private const int ShortIdLength = 8;

    public const string SignInFirst =
        "People must sign in to the target first: whoever has not is listed as not signed in yet and their work stays on the old id.";

    public static PersonMapReport Create(
        PersonMapFile map,
        IReadOnlyList<PersonMapEntry> archivePeople,
        IReadOnlyList<PortalPerson> targetPeople
    )
    {
        ArgumentNullException.ThrowIfNull(map);
        ArgumentNullException.ThrowIfNull(archivePeople);
        ArgumentNullException.ThrowIfNull(targetPeople);

        HashSet<string> oldIds = PersonMapBuilder.OldIds(archivePeople);
        List<MappedPerson> matched = [];
        List<UnmatchedPerson> unmatched = [];
        foreach (PersonMapEntry entry in map.Entries)
        {
            if (entry.NewId is not null)
            {
                PortalPerson? target = targetPeople.FirstOrDefault(person =>
                    string.Equals(
                        person.ObjectId,
                        entry.NewId,
                        StringComparison.OrdinalIgnoreCase
                    )
                );
                matched.Add(
                    new MappedPerson(
                        entry.Name,
                        Short(entry.OldId),
                        target?.DisplayName ?? string.Empty,
                        Short(entry.NewId),
                        entry.MatchedBy
                    )
                );
                continue;
            }

            unmatched.Add(
                new UnmatchedPerson(
                    entry.Name,
                    Short(entry.OldId),
                    ReasonFor(entry, oldIds, targetPeople)
                )
            );
        }

        return new PersonMapReport(
            map,
            matched,
            unmatched,
            archivePeople.Count(person =>
                PersonMapBuilder.IsHere(person, targetPeople)
            )
        );
    }

    // The lines the dry run prints after the archive's own report.
    public IReadOnlyList<string> Lines()
    {
        List<string> lines =
        [
            $"People map: {Matched.Count} matched, {Unmatched.Count} not matched, {AlreadyHere} already here with the same id.",
            SignInFirst,
        ];
        lines.AddRange(
            Matched.Select(person =>
                $"  matched  {person.OldName} ({person.OldShortId}) -> {person.NewName} ({person.NewShortId}) by {person.MatchedBy}"
            )
        );
        lines.AddRange(
            Unmatched.Select(person =>
                $"  no match {person.Name} ({person.ShortId}): {Describe(person.Reason)}"
            )
        );
        return lines;
    }

    public static string Describe(UnmatchedReason reason) =>
        reason switch
        {
            UnmatchedReason.NoEmail => "no email in the archive",
            UnmatchedReason.Ambiguous =>
                "more than one person here has that email",
            _ => "not signed in yet",
        };

    private static UnmatchedReason ReasonFor(
        PersonMapEntry entry,
        HashSet<string> oldIds,
        IReadOnlyList<PortalPerson> targetPeople
    )
    {
        if (string.IsNullOrWhiteSpace(entry.Email))
        {
            return UnmatchedReason.NoEmail;
        }

        return PersonMapBuilder.Matches(entry, oldIds, targetPeople).Count > 1
            ? UnmatchedReason.Ambiguous
            : UnmatchedReason.NotSignedInYet;
    }

    private static string Short(string id) =>
        id[..Math.Min(ShortIdLength, id.Length)];
}
