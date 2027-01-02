/*
 * Module Name
 *
 *      LogbookPeopleCommand.cs
 *
 * Reference
 *
 *      docs/architecture/people/people.md section 3
 *
 * Abstract
 *
 *      "NashaApp logbook people": one line per recorded person, read-only.
 *      Emails show in full (the operator's own terminal); object ids are cut to
 *      a short prefix.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.CommandLine;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NashaLib.Common;
using NashaLib.People;

namespace NashaLib.Logbook;

public sealed class LogbookPeopleOptions
{
    public string VesselId { get; set; } = Vessels.Nasha;
}

internal sealed class LogbookPeopleCommand(
    INashaConsole console,
    ILogbookDocuments? documents = null
)
{
    public const string VerbName = "people";

    // Enough to tell people apart in a list; never enough to be an object id.
    public const int ShortIdLength = 8;

    public static Command BuildVerb(NashaCli cli)
    {
        ArgumentNullException.ThrowIfNull(cli);

        Option<string> vessel = new("--vessel")
        {
            Description =
                "The vessel whose projects, tasks and notes are counted.",
            DefaultValueFactory = _ => Vessels.Nasha,
        };
        Command verb = new(
            VerbName,
            "List the recorded people with what points at them (read-only)."
        )
        {
            vessel,
        };
        cli.SetVerbAction<LogbookPeopleCommand>(
            verb,
            (command, parseResult, cancellationToken) =>
                command.RunAsync(
                    new LogbookPeopleOptions
                    {
                        VesselId = parseResult.GetValue(vessel)
                            ?? Vessels.Nasha,
                    },
                    cancellationToken
                ),
            writes: _ => false
        );
        return verb;
    }

    public static string ShortId(string objectId) =>
        objectId[..Math.Min(ShortIdLength, objectId.Length)];

    public async Task<Result> RunAsync(
        LogbookPeopleOptions options,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(options);

        if (!Vessels.IsKnown(options.VesselId))
        {
            return Error.NotFound("There is no such vessel.");
        }

        if (documents is null)
        {
            return Error.Validation(
                "This needs stored documents: use --env local with Nasha:Storage:Provider Sqlite, or --env prod."
            );
        }

        IReadOnlyList<StoredDocument> stored = await documents.QueryAsync(
            Vessels.Nasha,
            new LogbookQuery(LogbookQueryKind.People),
            cancellationToken
        );
        List<PersonRecord> people = stored
            .Select(document => CosmosDocumentMapping.ToPerson(document.Body))
            .OrderBy(
                person => person.DisplayName,
                StringComparer.CurrentCultureIgnoreCase
            )
            .ThenBy(person => person.Id, StringComparer.Ordinal)
            .ToList();
        IReadOnlyDictionary<string, PersonReferences> references =
            await PersonReferences.CountAsync(
                documents,
                options.VesselId,
                cancellationToken
            );

        await console.Out.WriteLineAsync(
            $"People recorded: {people.Count} (counts are for vessel {options.VesselId})"
        );
        foreach (PersonRecord person in people)
        {
            PersonReferences counts = references.GetValueOrDefault(
                person.Id,
                PersonReferences.None
            );
            string email = person.Email is null ? "(no email)" : person.Email;
            string roles =
                person.Roles.Count == 0
                    ? "none"
                    : string.Join(",", person.Roles);
            string state = person.DisabledAt is { } disabled
                ? $"disabled since {Day(disabled)}"
                : "enabled";
            await console.Out.WriteLineAsync(
                $"  {ShortId(person.Id)}  {person.DisplayName}  {email}  roles {roles}  last seen {Day(person.LastSeen)}  {state}  "
                    + $"projects {counts.Projects}, tasks {counts.Tasks}, notes {counts.Notes}"
            );
        }

        return Result.Success();
    }

    private static string Day(DateTimeOffset value) =>
        value
            .ToUniversalTime()
            .ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
}
