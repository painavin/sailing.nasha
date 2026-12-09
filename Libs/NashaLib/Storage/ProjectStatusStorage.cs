/*
 * Module Name
 *
 *      ProjectStatusStorage.cs
 *
 * Abstract
 *
 *      How a project status is stored and read back, including the retired names (decision #54): documents written before the
 *      rename hold "InProgress" or "Testing", and both mean Active. Every store reads and queries through here.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

using NashaLib.Domain.Logbook;

namespace NashaLib.Storage;

// The whole compatibility window lives in this file: delete the legacy names, the converter and the query expansion once
// `NashaApp logbook migrate-statuses --apply` has run in every environment (decision #54 follow-up).
internal static class ProjectStatusStorage
{
    public const string LegacyInProgress = "InProgress";

    public const string LegacyTesting = "Testing";

    public static IReadOnlyList<string> LegacyActiveNames { get; } = [LegacyInProgress, LegacyTesting];

    // What a stored document may hold for this status; Active also matches the legacy names so counts stay right before migration.
    public static IReadOnlyList<string> StoredNames(ProjectStatus status) =>
        status == ProjectStatus.Active ? [nameof(ProjectStatus.Active), .. LegacyActiveNames] : [status.ToString()];

    public static IReadOnlyList<string> StoredNames(IEnumerable<ProjectStatus> statuses) =>
        [.. statuses.SelectMany(StoredNames).Distinct(StringComparer.Ordinal)];

    public static bool IsLegacy(string stored) => LegacyActiveNames.Contains(stored, StringComparer.Ordinal);

    public static ProjectStatus Parse(string stored) =>
        IsLegacy(stored) ? ProjectStatus.Active : Enum.Parse<ProjectStatus>(stored);
}

// Used only by the storage options, so the API still refuses the retired names with a 400.
internal sealed class StoredProjectStatusConverter : JsonConverter<ProjectStatus>
{
    public override ProjectStatus Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
        ProjectStatusStorage.Parse(reader.GetString() ?? throw new JsonException("A project status must be a string."));

    public override void Write(Utf8JsonWriter writer, ProjectStatus value, JsonSerializerOptions options)
    {
        ArgumentNullException.ThrowIfNull(writer);
        writer.WriteStringValue(value.ToString());
    }
}
