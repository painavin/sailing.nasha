/*
 * Module Name
 *
 *      LogbookOptions.cs
 *
 * Abstract
 *
 *      Settings for project tracking (decision #37): the project categories, which app roles make someone
 *      assignable (the people themselves come from Entra, decision #43), and the boat's time zone (Q3).
 *      Bound from Nasha:Logbook and validated at startup.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.Linq;

using Microsoft.Extensions.Options;

using NashaLib.Domain;

namespace NashaLib;

public sealed class LogbookOptions
{
    public const string SectionName = NashaOptions.SectionName + ":Logbook";

    // The category the one-off sheet import gives every project (`NashaApp import projects`).
    public const string ImportedCategory = "Imported";

    // PLACEHOLDER categories for Navin to edit (decision #37).
    public static readonly IReadOnlyList<string> DefaultCategories =
        ["Electrical", "Plumbing", "Rigging", "Engines", "Electronics", "Hull", "Interior", "Safety", "Housekeeping", "Exterior", "Miscellaneous", ImportedCategory];

    // App role values (RoleRules site names): whoever holds one can be assigned tasks (decision #43).
    public static readonly IReadOnlyList<string> DefaultAssignableRoles = ["owner", "editor", "crew"];

    // Q3: the site shows dates in the boat's zone. She is in Florida; later this comes from her position.
    public const string DefaultBoatTimeZone = "America/New_York";

    // Configuration replaces a default list rather than adding to it, so an empty bound list means "use the defaults".
    public List<string> Categories { get; set; } = [];

    public List<string> AssignableRoles { get; set; } = [];

    public IReadOnlyList<string> EffectiveCategories => Categories.Count > 0 ? Categories : DefaultCategories;

    public IReadOnlyList<string> EffectiveAssignableRoles => AssignableRoles.Count > 0 ? AssignableRoles : DefaultAssignableRoles;

    // An IANA time zone id.
    public string BoatTimeZone { get; set; } = DefaultBoatTimeZone;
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

        var roles = options.EffectiveAssignableRoles;
        if (roles.Any(role => !RoleRules.TryParseSiteRoleName(role, out _)) || roles.Distinct(StringComparer.Ordinal).Count() != roles.Count)
        {
            failures.Add(
                $"{LogbookOptions.SectionName}:AssignableRoles must be distinct app role values ({string.Join(", ", RoleRules.SiteRoleNames)}).");
        }

        if (!IsIanaTimeZone(options.BoatTimeZone))
        {
            failures.Add($"{LogbookOptions.SectionName}:BoatTimeZone must be an IANA time zone id such as {LogbookOptions.DefaultBoatTimeZone}.");
        }

        return failures.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(failures);
    }

    // The site formats with the IANA id, so a Windows id such as "Eastern Standard Time" is refused even where .NET finds it.
    private static bool IsIanaTimeZone(string? id)
    {
        if (string.IsNullOrWhiteSpace(id))
        {
            return false;
        }

        try
        {
            return TimeZoneInfo.FindSystemTimeZoneById(id).HasIanaId;
        }
        catch (TimeZoneNotFoundException)
        {
            return false;
        }
        catch (InvalidTimeZoneException)
        {
            return false;
        }
    }
}
