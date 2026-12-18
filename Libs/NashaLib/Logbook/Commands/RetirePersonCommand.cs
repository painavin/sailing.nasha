/*
 * Module Name
 *
 *      RetirePersonCommand.cs
 *
 * Reference
 *
 *      docs/architecture/people/people.md section 3
 *      docs/architecture/notify/alarm-delivery.md section 6
 *      docs/architecture/common/security.md section 1
 *
 * Abstract
 *
 *      "NashaApp logbook retire-person": marks a person as former (LeftAt) so
 *      they are no longer offered for new work, and with --erase removes their
 *      name and email. Assignments, authorship and the id are never touched, so
 *      history still reads correctly. A dry run unless --apply; safe to run
 *      twice.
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
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NashaLib.Common;
using NashaLib.People;

namespace NashaLib.Logbook;

public sealed class RetirePersonOptions(string person)
{
    // An email or an object id.
    public string Person { get; } = person;

    // Defaults to now.
    public DateTimeOffset? LeftAt { get; set; }

    public bool Erase { get; set; }

    public bool Apply { get; set; }

    // Scopes the reference counts; people themselves are portal-wide.
    public string VesselId { get; set; } = Vessels.Nasha;
}

internal sealed class RetirePersonCommand(
    IAuditLog auditLog,
    INashaConsole console,
    TimeProvider timeProvider,
    ILogbookDocuments? documents = null
)
{
    public const string VerbName = "retire-person";

    public const string EraseWord = "erase";

    public static Command BuildVerb(NashaCli cli)
    {
        ArgumentNullException.ThrowIfNull(cli);

        Option<string> person = new("--person")
        {
            Description = "The person's email or object id.",
            Required = true,
        };
        Option<DateTimeOffset?> leftAt = new("--left-at")
        {
            Description = "When they left (default: now).",
        };
        Option<bool> erase = new("--erase")
        {
            Description =
                "Also remove their name and email for good. Can't be undone.",
        };
        Option<bool> apply = new("--apply")
        {
            Description =
                "Write to the logbook. Without it nothing is written.",
        };
        Option<string> vessel = new("--vessel")
        {
            Description = "The vessel whose references are counted.",
            DefaultValueFactory = _ => Vessels.Nasha,
        };
        Command verb = new(
            VerbName,
            "Mark a person as former, keeping their name on their history (dry run unless --apply)."
        )
        {
            person,
            leftAt,
            erase,
            apply,
            vessel,
        };
        cli.SetVerbAction<RetirePersonCommand>(
            verb,
            (command, parseResult, cancellationToken) =>
                command.RunAsync(
                    new RetirePersonOptions(
                        parseResult.GetRequiredValue(person)
                    )
                    {
                        LeftAt = parseResult.GetValue(leftAt),
                        Erase = parseResult.GetValue(erase),
                        Apply = parseResult.GetValue(apply),
                        VesselId = parseResult.GetValue(vessel)
                            ?? Vessels.Nasha,
                    },
                    cancellationToken
                ),
            writes: parseResult => parseResult.GetValue(apply)
        );
        return verb;
    }

    public async Task<Result> RunAsync(
        RetirePersonOptions options,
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

        DateTimeOffset now = timeProvider.GetUtcNow();
        if (options.LeftAt is { } requested && requested > now)
        {
            return Error.Validation("--left-at can't be in the future.");
        }

        Result<(StoredDocument Stored, PersonRecord Record)> found =
            await FindAsync(options.Person, cancellationToken);
        if (found.IsFailure)
        {
            return found.Error;
        }

        (StoredDocument? stored, PersonRecord? record) = found.Value;
        bool erased =
            record.DisplayName == PersonNames.ErasedName
            && record.Email is null;
        bool retire = record.LeftAt is null;
        bool erase = options.Erase && !erased;
        IReadOnlyDictionary<string, PersonReferences> allReferences =
            await PersonReferences.CountAsync(
                documents,
                options.VesselId,
                cancellationToken
            );
        PersonReferences references = allReferences.GetValueOrDefault(
            record.Id,
            PersonReferences.None
        );
        DateTimeOffset leftAt = (options.LeftAt ?? now).ToUniversalTime();

        TextWriter output = console.Out;
        await output.WriteLineAsync(
            $"{(options.Apply ? "Retiring" : "Would retire")}: {record.DisplayName}, {(record.Email is null ? "(no email)" : record.Email)}, id {LogbookPeopleCommand.ShortId(record.Id)}; "
                + $"{references.Projects} projects, {references.Tasks} tasks and {references.Notes} notes in vessel {options.VesselId} point at them and stay as they are."
        );
        if (!retire && !erase)
        {
            await output.WriteLineAsync(
                $"Nothing to do: already marked as former since {Day(record.LeftAt!.Value)}{(erased ? " and erased" : string.Empty)}."
            );
            return Result.Success();
        }

        if (retire)
        {
            await output.WriteLineAsync(
                $"  Set as former from {Day(leftAt)}: no longer offered for new tasks or projects; names on existing work stay, shown with \"(former)\"."
            );
        }

        if (erase)
        {
            await output.WriteLineAsync(
                $"  ERASE: the display name becomes \"{PersonNames.ErasedName}\" and the stored email is removed. This can't be undone. "
                    + "The id, assignments, authorship and the left date stay."
            );
        }

        if (!options.Apply)
        {
            await output.WriteLineAsync(
                "Dry run: nothing was written. Add --apply to write."
            );
            return Result.Success();
        }

        if (erase)
        {
            Result confirmed = await ConfirmEraseAsync(
                record.Id,
                cancellationToken
            );
            if (confirmed.IsFailure)
            {
                return confirmed;
            }
        }

        PersonRecord updated = record with
        {
            LeftAt = retire ? leftAt : record.LeftAt,
            DisplayName = erase ? PersonNames.ErasedName : record.DisplayName,
            Email = erase ? null : record.Email,

            // An erased person keeps no alarm channel either.
            PushoverKey = erase ? null : record.PushoverKey,
            PushoverSubscribedAt = erase ? null : record.PushoverSubscribedAt,
            AlertEmail = erase ? null : record.AlertEmail,
            PendingPushover = erase ? null : record.PendingPushover,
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

        // Field names only; a failed append throws and stops the run. The
        // target is the opaque person key.
        List<string> fields = [];
        if (retire)
        {
            fields.Add("leftAt");
        }

        if (erase)
        {
            fields.AddRange(["displayName", "email"]);
        }

        string personKey = PersonKeys.For(
            IdentityKey.ForObjectId(Guid.Parse(record.Id))
        );
        await auditLog.AppendAsync(
            new AuditEntry(
                now,
                ImportActor.Id,
                Vessels.Nasha,
                AuditActions.PersonRetire,
                "person",
                personKey,
                fields
            ),
            cancellationToken
        );
        await output.WriteLineAsync(
            erase
                ? "Applied: marked as former and erased."
                : "Applied: marked as former."
        );
        return Result.Success();
    }

    private static string Day(DateTimeOffset value) =>
        value
            .ToUniversalTime()
            .ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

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
                "--person must be an email address or an object id."
            );
        }

        return matches.Count switch
        {
            1 => matches[0],
            0 => Error.NotFound(
                "No one with that email or object id has signed in, so there is no record to retire."
            ),
            _ => Error.Conflict(
                "More than one record has that email (a second sign-in method?). Name the one to retire by object id; `logbook people` lists them."
            ),
        };
    }

    private async Task<Result> ConfirmEraseAsync(
        string objectId,
        CancellationToken cancellationToken
    )
    {
        string expected =
            $"{EraseWord} {LogbookPeopleCommand.ShortId(objectId)}";
        if (!console.IsInputInteractive)
        {
            return Error.Forbidden(
                "--erase needs a typed confirmation, but input is redirected. Run it in a terminal."
            );
        }

        await console.Out.WriteAsync(
            $"This erases the person's name and email and can't be undone. Type '{expected}' to continue: "
        );
        string? answer = await console.ReadLineAsync(cancellationToken);
        return string.Equals(answer?.Trim(), expected, StringComparison.Ordinal)
            ? Result.Success()
            : Error.Forbidden("Erase was not confirmed; nothing was written.");
    }
}
