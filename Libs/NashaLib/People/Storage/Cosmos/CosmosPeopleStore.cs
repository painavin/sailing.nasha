/*
 * Module Name
 *
 *      CosmosPeopleStore.cs
 *
 * Reference
 *
 *      docs/architecture/people/people.md section 1
 *      docs/architecture/notify/alarm-delivery.md section 6
 *
 * Abstract
 *
 *      The people list on the `logbook` container: one `person:{objectId}`
 *      document each, in the Nasha vessel's partition. A sign-in writes only
 *      when PersonRecord.NeedsWrite says so, to save RUs.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using NashaLib.Common;
using NashaLib.Logbook;
using NashaLib.Settings;

namespace NashaLib.People;

internal sealed class CosmosPeopleStore(
    ILogbookDocuments documents,
    TimeProvider time
) : IPeopleDirectory, IPeopleRecorder, IPeopleAlertStore
{
    // A second writer for the same person is rare (two tabs signing in
    // together); a few tries cover it.
    [FixedLimit(
        FixedLimitArea.Retries,
        "Tries to save a person record when two writers collide",
        "attempts"
    )]
    internal const int MaxWriteAttempts = 3;

    public async Task<IReadOnlyList<PortalPerson>> ListAsync(
        CancellationToken cancellationToken
    )
    {
        IReadOnlyList<StoredDocument> stored = await documents.QueryAsync(
            Vessels.Nasha,
            new LogbookQuery(LogbookQueryKind.People),
            cancellationToken
        );
        return
        [
            .. stored.Select(document =>
                CosmosDocumentMapping.ToPerson(document.Body).ToPerson()
            ),
        ];
    }

    public async Task<SignInRecording> RecordAsync(
        PersonSignIn signIn,
        CancellationToken cancellationToken
    )
    {
        PersonRecord signedIn = PersonRecord.From(signIn, time.GetUtcNow());
        string id = CosmosDocumentMapping.PersonDocumentId(signedIn.Id);
        for (int attemptIdx = 0; attemptIdx < MaxWriteAttempts; attemptIdx++)
        {
            StoredDocument? stored = await documents.ReadAsync(
                Vessels.Nasha,
                id,
                cancellationToken
            );
            PersonRecord? storedRecord = stored is null
                ? null
                : CosmosDocumentMapping.ToPerson(stored.Body);

            // The sign-in's record has no alarm fields, so the stored ones go
            // into what is written.
            JsonObject document = CosmosDocumentMapping.ToDocument(
                signedIn.WithStoredFieldsOf(storedRecord)
            );
            bool wrote =
                storedRecord is null || storedRecord.NeedsWrite(signedIn);
            DocumentWrite written =
                stored is null
                    ? await documents.CreateAsync(
                        Vessels.Nasha,
                        document,
                        cancellationToken
                    )
                : wrote
                    ? await documents.ReplaceAsync(
                        Vessels.Nasha,
                        document,
                        stored.ETag,
                        cancellationToken
                    )
                : new DocumentWrite(DocumentStatus.Ok);

            // Someone else wrote first (created it, or changed it): read again
            // and decide afresh.
            if (
                written.Status
                is not (
                    DocumentStatus.AlreadyExists
                    or DocumentStatus.PreconditionFailed
                    or DocumentStatus.NotFound
                )
            )
            {
                return stored is null ? SignInRecording.Created
                    : wrote ? SignInRecording.Updated
                    : SignInRecording.Unchanged;
            }
        }

        throw new InvalidOperationException(
            $"Recording a sign-in didn't settle after {MaxWriteAttempts} attempts."
        );
    }

    public async Task<IReadOnlyList<PersonRecord>> ListRecordsAsync(
        CancellationToken cancellationToken
    )
    {
        IReadOnlyList<StoredDocument> stored = await documents.QueryAsync(
            Vessels.Nasha,
            new LogbookQuery(LogbookQueryKind.People),
            cancellationToken
        );
        return
        [
            .. stored.Select(document =>
                CosmosDocumentMapping.ToPerson(document.Body)
            ),
        ];
    }

    public async Task<PersonRecord?> GetAsync(
        string personId,
        CancellationToken cancellationToken
    )
    {
        StoredDocument? stored = await documents.ReadAsync(
            Vessels.Nasha,
            CosmosDocumentMapping.PersonDocumentId(personId),
            cancellationToken
        );
        return stored is null
            ? null
            : CosmosDocumentMapping.ToPerson(stored.Body);
    }

    public async Task<Result<PersonRecord>> UpdateAsync(
        string personId,
        Func<PersonRecord, Result<PersonRecord>> change,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(change);

        string id = CosmosDocumentMapping.PersonDocumentId(personId);
        for (int attemptIdx = 0; attemptIdx < MaxWriteAttempts; attemptIdx++)
        {
            StoredDocument? stored = await documents.ReadAsync(
                Vessels.Nasha,
                id,
                cancellationToken
            );
            if (stored is null)
            {
                return Error.NotFound("There is no such person.");
            }

            Result<PersonRecord> changed = change(
                CosmosDocumentMapping.ToPerson(stored.Body)
            );
            if (changed.IsFailure)
            {
                return changed;
            }

            DocumentWrite written = await documents.ReplaceAsync(
                Vessels.Nasha,
                CosmosDocumentMapping.ToDocument(changed.Value),
                stored.ETag,
                cancellationToken
            );
            if (
                written.Status
                is not (
                    DocumentStatus.PreconditionFailed
                    or DocumentStatus.NotFound
                )
            )
            {
                return changed;
            }
        }

        throw new InvalidOperationException(
            $"Saving a person's alarm fields didn't settle after {MaxWriteAttempts} attempts."
        );
    }
}
