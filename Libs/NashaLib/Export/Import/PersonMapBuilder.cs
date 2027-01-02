/*
 * Module Name
 *
 *      PersonMapBuilder.cs
 *
 * Reference
 *
 *      docs/architecture/export/sqlite-archive.md section 7.2
 *
 * Abstract
 *
 *      Builds the people map from the target's directory: former people matched by stored email, only an unambiguous single match used.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NashaLib.People;

namespace NashaLib.Export;

public static class PersonMapBuilder
{
    // The map and its report for the people who have signed in to the
    // target; the import and "import people-map" both call this.
    public static async Task<PersonMapReport> BuildAsync(
        string archiveVesselId,
        IReadOnlyList<PersonMapEntry> archivePeople,
        IPeopleDirectory directory,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(directory);

        IReadOnlyList<PortalPerson> target = await directory.ListAsync(
            cancellationToken
        );
        return PersonMapReport.Create(
            Build(archiveVesselId, archivePeople, target),
            archivePeople,
            target
        );
    }

    public static PersonMapFile Build(
        string archiveVesselId,
        IReadOnlyList<PersonMapEntry> archivePeople,
        IReadOnlyList<PortalPerson> targetPeople
    )
    {
        ArgumentNullException.ThrowIfNull(archivePeople);
        ArgumentNullException.ThrowIfNull(targetPeople);

        HashSet<string> oldIds = OldIds(archivePeople);
        List<PersonMapEntry> entries = [];
        foreach (
            PersonMapEntry person in archivePeople.OrderBy(
                person => person.OldId,
                StringComparer.Ordinal
            )
        )
        {
            List<PortalPerson> matches = Matches(person, oldIds, targetPeople);

            // The same id here is the same person, unless someone else here
            // has their email: an earlier import wrote the old record, and
            // the person has signed in with a new id since.
            if (IsHere(person, targetPeople) && matches.Count == 0)
            {
                continue;
            }

            entries.Add(
                matches.Count == 1
                    ? person with
                    {
                        NewId = matches[0].ObjectId,
                        MatchedBy = PersonMapFormat.MatchedByEmail,
                    }
                    : person with
                    {
                        NewId = null,
                        MatchedBy = PersonMapFormat.NotMatched,
                    }
            );
        }

        return new PersonMapFile(
            PersonMapFormat.Format,
            PersonMapFormat.Version,
            archiveVesselId,
            entries
        );
    }

    internal static HashSet<string> OldIds(
        IReadOnlyList<PersonMapEntry> archivePeople
    ) =>
        new(
            archivePeople.Select(person => person.OldId),
            StringComparer.OrdinalIgnoreCase
        );

    internal static bool IsHere(
        PersonMapEntry person,
        IReadOnlyList<PortalPerson> targetPeople
    ) =>
        targetPeople.Any(target =>
            string.Equals(
                target.ObjectId,
                person.OldId,
                StringComparison.OrdinalIgnoreCase
            )
        );

    // Exactly one current person with the email, and not one of the
    // archive's own former people, is a match.
    internal static List<PortalPerson> Matches(
        PersonMapEntry person,
        HashSet<string> oldIds,
        IReadOnlyList<PortalPerson> targetPeople
    ) =>
        string.IsNullOrWhiteSpace(person.Email)
            ? []
            :
            [
                .. targetPeople.Where(target =>
                    target.LeftAt is null
                    && !oldIds.Contains(target.ObjectId)
                    && SameEmail(target.Email, person.Email)
                ),
            ];

    internal static bool SameEmail(string? left, string? right) =>
        string.Equals(
            left?.Trim(),
            right?.Trim(),
            StringComparison.OrdinalIgnoreCase
        );
}
