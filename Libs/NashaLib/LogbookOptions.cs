/*
 * Module Name
 *
 *      LogbookOptions.cs
 *
 * Abstract
 *
 *      Settings for project tracking (decision #37): the project categories and the people tasks can be
 *      assigned to, and whose object id names a note's author (decision #40). Bound from Nasha:Logbook and
 *      validated at startup.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Serialization;

using Microsoft.Extensions.Options;

using NashaLib.Domain;

namespace NashaLib;

// Key is what a task stores; Name is what the site shows. ObjectId comes from app settings, never committed,
// and never leaves the server: it only maps a note's author to Name (decision #40).
public sealed record LogbookAssignee(string Key, string Name, [property: JsonIgnore] string? ObjectId = null);

public sealed class LogbookOptions
{
    public const string SectionName = NashaOptions.SectionName + ":Logbook";

    // PLACEHOLDER categories for Navin to edit (decision #37).
    public static readonly IReadOnlyList<string> DefaultCategories =
        ["Electrical", "Plumbing", "Rigging", "Engines", "Electronics", "Hull", "Interior", "Safety"];

    public static readonly IReadOnlyList<LogbookAssignee> DefaultAssignees =
        [new("navin", "Navin"), new("shannon", "Shannon")];

    // Configuration replaces a default list rather than adding to it, so an empty bound list means "use the defaults".
    public List<string> Categories { get; set; } = [];

    public List<LogbookAssignee> Assignees { get; set; } = [];

    public IReadOnlyList<string> EffectiveCategories => Categories.Count > 0 ? Categories : DefaultCategories;

    public IReadOnlyList<LogbookAssignee> EffectiveAssignees => Assignees.Count > 0 ? Assignees : DefaultAssignees;
}

public sealed class LogbookOptionsValidator : IValidateOptions<LogbookOptions>
{
    public ValidateOptionsResult Validate(string? name, LogbookOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        var failures = new List<string>();
        var categories = options.EffectiveCategories;
        if (categories.Any(string.IsNullOrWhiteSpace) || categories.Distinct(StringComparer.OrdinalIgnoreCase).Count() != categories.Count)
        {
            failures.Add($"{LogbookOptions.SectionName}:Categories must be non-empty and unique.");
        }

        var assignees = options.EffectiveAssignees;
        if (assignees.Any(assignee => string.IsNullOrWhiteSpace(assignee.Key) || string.IsNullOrWhiteSpace(assignee.Name))
            || assignees.Select(assignee => assignee.Key).Distinct(StringComparer.Ordinal).Count() != assignees.Count)
        {
            failures.Add($"{LogbookOptions.SectionName}:Assignees need a unique Key and a Name each.");
        }

        var objectIds = assignees
            .Where(assignee => !string.IsNullOrEmpty(assignee.ObjectId))
            .Select(assignee => IdentityKey.TryParse(assignee.ObjectId, out var key) ? key.Value : null)
            .ToList();
        if (objectIds.Any(objectId => objectId is null) || objectIds.Distinct(StringComparer.Ordinal).Count() != objectIds.Count)
        {
            failures.Add($"{LogbookOptions.SectionName}:Assignees ObjectId, where set, must be a unique External ID object id.");
        }

        return failures.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(failures);
    }
}
