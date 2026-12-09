/*
 * Module Name
 *
 *      CosmosPeopleStore.cs
 *
 * Abstract
 *
 *      The people list on the `logbook` container (decision #43): one `person:{objectId}` document each, in the
 *      Nasha vessel's partition. A sign-in writes only when PersonRecord.NeedsWrite says so, to save RUs.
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

using NashaLib.Directory;
using NashaLib.Domain;

namespace NashaLib.Storage.Cosmos;

internal sealed class CosmosPeopleStore(ILogbookDocuments documents, TimeProvider time) : IPeopleDirectory, IPeopleRecorder
{
    // A second writer for the same person is rare (two tabs signing in together); a few tries cover it.
    internal const int MaxWriteAttempts = 3;

    public async Task<IReadOnlyList<PortalPerson>> ListAsync(CancellationToken cancellationToken)
    {
        var stored = await documents.QueryAsync(Vessels.Nasha, new LogbookQuery(LogbookQueryKind.People), cancellationToken);
        return [.. stored.Select(document => CosmosDocumentMapping.ToPerson(document.Body).ToPerson())];
    }

    public async Task<SignInRecording> RecordAsync(PersonSignIn signIn, CancellationToken cancellationToken)
    {
        var signedIn = PersonRecord.From(signIn, time.GetUtcNow());
        var id = CosmosDocumentMapping.PersonDocumentId(signedIn.Id);
        for (var attemptIdx = 0; attemptIdx < MaxWriteAttempts; attemptIdx++)
        {
            var stored = await documents.ReadAsync(Vessels.Nasha, id, cancellationToken);
            var document = CosmosDocumentMapping.ToDocument(signedIn);
            var wrote = stored is null || CosmosDocumentMapping.ToPerson(stored.Body).NeedsWrite(signedIn);
            var written = stored is null
                ? await documents.CreateAsync(Vessels.Nasha, document, cancellationToken)
                : wrote
                    ? await documents.ReplaceAsync(Vessels.Nasha, document, stored.ETag, cancellationToken)
                    : new DocumentWrite(DocumentStatus.Ok);

            // Someone else wrote first (created it, or changed it): read again and decide afresh.
            if (written.Status is not (DocumentStatus.AlreadyExists or DocumentStatus.PreconditionFailed or DocumentStatus.NotFound))
            {
                return stored is null ? SignInRecording.Created : wrote ? SignInRecording.Updated : SignInRecording.Unchanged;
            }
        }

        throw new InvalidOperationException($"Recording a sign-in didn't settle after {MaxWriteAttempts} attempts.");
    }
}
