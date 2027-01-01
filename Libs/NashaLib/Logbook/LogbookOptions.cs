/*
 * Module Name
 *
 *      LogbookOptions.cs
 *
 * Reference
 *
 *      docs/architecture/logbook/logbook.md section 1
 *      docs/architecture/people/people.md section 1
 *      docs/architecture/common/time-and-dates.md section 1
 *      docs/architecture/common/time-and-dates.md section 3
 *      docs/architecture/logbook/logbook.md section 6
 *      docs/architecture/logbook/logbook.md section 9
 *
 * Abstract
 *
 *      Settings for project tracking: the project categories, which app roles
 *      make someone assignable (the people themselves come from Entra, people
 *      section 1), and the boat's time zone. Bound from Nasha:Logbook and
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
using Microsoft.Extensions.Options;
using NashaLib.Common;
using NashaLib.Settings;

namespace NashaLib.Logbook;

public sealed class LogbookOptions
{
    public const string SectionName = NashaOptions.SectionName + ":Logbook";

    // The category the one-off sheet import gives every project
    // (`NashaApp import projects`).
    public const string ImportedCategory = "Imported";

    // PLACEHOLDER categories for Navin to edit.
    public static readonly IReadOnlyList<string> DefaultCategories =
    [
        "Electrical",
        "Plumbing",
        "Rigging",
        "Engines",
        "Electronics",
        "Hull",
        "Interior",
        "Safety",
        "Housekeeping",
        "Exterior",
        "Appliance",
        "Tender",
        "Miscellaneous",
        ImportedCategory,
    ];

    // App role values (RoleRules site names): whoever holds one can be assigned
    // tasks.
    public static readonly IReadOnlyList<string> DefaultAssignableRoles =
    [
        "owner",
        "editor",
        "crew",
    ];

    // The site shows crew dates in the boat's zone. Used until the system has
    // derived one from a GPS fix.
    public const string DefaultBoatTimeZone = "America/New_York";

    // Configuration replaces a default list rather than adding to it, so an
    // empty bound list means "use the defaults".
    public List<string> Categories { get; set; } = [];

    public List<string> AssignableRoles { get; set; } = [];

    // The two maintenance settings sit in their own section and bind here by
    // name (RemindDays).
    public const string MaintenanceSectionName =
        NashaOptions.SectionName + ":Maintenance";

    public const int DefaultRemindDays = 14;

    public const int MaxRemindDays = 90;

    // The "remind me before" days of a job that sets none.
    public int RemindDays { get; set; } = DefaultRemindDays;

    // A stored list keeps "Imported", so projects from the sheet import stay
    // valid whatever the owner removes.
    public IReadOnlyList<string> EffectiveCategories =>
        Categories.Count == 0 ? DefaultCategories
        : Categories.Contains(
            ImportedCategory,
            StringComparer.OrdinalIgnoreCase
        )
            ? Categories
        : [.. Categories, ImportedCategory];

    public IReadOnlyList<string> EffectiveAssignableRoles =>
        AssignableRoles.Count > 0 ? AssignableRoles : DefaultAssignableRoles;

    // An IANA time zone id, set by the system from the last GPS fix a process
    // run handled.
    public string BoatTimeZone { get; set; } = DefaultBoatTimeZone;

    // The projects page's section sizes (the values are owned by logbook
    // section 9).
    public int PlannedPageSize { get; set; } = DefaultPageSize;

    public int CompletedPageSize { get; set; } = DefaultPageSize;

    // The most Blocked, Active or High-priority projects one response carries;
    // a section past it gets a cursor.
    public int OpenSectionLimit { get; set; } = 200;

    // The largest `limit` a caller may ask for; a larger one is cut to this.
    public int MaxPageSize { get; set; } = 100;

    // Notes a project's detail carries before "Show older notes".
    public int LatestNotes { get; set; } = DefaultLatestNotes;

    public const int DefaultLatestNotes = 5;

    public const int MinLatestNotes = 5;

    public const int MaxLatestNotes = 100;

    public const int DefaultPageSize = 10;
    public const int HardMaxPageSize = 1000;

    public const int MaxSectionPageSize = 100;

    public const int MinLimit = 10;

    // First-page size for a section, and the default for "load more" of it.
    public int PageSizeFor(ProjectSection section) =>
        section switch
        {
            ProjectSection.Planned => PlannedPageSize,
            ProjectSection.Completed => CompletedPageSize,
            _ => OpenSectionLimit,
        };

    // The same for a view of the single pane; a tile of open work carries every
    // project up to the limit.
    public int PageSizeFor(ProjectView view) =>
        view switch
        {
            ProjectView.Open or ProjectView.All or ProjectView.Planned =>
                PlannedPageSize,
            ProjectView.Completed or ProjectView.Cancelled => CompletedPageSize,
            _ => OpenSectionLimit,
        };
}

public sealed class LogbookOptionsValidator : IValidateOptions<LogbookOptions>
{
    public ValidateOptionsResult Validate(string? name, LogbookOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        List<string> failures = new();
        IReadOnlyList<string> categories = options.EffectiveCategories;
        if (
            categories.Any(string.IsNullOrWhiteSpace)
            || categories.Distinct(StringComparer.OrdinalIgnoreCase).Count()
                != categories.Count
        )
        {
            failures.Add(
                $"{LogbookOptions.SectionName}:Categories must be non-empty and unique."
            );
        }

        IReadOnlyList<string> roles = options.EffectiveAssignableRoles;
        if (roles.Any(string.IsNullOrEmpty))
        {
            failures.Add("Pick at least one role who can be assigned tasks.");
        }
        else if (
            roles.Any(role => !RoleRules.TryParseSiteRoleName(role, out _))
            || roles.Distinct(StringComparer.Ordinal).Count() != roles.Count
        )
        {
            failures.Add(
                $"{LogbookOptions.SectionName}:AssignableRoles must be distinct app role values ({string.Join(", ", RoleRules.SiteRoleNames)})."
            );
        }

        if (!IsIanaTimeZone(options.BoatTimeZone))
        {
            failures.Add(
                $"{LogbookOptions.SectionName}:BoatTimeZone must be an IANA time zone id such as {LogbookOptions.DefaultBoatTimeZone}."
            );
        }

        // The ranges are the catalog's: sections 1 to 100, the two limits 10 to
        // 1000.
        AddPageSizeFailure(
            failures,
            nameof(LogbookOptions.PlannedPageSize),
            options.PlannedPageSize,
            Math.Min(options.MaxPageSize, LogbookOptions.MaxSectionPageSize)
        );
        AddPageSizeFailure(
            failures,
            nameof(LogbookOptions.CompletedPageSize),
            options.CompletedPageSize,
            Math.Min(options.MaxPageSize, LogbookOptions.MaxSectionPageSize)
        );
        AddPageSizeFailure(
            failures,
            nameof(LogbookOptions.MaxPageSize),
            options.MaxPageSize,
            LogbookOptions.HardMaxPageSize,
            LogbookOptions.MinLimit
        );
        AddPageSizeFailure(
            failures,
            nameof(LogbookOptions.OpenSectionLimit),
            options.OpenSectionLimit,
            LogbookOptions.HardMaxPageSize,
            LogbookOptions.MinLimit
        );

        AddPageSizeFailure(
            failures,
            nameof(LogbookOptions.LatestNotes),
            options.LatestNotes,
            LogbookOptions.MaxLatestNotes,
            LogbookOptions.MinLatestNotes
        );

        if (options.RemindDays is < 1 or > LogbookOptions.MaxRemindDays)
        {
            failures.Add(
                $"{LogbookOptions.MaintenanceSectionName}:RemindDays must be from 1 to {LogbookOptions.MaxRemindDays}."
            );
        }

        return failures.Count == 0
            ? ValidateOptionsResult.Success
            : ValidateOptionsResult.Fail(failures);
    }

    private static void AddPageSizeFailure(
        List<string> failures,
        string name,
        int value,
        int max,
        int min = 1
    )
    {
        if (value < min || value > max)
        {
            failures.Add(
                $"{LogbookOptions.SectionName}:{name} must be from {min} to {max}."
            );
        }
    }

    // The site formats with the IANA id, so a Windows id such as "Eastern
    // Standard Time" is refused even where .NET finds it.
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
