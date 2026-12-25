/*
 * Module Name
 *
 *      ImportDocumentPreparer.cs
 *
 * Reference
 *
 *      docs/architecture/export/export-and-backups.md section 5.1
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
using System.Linq;
using System.Text.Json.Nodes;
using NashaLib.Logbook;

namespace NashaLib.Export;

// Person documents sit in the Nasha partition whatever the vessel (people are
// portal-wide), and settings documents travel in settings.json.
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

    // Null when the map retires this person: the new account replaces them.
    public ExportDocument? Prepare(ExportDocument document)
    {
        if (IsLeftOut(document))
        {
            return null;
        }

        JsonObject body = (JsonObject)JsonNode.Parse(document.Json)!;
        if (
            _people is { IsEmpty: false }
            && document.Type == CosmosDocumentMapping.PersonType
            && _people.NewIdOf((string?)body["objectId"] ?? string.Empty)
                is not null
            && !HoldsAlertChannel(body)
        )
        {
            return null;
        }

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

    // A person who holds a Pushover key or an alert email stays a former
    // person, as reassign-person --merge refuses to drop an alarm channel.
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
            && container == ArchiveFormat.VesselPrefixedBlobContainer
            && name.StartsWith(prefix, StringComparison.Ordinal)
            ? context.TargetVesselId + "/" + name[prefix.Length..]
            : name;
    }
}
