/*
 * Module Name
 *
 *      SetPersonDisabledCommand.cs
 *
 * Reference
 *
 *      docs/architecture/people/people.md section 3
 *      docs/architecture/notify/alarm-delivery.md section 6
 *
 * Abstract
 *
 *      Mirrors a disabled or re-enabled Entra account on the person document
 *      (DisabledAt), so the assignee picker and the alert recipients skip
 *      them without asking Graph. Called by `users disable` and
 *      `users enable`, never a verb of its own. A dry run unless Apply; safe
 *      to run twice.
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
using NashaLib.Common;
using NashaLib.People;

namespace NashaLib.Logbook;

public sealed class SetPersonDisabledOptions(string person, bool disabled)
{
    // An email or an object id.
    public string Person { get; } = person;

    public bool Disabled { get; } = disabled;

    public bool Apply { get; set; }
}

internal sealed class SetPersonDisabledCommand(
    IAuditLog auditLog,
    INashaConsole console,
    TimeProvider timeProvider,
    ILogbookDocuments? documents = null
)
{
    public async Task<Result> RunAsync(
        SetPersonDisabledOptions options,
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

        Result<(StoredDocument Stored, PersonRecord Record)> found =
            await FindAsync(options.Person, cancellationToken);
        if (found.IsFailure)
        {
            return found.Error;
        }

        (StoredDocument? stored, PersonRecord? record) = found.Value;
        string verb = options.Disabled ? "disabled" : "enabled";
        if ((record.DisabledAt is not null) == options.Disabled)
        {
            await console.Out.WriteLineAsync(
                $"Nothing to do: {record.DisplayName} is already marked as {verb}."
            );
            return Result.Success();
        }

        await console.Out.WriteLineAsync(
            $"{(options.Apply ? "Marking" : "Would mark")} {record.DisplayName}, {record.Email ?? "(no email)"}, id {LogbookPeopleCommand.ShortId(record.Id)}, as {verb}: "
                + (
                    options.Disabled
                        ? "no longer offered for new work or alerted; names on existing work stay."
                        : "offered for new work again (alerts follow their roles)."
                )
        );
        if (!options.Apply)
        {
            await console.Out.WriteLineAsync(
                "Dry run: nothing was written. Add --apply to write."
            );
            return Result.Success();
        }

        DateTimeOffset now = timeProvider.GetUtcNow();
        PersonRecord updated = record with
        {
            DisabledAt = options.Disabled ? now : null,
        };
        DocumentWrite replaced = await documents.ReplaceAsync(
            Vessels.Nasha,
            CosmosDocumentMapping.ToDocument(updated),
            stored.ETag,
            cancellationToken
        );
        if (replaced.Status != DocumentStatus.Ok)
        {
            return Error.Conflict(
                $"The person changed or vanished while this ran ({replaced.Status}); run it again."
            );
        }

        // Field names only; a failed append throws and stops the run.
        await auditLog.AppendAsync(
            new AuditEntry(
                now,
                ImportActor.Id,
                Vessels.Nasha,
                options.Disabled
                    ? AuditActions.PersonDisable
                    : AuditActions.PersonEnable,
                "person",
                PersonKeys.For(IdentityKey.ForObjectId(Guid.Parse(record.Id))),
                ["disabledAt"]
            ),
            cancellationToken
        );
        await console.Out.WriteLineAsync($"Applied: marked as {verb}.");
        return Result.Success();
    }

    // An email or an object id; an email that two records share is refused, so
    // the right one is named by id.
    private async Task<
        Result<(StoredDocument Stored, PersonRecord Record)>
    > FindAsync(string person, CancellationToken cancellationToken)
    {
        IReadOnlyList<StoredDocument> stored = await documents!.QueryAsync(
            Vessels.Nasha,
            new LogbookQuery(LogbookQueryKind.People),
            cancellationToken
        );
        List<(StoredDocument Stored, PersonRecord Record)> people = stored
            .Select(document =>
                (
                    Stored: document,
                    Record: CosmosDocumentMapping.ToPerson(document.Body)
                )
            )
            .ToList();
        List<(StoredDocument Stored, PersonRecord Record)> matches;
        if (IdentityKey.TryParse(person, out IdentityKey? id))
        {
            matches = [.. people.Where(entry => entry.Record.Id == id.Value)];
        }
        else if (PersonNames.NormalizeEmail(person) is { } email)
        {
            matches = [.. people.Where(entry => entry.Record.Email == email)];
        }
        else
        {
            return Error.Validation(
                "The person must be an email address or an object id."
            );
        }

        return matches.Count switch
        {
            1 => matches[0],
            0 => Error.NotFound(
                "No one with that email or object id has a person record."
            ),
            _ => Error.Conflict(
                "More than one record has that email. Name the person by object id; `logbook people` lists them."
            ),
        };
    }
}
