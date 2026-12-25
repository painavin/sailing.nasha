/*
 * Module Name
 *
 *      PersonMapBuilder.cs
 *
 * Reference
 *
 *      docs/architecture/export/export-and-backups.md section 5.1
 *
 * Abstract
 *
 *      Matches the former people in an archive to the people who signed in to the target, by stored email.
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

public static class PersonMapBuilder
{
    public static PersonMapFile Build(
        string archiveVesselId,
        IReadOnlyList<PersonMapEntry> archivePeople,
        IReadOnlyList<PortalPerson> targetPeople
    )
    {
        ArgumentNullException.ThrowIfNull(archivePeople);
        ArgumentNullException.ThrowIfNull(targetPeople);

        HashSet<string> oldIds = new(
            archivePeople.Select(person => person.OldId),
            StringComparer.OrdinalIgnoreCase
        );
        List<PersonMapEntry> entries = [];
        foreach (
            PersonMapEntry person in archivePeople.OrderBy(
                person => person.OldId,
                StringComparer.Ordinal
            )
        )
        {
            // A person who already has this id here is the same person.
            if (
                targetPeople.Any(target =>
                    string.Equals(
                        target.ObjectId,
                        person.OldId,
                        StringComparison.OrdinalIgnoreCase
                    )
                )
            )
            {
                continue;
            }

            // Exactly one current person with the email, and not one of the
            // archive's own former people.
            List<PortalPerson> matches = string.IsNullOrWhiteSpace(person.Email)
                ? []
                :
                [
                    .. targetPeople.Where(target =>
                        target.LeftAt is null
                        && !oldIds.Contains(target.ObjectId)
                        && string.Equals(
                            target.Email?.Trim(),
                            person.Email.Trim(),
                            StringComparison.OrdinalIgnoreCase
                        )
                    ),
                ];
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
}
