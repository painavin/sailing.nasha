/*
 * Module Name
 *
 *      ReassignPeopleCommand.cs
 *
 * Reference
 *
 *      docs/architecture/export/sqlite-archive.md section 7.4
 *      docs/architecture/people/people.md section 3
 *
 * Abstract
 *
 *      "NashaApp logbook reassign-people <map-file>": moves the former
 *      people of a reviewed map to their new ids on every vessel and keeps
 *      every old person record. A dry run unless --apply; safe to run twice;
 *      one person.reassign audit entry per run, counts only.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.CommandLine;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using NashaLib.Common;
using NashaLib.Export;

namespace NashaLib.Logbook;

internal sealed class ReassignPeopleCommand(
    IAuditLog auditLog,
    INashaConsole console,
    TimeProvider timeProvider,
    ILogbookDocuments? documents = null
)
{
    public const string VerbName = "reassign-people";

    private const int ShortIdLength = 8;

    public static Command BuildVerb(NashaCli cli)
    {
        ArgumentNullException.ThrowIfNull(cli);

        Argument<string> mapFile = new("map-file")
        {
            Description =
                "The reviewed people map (from import people-map or the import's report).",
        };
        Option<bool> apply = new("--apply")
        {
            Description =
                "Write to the logbook. Without it nothing is written.",
        };
        Command verb = new(
            VerbName,
            "Move former people's work to their new ids from a people map, keeping the old records (dry run unless --apply)."
        )
        {
            mapFile,
            apply,
        };
        cli.SetVerbAction<ReassignPeopleCommand>(
            verb,
            (command, parseResult, cancellationToken) =>
                command.RunAsync(
                    new ReassignPeopleOptions
                    {
                        MapFile = parseResult.GetValue(mapFile) ?? string.Empty,
                        Apply = parseResult.GetValue(apply),
                        Environment = parseResult.GetValue(cli.EnvOption),
                    },
                    cancellationToken
                ),
            writes: parseResult => parseResult.GetValue(apply)
        );
        return verb;
    }

    private sealed record Scanned(
        string VesselId,
        IReadOnlyList<StoredDocument> Stored
    );

    public async Task<Result> RunAsync(
        ReassignPeopleOptions options,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(options);

        if (documents is null)
        {
            return Error.Validation(
                "This needs stored documents: use --env local with Nasha:Storage:Provider Sqlite, or --env prod."
            );
        }

        Result<PersonMapFile> read = await PersonMapRules.ReadAsync(
            CliPaths.Expand(options.MapFile),
            null,
            cancellationToken
        );
        if (read.IsFailure)
        {
            return read.Error;
        }

        PersonMapFile map = read.Value;
        PersonMapRules rules = new(map);
        foreach (
            PersonMapEntry skipped in map.Entries.Where(entry =>
                string.IsNullOrEmpty(entry.NewId)
            )
        )
        {
            await console.Out.WriteLineAsync(
                $"  skipped  {Short(skipped.OldId)}: the map has no new id, so they stay a former person"
            );
        }

        IReadOnlyList<StoredDocument> people = await documents.QueryAsync(
            Vessels.Nasha,
            new LogbookQuery(LogbookQueryKind.People),
            cancellationToken
        );
        HashSet<string> known = new(
            people
                .Select(person => (string?)person.Body["objectId"])
                .OfType<string>(),
            StringComparer.OrdinalIgnoreCase
        );
        IReadOnlyList<string> problems = PersonMapRules.Problems(map, known);
        if (problems.Count > 0)
        {
            foreach (string problem in problems)
            {
                await console.Out.WriteLineAsync($"  problem  {problem}");
            }

            return Error.Validation(
                $"The people map was refused with {problems.Count} problem(s); nothing was written."
            );
        }

        List<Scanned> scanned = [];
        foreach (string vesselId in Vessels.All)
        {
            // A vessel that cannot be read stops the run before any write.
            try
            {
                scanned.Add(
                    new Scanned(
                        vesselId,
                        await documents.QueryAsync(
                            vesselId,
                            new LogbookQuery(LogbookQueryKind.All),
                            cancellationToken
                        )
                    )
                );
            }
            catch (Exception exception)
                when (exception is not OperationCanceledException)
            {
                return Error.Conflict(
                    $"Stopped, nothing was changed: vessel {vesselId} could not be read ({exception.GetType().Name})."
                );
            }
        }

        await ReportAsync(options, map, rules, scanned);
        if (!options.Apply)
        {
            await console.Out.WriteLineAsync(
                "Dry run: nothing was written. Add --apply to write."
            );
            return Result.Success();
        }

        return await ApplyAsync(rules, scanned, cancellationToken);
    }

    private async Task ReportAsync(
        ReassignPeopleOptions options,
        PersonMapFile map,
        PersonMapRules rules,
        IReadOnlyList<Scanned> scanned
    )
    {
        await console.Out.WriteLineAsync(
            options.Apply ? "Reassign people" : "Dry run summary"
        );
        IReadOnlyDictionary<string, IReadOnlyDictionary<string, int>> counts =
            rules.Count(
                scanned.SelectMany(item =>
                    item.Stored.Select(document => document.Body)
                )
            );
        foreach (PersonMapEntry move in rules.Moves)
        {
            string detail = counts.TryGetValue(
                move.OldId,
                out IReadOnlyDictionary<string, int>? byType
            )
                ? string.Join(
                    ", ",
                    byType.Select(pair => $"{pair.Value} {pair.Key}")
                )
                : "nothing to move";
            await console.Out.WriteLineAsync(
                $"  {move.Name} ({Short(move.OldId)}) -> {Short(move.NewId!)}: {detail}"
            );
        }

        await console.Out.WriteLineAsync(
            $"  {map.Entries.Count - rules.Moves.Count} entr(ies) move nothing; old person records are kept; updated times are not changed."
        );
    }

    // Every changed document is written; the one audit entry follows even
    // after a failed write, so what was moved is on record.
    private async Task<Result> ApplyAsync(
        PersonMapRules rules,
        IReadOnlyList<Scanned> scanned,
        CancellationToken cancellationToken
    )
    {
        SortedDictionary<string, int> byType = new(StringComparer.Ordinal);
        Result outcome = Result.Success();
        foreach (Scanned item in scanned)
        {
            foreach (StoredDocument stored in item.Stored)
            {
                string type = (string?)stored.Body["type"] ?? string.Empty;
                JsonObject changed = rules.Apply(stored.Body);
                if (
                    type == CosmosDocumentMapping.PersonType
                    || JsonNode.DeepEquals(stored.Body, changed)
                )
                {
                    continue;
                }

                DocumentWrite replaced = await documents!.ReplaceAsync(
                    item.VesselId,
                    changed,
                    stored.ETag,
                    cancellationToken
                );
                if (replaced.Status != DocumentStatus.Ok)
                {
                    outcome = Error.Conflict(
                        $"A {type} changed or vanished during the run ({replaced.Status}); run it again."
                    );
                    break;
                }

                byType[type] = byType.GetValueOrDefault(type) + 1;
            }

            if (outcome.IsFailure)
            {
                break;
            }
        }

        List<string> fields =
        [
            $"people:{rules.Moves.Count}",
            $"documents:{byType.Values.Sum()}",
            .. byType.Select(pair => $"{pair.Key}:{pair.Value}"),
        ];
        await auditLog.AppendAsync(
            new AuditEntry(
                timeProvider.GetUtcNow(),
                ImportActor.Id,
                Vessels.Nasha,
                AuditActions.PersonReassign,
                "person",
                "people-map",
                fields
            ),
            cancellationToken
        );
        if (outcome.IsSuccess)
        {
            await console.Out.WriteLineAsync(
                $"Applied: {byType.Values.Sum()} document(s) changed; the old person records are kept."
            );
        }

        return outcome;
    }

    private static string Short(string id) =>
        id[..Math.Min(ShortIdLength, id.Length)];
}
