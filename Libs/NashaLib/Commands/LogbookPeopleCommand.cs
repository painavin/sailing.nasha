/*
 * Module Name
 *
 *      LogbookPeopleCommand.cs
 *
 * Abstract
 *
 *      "NashaApp logbook people" (decision #63): one line per recorded person, read-only. Emails show in full (the operator's own
 *      terminal); object ids are cut to a short prefix.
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

using NashaLib.Domain;
using NashaLib.Storage;
using NashaLib.Storage.Cosmos;

namespace NashaLib.Commands;

public sealed class LogbookPeopleOptions
{
    public string VesselId { get; set; } = Vessels.Nasha;
}

internal sealed class LogbookPeopleCommand(INashaConsole console, ILogbookDocuments? documents = null)
{
    public const string VerbName = "people";

    // Enough to tell people apart in a list; never enough to be an object id.
    public const int ShortIdLength = 8;

    public static Command BuildVerb(NashaCli cli)
    {
        ArgumentNullException.ThrowIfNull(cli);

        var vessel = new Option<string>("--vessel") { Description = "The vessel whose projects, tasks and notes are counted.", DefaultValueFactory = _ => Vessels.Nasha };
        var verb = new Command(VerbName, "List the recorded people with what points at them (read-only).") { vessel };
        cli.SetVerbAction<LogbookPeopleCommand>(
            verb,
            (command, parseResult, cancellationToken) => command.RunAsync(
                new LogbookPeopleOptions { VesselId = parseResult.GetValue(vessel) ?? Vessels.Nasha }, cancellationToken),
            writes: _ => false);
        return verb;
    }

    public static string ShortId(string objectId) => objectId[..Math.Min(ShortIdLength, objectId.Length)];

    public async Task<Result> RunAsync(LogbookPeopleOptions options, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(options);

        if (!Vessels.IsKnown(options.VesselId))
        {
            return Error.NotFound("There is no such vessel.");
        }

        if (documents is null)
        {
            return Error.Validation("This needs stored documents: use --env local with Nasha:Storage:Provider Sqlite, or --env prod.");
        }

        var stored = await documents.QueryAsync(Vessels.Nasha, new LogbookQuery(LogbookQueryKind.People), cancellationToken);
        var people = stored
            .Select(document => CosmosDocumentMapping.ToPerson(document.Body))
            .OrderBy(person => person.DisplayName, StringComparer.CurrentCultureIgnoreCase)
            .ThenBy(person => person.Id, StringComparer.Ordinal)
            .ToList();
        var references = await PersonReferences.CountAsync(documents, options.VesselId, cancellationToken);

        await console.Out.WriteLineAsync($"People recorded: {people.Count} (counts are for vessel {options.VesselId})");
        foreach (var person in people)
        {
            var counts = references.GetValueOrDefault(person.Id, PersonReferences.None);
            var email = person.Email is null ? "(no email)" : person.Email;
            var roles = person.Roles.Count == 0 ? "none" : string.Join(",", person.Roles);
            var state = person.LeftAt is { } left ? $"former since {Day(left)}" : "current";
            await console.Out.WriteLineAsync(
                $"  {ShortId(person.Id)}  {person.DisplayName}  {email}  roles {roles}  last seen {Day(person.LastSeen)}  {state}  "
                + $"projects {counts.Projects}, tasks {counts.Tasks}, notes {counts.Notes}");
        }

        return Result.Success();
    }

    private static string Day(DateTimeOffset value) => value.ToUniversalTime().ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
}
