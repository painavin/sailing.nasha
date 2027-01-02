/*
 * Module Name
 *
 *      MoneyApi.cs
 *
 * Reference
 *
 *      docs/architecture/logbook/money-card.md section 3
 *      docs/architecture/logbook/money-card.md section 4
 *      docs/architecture/logbook/money-card.md section 6
 *
 * Abstract
 *
 *      The Money card's read, independent of the host. It checks the vessel
 *      and the Money area (Editor and Owner; every refusal is a 404), reads
 *      the counted items of the area, and adds them up with MoneyRules.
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
using Microsoft.Extensions.Options;
using NashaApi.Helpers;
using NashaLib.Common;
using NashaLib.Inventory;
using NashaLib.Logbook;

namespace NashaApi.Apis;

public sealed class MoneyApi(
    ILogbookStore logbook,
    INoteCostSource noteCosts,
    IInventoryStore inventory,
    RoleGuard roleGuard,
    IOptionsMonitor<LogbookOptions> options,
    TimeProvider timeProvider
)
{
    // Vessel first, then the Money area. Anything refused is a 404, never a
    // 403 (design section 4).
    public Result CheckAccess(NashaPrincipal principal, string vesselId)
    {
        ArgumentNullException.ThrowIfNull(principal);

        if (!Vessels.IsKnown(vesselId))
        {
            return NoSuchVessel();
        }

        Result<IReadOnlySet<Role>> vessel = roleGuard.RequireRole(
            principal,
            Vessels.ReadRole(vesselId)
        );
        if (vessel.IsFailure)
        {
            return NoSuchVessel();
        }

        Result<IReadOnlySet<Role>> area = roleGuard.RequireRole(
            principal,
            AreaRules.ReadRole(Area.Money)
        );
        return area.IsSuccess ? Result.Success() : NoSuchVessel();
    }

    public async Task<Result<MoneyResponse>> GetAsync(
        NashaPrincipal principal,
        string vesselId,
        MoneyQuery query,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(query);

        Result access = CheckAccess(principal, vesselId);
        if (access.IsFailure)
        {
            return access.Error;
        }

        Result<MoneyArea> area = MoneyRules.ParseArea(query.Area);
        Result<MoneyPeriod> period = MoneyRules.ParsePeriod(query.Period);
        Result<MoneyGroup> group = MoneyRules.ParseGroup(query.Group);
        if (area.IsFailure || period.IsFailure || group.IsFailure)
        {
            return (
                area.IsFailure ? area.Error
                : period.IsFailure ? period.Error
                : group.Error
            )!;
        }

        Result fits = MoneyRules.FitsArea(area.Value, group.Value);
        if (fits.IsFailure)
        {
            return fits.Error;
        }

        IReadOnlyList<MoneyItem> items =
            area.Value == MoneyArea.Inventory
                ? await InventoryItemsAsync(vesselId, cancellationToken)
                : await NoteItemsAsync(vesselId, area.Value, cancellationToken);
        Result<MoneyAnswer> answer = MoneyRules.Answer(
            items,
            area.Value,
            period.Value,
            group.Value,
            timeProvider.GetUtcNow(),
            TimeZoneInfo.FindSystemTimeZoneById(
                options.CurrentValue.BoatTimeZone
            )
        );
        return answer.IsSuccess ? ToResponse(answer.Value) : answer.Error;
    }

    // A Cancelled project or job (a skipped job is stored so) is not counted;
    // a note's cost is dated by the note.
    private async Task<IReadOnlyList<MoneyItem>> NoteItemsAsync(
        string vesselId,
        MoneyArea area,
        CancellationToken cancellationToken
    )
    {
        ProjectKind kind =
            area == MoneyArea.Maintenance
                ? ProjectKind.Maintenance
                : ProjectKind.Project;
        Task<IReadOnlyList<Versioned<Project>>> projectsRead =
            logbook.ListProjectsAsync(
                vesselId,
                ProjectFilter.Any with
                {
                    Kind = kind,
                },
                cancellationToken
            );
        Task<IReadOnlyList<NoteCost>> costsRead = noteCosts.ListNoteCostsAsync(
            vesselId,
            kind,
            cancellationToken
        );
        List<Project> projects =
        [
            .. (await projectsRead)
                .Select(versioned => versioned.Value)
                .Where(project => project.Status != ProjectStatus.Cancelled),
        ];
        Dictionary<string, Project> byId = projects.ToDictionary(
            project => project.Id,
            StringComparer.Ordinal
        );
        Dictionary<string, string> seriesLabels = SeriesLabels(projects);
        return
        [
            .. (await costsRead)
                .Where(cost => byId.ContainsKey(cost.ProjectId))
                .Select(cost =>
                {
                    Project project = byId[cost.ProjectId];
                    string? seriesId = project.Maintenance?.SeriesId;
                    return new MoneyItem(
                        cost.SpentOn ?? cost.RecordedAt,
                        cost.Cost,
                        project.Category
                    )
                    {
                        SeriesId = seriesId,
                        SeriesLabel =
                            seriesId is not null
                            && seriesLabels.TryGetValue(
                                seriesId,
                                out string? label
                            )
                                ? label
                                : null,
                    };
                }),
        ];
    }

    // The title of the newest job of each series, by when it was created.
    private static Dictionary<string, string> SeriesLabels(
        IEnumerable<Project> projects
    ) =>
        projects
            .Where(project => project.Maintenance is not null)
            .GroupBy(
                project => project.Maintenance!.SeriesId,
                StringComparer.Ordinal
            )
            .ToDictionary(
                group => group.Key,
                group =>
                    group
                        .OrderByDescending(project => project.Stamp.CreatedAt)
                        .ThenByDescending(
                            project => project.Id,
                            StringComparer.Ordinal
                        )
                        .First()
                        .Title,
                StringComparer.Ordinal
            );

    // Tools and Equipment with a price; a Spare carries no money.
    private async Task<IReadOnlyList<MoneyItem>> InventoryItemsAsync(
        string vesselId,
        CancellationToken cancellationToken
    ) =>
        [
            .. (await inventory.ListAsync(vesselId, cancellationToken))
                .Where(spare =>
                    spare.Kind is SpareKind.Tool or SpareKind.Equipment
                    && spare.Paid is not null
                )
                .Select(spare => new MoneyItem(
                    spare.PurchasedAt,
                    spare.Paid!.Value,
                    spare.Category
                )
                {
                    Kind = spare.Kind.ToString(),
                }),
        ];

    private static MoneyResponse ToResponse(MoneyAnswer answer) =>
        new(
            answer.Area,
            answer.Period,
            answer.Group,
            answer.Years,
            answer.Spent,
            [
                .. answer.Rows.Select(row => new MoneyRowResponse(
                    row.Key,
                    row.Label,
                    row.Spent,
                    row.Count
                )),
            ]
        );

    private static Error NoSuchVessel() =>
        Error.NotFound("There is no such vessel.");
}
