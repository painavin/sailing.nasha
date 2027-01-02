/*
 * Module Name
 *
 *      ImportDocumentPreparer.cs
 *
 * Reference
 *
 *      docs/architecture/export/sqlite-archive.md section 7.1
 *
 * Abstract
 *
 *      Turns an archived document into the one written to the target: the vessel rewrite, the people map, and which documents are left out.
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
using NashaLib.Logbook;

namespace NashaLib.Export;

// Person documents sit in the Nasha partition whatever the vessel (people are
// portal-wide), and settings documents travel in the settings part. A mapped
// person's old document is written as it is, marked disabled (nobody signs in
// as an old id); the person also gets a document at the new id. The target owns
// a person document once it exists, so one is never replaced.
internal sealed class ImportDocumentPreparer(ImportContext context)
{
    private readonly PersonMapRules? _people = context.PersonMap is null
        ? null
        : new PersonMapRules(context.PersonMap);

    // Settings documents are skipped (they come through the settings part).
    public const string SettingsType = "setting";

    public bool IsLeftOut(ExportDocument document) =>
        document.Type == SettingsType;

    // The partition value the document is written under.
    public string PartitionOf(ExportDocument document) =>
        document.Type == CosmosDocumentMapping.PersonType
            ? context.Manifest.VesselId
            : context.TargetVesselId;

    // Null for a settings document (the settings part restores it).
    public ExportDocument? Prepare(ExportDocument document)
    {
        if (IsLeftOut(document))
        {
            return null;
        }

        JsonObject body = (JsonObject)JsonNode.Parse(document.Json)!;

        string id = document.Id;
        if (
            context.RewritesVessel
            && document.Type != CosmosDocumentMapping.PersonType
        )
        {
            string oldVessel = context.Manifest.VesselId;
            if ((string?)body["vesselId"] == oldVessel)
            {
                body["vesselId"] = context.TargetVesselId;
            }

            id = RewriteId(id, oldVessel, context.TargetVesselId);
            body["id"] = id;
        }

        if (
            document.Type == CosmosDocumentMapping.PersonType
            && MovedTo(document) is not null
            && body["disabledAt"] is null
        )
        {
            body["disabledAt"] = context.ImportedAt.ToUnixTimeMilliseconds();
        }

        if (_people is { IsEmpty: false })
        {
            body = _people.Apply(body);
        }

        return new ExportDocument(
            id,
            document.Type,
            ArchiveJson.ForExport(body.ToJsonString())
        );
    }

    // What one archived document becomes: nothing (settings), itself, and for
    // a mapped person also their document at the new id, with no roles and
    // disabled when the account is.
    public IReadOnlyList<ExportDocument> PrepareAll(ExportDocument archived)
    {
        ExportDocument? prepared = Prepare(archived);
        if (prepared is null)
        {
            return [];
        }

        if (
            archived.Type != CosmosDocumentMapping.PersonType
            || MovedTo(archived) is not { } newId
        )
        {
            return [prepared];
        }

        JsonObject body = (JsonObject)JsonNode.Parse(archived.Json)!;
        string id = CosmosDocumentMapping.PersonDocumentId(newId);
        body["id"] = id;
        body["objectId"] = newId;
        body["roles"] = new JsonArray();
        body.Remove("disabledAt");
        if (context.DisabledPersonIds.Contains(newId))
        {
            body["disabledAt"] = context.ImportedAt.ToUnixTimeMilliseconds();
        }

        return
        [
            prepared,
            new ExportDocument(
                id,
                archived.Type,
                ArchiveJson.ForExport(body.ToJsonString())
            ),
        ];
    }

    // The target owns a person document once it exists there.
    public static ImportClass Classify(
        ExportDocument prepared,
        ExportDocument? stored
    ) =>
        stored is not null && prepared.Type == CosmosDocumentMapping.PersonType
            ? ImportClass.Same
            : ImportClassifier.Classify(prepared.Json, stored?.Json);

    private string? MovedTo(ExportDocument person)
    {
        JsonObject body = (JsonObject)JsonNode.Parse(person.Json)!;
        string oldId = (string?)body["objectId"]
            ?? person.Id.Replace("person:", string.Empty);
        return _people?.NewIdOf(oldId);
    }

    // Listed in the dry run: who holds an alert channel must be reviewed.
    public static bool HoldsAlertChannel(JsonObject person) =>
        !string.IsNullOrEmpty((string?)person["pushoverKey"])
        || !string.IsNullOrEmpty((string?)person["alertEmail"]);

    // Ids carry the vessel as a part: tracking-run:nasha,
    // segment:nasha:leg:1796740200000.
    public static string RewriteId(string id, string from, string to)
    {
        string[] parts = id.Split(':');
        for (int partIdx = 1; partIdx < parts.Length; partIdx++)
        {
            if (parts[partIdx] == from)
            {
                parts[partIdx] = to;
            }
        }

        return string.Join(':', parts);
    }

    // A media blob name starts with the vessel.
    public string RewriteBlobName(string container, string name)
    {
        string prefix = context.Manifest.VesselId + "/";
        return
            context.RewritesVessel
            && container == ArchiveBlobNames.VesselPrefixedContainer
            && name.StartsWith(prefix, StringComparison.Ordinal)
            ? context.TargetVesselId + "/" + name[prefix.Length..]
            : name;
    }
}
