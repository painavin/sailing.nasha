/*
 * Module Name
 *
 *      ISettingsStore.cs
 *
 *      Where the owner's settings live: one document per area in the logbook
 *      container (type "setting", id "settings:<area>", partition /vesselId),
 *      plus one for recent changes. A body here never includes id, type or
 *      vesselId.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using NashaLib.Common;

namespace NashaLib.Settings;

public interface ISettingsStore
{
    // Null when the document doesn't exist yet.
    Task<Result<JsonObject?>> ReadAsync(
        string vesselId,
        string documentId,
        CancellationToken cancellationToken
    );

    // Read, change, write, as one step that retries on a concurrent write:
    // mutate sees the current body (an empty one when new) and may run more
    // than once. A failure from mutate writes nothing and comes back unchanged.
    Task<Result> UpdateAsync(
        string vesselId,
        string documentId,
        Func<JsonObject, Result> mutate,
        CancellationToken cancellationToken
    );
}

public static class SettingDocuments
{
    public const string DocumentType = "setting";

    public const string ChangesId = "settings:changes";

    public static string IdOf(string area) => $"settings:{area}";

    public static IReadOnlyList<string> AreaIds { get; } = CreateAreaIds();

    private static string[] CreateAreaIds()
    {
        List<string> ids = new();
        foreach (SettingCategory category in Enum.GetValues<SettingCategory>())
        {
            if (category != SettingCategory.About)
            {
                ids.Add(IdOf(category.ToSlug()));
            }
        }

        return [.. ids];
    }
}

internal static class SettingsStoreChecks
{
    public static Error? CheckVessel(string vesselId) =>
        Vessels.IsKnown(vesselId)
            ? null
            : Error.NotFound("There is no such vessel.");
}
