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
 *      stays a former person and why, as text lines for the console.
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

public enum FormerPersonReason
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

public sealed record FormerPerson(
    string Name,
    string ShortId,
    FormerPersonReason Reason
);

public sealed record PersonMapReport(
    PersonMapFile Map,
    IReadOnlyList<MappedPerson> Matched,
    IReadOnlyList<FormerPerson> Former,
    int AlreadyHere
)
{
    private const int ShortIdLength = 8;

    public const string SignInFirst =
        "People must sign in to the target first: whoever has not is listed as not signed in yet and stays a former person.";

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
        List<FormerPerson> former = [];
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

            former.Add(
                new FormerPerson(
                    entry.Name,
                    Short(entry.OldId),
                    ReasonFor(entry, oldIds, targetPeople)
                )
            );
        }

        return new PersonMapReport(
            map,
            matched,
            former,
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
            $"People map: {Matched.Count} matched, {Former.Count} stay former people, {AlreadyHere} already here with the same id.",
            SignInFirst,
        ];
        lines.AddRange(
            Matched.Select(person =>
                $"  matched  {person.OldName} ({person.OldShortId}) -> {person.NewName} ({person.NewShortId}) by {person.MatchedBy}"
            )
        );
        lines.AddRange(
            Former.Select(person =>
                $"  former   {person.Name} ({person.ShortId}): {Describe(person.Reason)}"
            )
        );
        return lines;
    }

    public static string Describe(FormerPersonReason reason) =>
        reason switch
        {
            FormerPersonReason.NoEmail => "no email in the archive",
            FormerPersonReason.Ambiguous =>
                "more than one person here has that email",
            _ => "not signed in yet",
        };

    private static FormerPersonReason ReasonFor(
        PersonMapEntry entry,
        HashSet<string> oldIds,
        IReadOnlyList<PortalPerson> targetPeople
    )
    {
        if (string.IsNullOrWhiteSpace(entry.Email))
        {
            return FormerPersonReason.NoEmail;
        }

        return PersonMapBuilder.Matches(entry, oldIds, targetPeople).Count > 1
            ? FormerPersonReason.Ambiguous
            : FormerPersonReason.NotSignedInYet;
    }

    private static string Short(string id) =>
        id[..Math.Min(ShortIdLength, id.Length)];
}
