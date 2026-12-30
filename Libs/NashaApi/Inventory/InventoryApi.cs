/*
 * Module Name
 *
 *      InventoryApi.cs
 *
 * Reference
 *
 *      docs/architecture/inventory/inventory.md section 4
 *      docs/architecture/inventory/inventory.md section 5
 *      docs/architecture/inventory/inventory.md section 6
 *      docs/architecture/inventory/inventory.md section 8
 *
 * Abstract
 *
 *      The five inventory operations, independent of the host. Each checks the
 *      vessel and the Logbook area (Crew, Lookout, Editor and Owner read;
 *      Editor and Owner add, edit, delete and change a count), calls
 *      IInventoryStore, then appends to IAuditLog once after the write. Every refusal is a 404.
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
using NashaLib.People;

namespace NashaApi.Apis;

public sealed class InventoryApi(
    IInventoryStore store,
    IAuditLog auditLog,
    IPeopleDirectory directory,
    RoleGuard roleGuard,
    IOptionsMonitor<LogbookOptions> options,
    TimeProvider timeProvider
)
{
    private const string SpareTarget = "spare";

    // Same bound as the logbook's audit append: it outlives a caller who
    // disconnects after the write, but never hangs a request.
    private static readonly TimeSpan _auditTimeout = TimeSpan.FromSeconds(30);

    // Vessel first, then the Logbook area. Anything refused is a 404, never a
    // 403 (design section 4).
    public Result CheckAccess(
        NashaPrincipal principal,
        string vesselId,
        bool edit
    )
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
            edit
                ? AreaRules.EditRole(Area.Logbook)
                : AreaRules.ReadRole(Area.Logbook)
        );
        return area.IsSuccess ? Result.Success() : NoSuchVessel();
    }

    public async Task<Result<InventoryResponse>> ListAsync(
        NashaPrincipal principal,
        string vesselId,
        string? view,
        string? query,
        CancellationToken cancellationToken
    )
    {
        Result access = CheckAccess(principal, vesselId, edit: false);
        if (access.IsFailure)
        {
            return access.Error;
        }

        if (!TryParseView(view, out SpareView parsed))
        {
            return Error.Validation(
                InventoryRoutes.ViewParameter,
                "The view must be All, LowStock, ToBuy or RecentlyUsed."
            );
        }

        IReadOnlyList<Spare> spares = await store.ListAsync(
            vesselId,
            cancellationToken
        );
        SparePage page = SpareRules.Page(
            spares,
            parsed,
            query,
            timeProvider.GetUtcNow()
        );
        LogbookPeople people = await PeopleAsync(cancellationToken);
        return new InventoryResponse(
            new InventoryCounts(
                page.All,
                page.LowStock,
                page.ToBuy,
                page.RecentlyUsed
            ),
            page.Items.Select(spare => ToResponse(spare, people)).ToList(),
            page.ToBuyPanel.Select(spare => ToResponse(spare, people)).ToList(),
            page.Locations
        );
    }

    public async Task<Result<SpareResponse>> CreateAsync(
        NashaPrincipal principal,
        string vesselId,
        CreateSpareRequest request,
        CancellationToken cancellationToken
    )
    {
        Result access = CheckAccess(principal, vesselId, edit: true);
        if (access.IsFailure)
        {
            return access.Error;
        }

        if (request is null)
        {
            return MissingBody();
        }

        DateTimeOffset now = timeProvider.GetUtcNow();
        string actor = Actor(principal);
        Spare spare = new(
            LogbookIds.NewId(),
            vesselId,
            request.Name?.Trim() ?? string.Empty,
            request.Category,
            request.OnHand,
            request.Minimum,
            new AuditStamp(actor, now, actor, now)
        )
        {
            Location = Text(request.Location),
            PartNumber = Text(request.PartNumber),
            Fits = Text(request.Fits),
            Notes = Text(request.Notes),
            Critical = request.Critical,
            ToBuy = request.ToBuy,
        };
        Result valid = SpareRules.Validate(spare, Settings.EffectiveCategories);
        if (valid.IsFailure)
        {
            return valid.Error;
        }

        Result<Spare> created = await store.CreateAsync(
            spare,
            cancellationToken
        );
        if (created.IsFailure)
        {
            return created.Error;
        }

        await AppendAuditAsync(
            new AuditEntry(
                now,
                actor,
                vesselId,
                AuditActions.InventoryCreate,
                SpareTarget,
                spare.Id,
                ["name", "category", "onHand", "minimum"]
            )
        );
        return ToResponse(created.Value, await PeopleAsync(cancellationToken));
    }

    public async Task<Result<SpareResponse>> UpdateAsync(
        NashaPrincipal principal,
        string vesselId,
        string spareId,
        UpdateSpareRequest request,
        CancellationToken cancellationToken
    )
    {
        Result access = CheckAccess(principal, vesselId, edit: true);
        if (access.IsFailure)
        {
            return access.Error;
        }

        if (request is null)
        {
            return MissingBody();
        }

        DateTimeOffset now = timeProvider.GetUtcNow();
        string actor = Actor(principal);
        IReadOnlyList<string> categories = Settings.EffectiveCategories;
        Spare? before = null;
        Result<Spare> updated = await store.UpdateAsync(
            vesselId,
            spareId,
            current =>
            {
                before = current;
                Spare next = current with
                {
                    Name = request.Name?.Trim() ?? string.Empty,
                    Category = request.Category,
                    Minimum = request.Minimum,
                    Location = Text(request.Location),
                    PartNumber = Text(request.PartNumber),
                    Fits = Text(request.Fits),
                    Notes = Text(request.Notes),
                    Critical = request.Critical,
                    Stamp = current.Stamp with
                    {
                        UpdatedBy = actor,
                        UpdatedAt = now,
                    },
                };
                Result valid = SpareRules.Validate(next, categories);
                return valid.IsSuccess ? next : valid.Error;
            },
            cancellationToken
        );
        if (updated.IsFailure)
        {
            return updated.Error;
        }

        await AppendAuditAsync(
            new AuditEntry(
                now,
                actor,
                vesselId,
                AuditActions.InventoryUpdate,
                SpareTarget,
                spareId,
                ChangedFields(before, updated.Value)
            )
        );
        return ToResponse(updated.Value, await PeopleAsync(cancellationToken));
    }

    public async Task<Result> DeleteAsync(
        NashaPrincipal principal,
        string vesselId,
        string spareId,
        CancellationToken cancellationToken
    )
    {
        Result access = CheckAccess(principal, vesselId, edit: true);
        if (access.IsFailure)
        {
            return access;
        }

        Result deleted = await store.DeleteAsync(
            vesselId,
            spareId,
            cancellationToken
        );
        if (deleted.IsFailure)
        {
            return deleted;
        }

        await AppendAuditAsync(
            new AuditEntry(
                timeProvider.GetUtcNow(),
                Actor(principal),
                vesselId,
                AuditActions.InventoryDelete,
                SpareTarget,
                spareId,
                []
            )
        );
        return Result.Success();
    }

    public async Task<Result<SpareResponse>> UseAsync(
        NashaPrincipal principal,
        string vesselId,
        string spareId,
        UseSpareRequest request,
        CancellationToken cancellationToken
    )
    {
        Result access = CheckAccess(principal, vesselId, edit: true);
        if (access.IsFailure)
        {
            return access.Error;
        }

        if (request is null)
        {
            return MissingBody();
        }

        DateTimeOffset now = timeProvider.GetUtcNow();
        string actor = Actor(principal);
        Result<Spare> updated = await store.UpdateAsync(
            vesselId,
            spareId,
            current =>
                SpareRules.ApplyUse(
                    current,
                    request.Delta,
                    request.ToBuy,
                    actor,
                    now
                ),
            cancellationToken
        );
        if (updated.IsFailure)
        {
            return updated.Error;
        }

        List<string> fields = [];
        if (request.Delta is not null)
        {
            fields.Add("onHand");
        }

        if (request.ToBuy is not null)
        {
            fields.Add("toBuy");
        }

        await AppendAuditAsync(
            new AuditEntry(
                now,
                actor,
                vesselId,
                AuditActions.InventoryUse,
                SpareTarget,
                spareId,
                fields
            )
        );
        return ToResponse(updated.Value, await PeopleAsync(cancellationToken));
    }

    private LogbookOptions Settings => options.CurrentValue;

    // The directory call throws on an infrastructure failure (a 5xx), never a
    // made-up list.
    private async Task<LogbookPeople> PeopleAsync(
        CancellationToken cancellationToken
    ) =>
        LogbookPeople.From(
            await directory.ListAsync(cancellationToken),
            Settings
        );

    private static SpareResponse ToResponse(
        Spare spare,
        LogbookPeople people
    ) =>
        new(
            spare.Id,
            spare.Name,
            spare.Category,
            spare.OnHand,
            spare.Minimum,
            spare.Critical,
            spare.ToBuy,
            SpareRules.IsLow(spare),
            spare.Stamp.UpdatedAt,
            spare
                .Changes.Select(change => new SpareChangeResponse(
                    change.At,
                    people.NameOf(change.By),
                    change.Delta
                ))
                .ToList()
        )
        {
            Location = spare.Location,
            PartNumber = spare.PartNumber,
            Fits = spare.Fits,
            Notes = spare.Notes,
            LastUsedAt = spare.LastUsedAt,
        };

    private static bool TryParseView(string? view, out SpareView parsed)
    {
        parsed = SpareView.All;
        return string.IsNullOrEmpty(view)
            || (
                Enum.TryParse(view, ignoreCase: true, out parsed)
                && Enum.IsDefined(parsed)
            );
    }

    // Names of the descriptive fields that differ, never the values.
    private static List<string> ChangedFields(Spare? before, Spare after)
    {
        List<string> fields = [];
        if (before is null)
        {
            return fields;
        }

        Add(fields, "name", before.Name != after.Name);
        Add(fields, "category", before.Category != after.Category);
        Add(fields, "minimum", before.Minimum != after.Minimum);
        Add(fields, "location", before.Location != after.Location);
        Add(fields, "partNumber", before.PartNumber != after.PartNumber);
        Add(fields, "fits", before.Fits != after.Fits);
        Add(fields, "notes", before.Notes != after.Notes);
        Add(fields, "critical", before.Critical != after.Critical);
        return fields;
    }

    private static void Add(List<string> fields, string name, bool changed)
    {
        if (changed)
        {
            fields.Add(name);
        }
    }

    private static string? Text(string? text) =>
        string.IsNullOrWhiteSpace(text) ? null : text.Trim();

    private static string Actor(NashaPrincipal principal) =>
        principal.User?.Value
        ?? throw new InvalidOperationException(
            "A write reached the store without a signed-in actor."
        );

    private static Error NoSuchVessel() =>
        Error.NotFound("There is no such vessel.");

    private static Error MissingBody() =>
        Error.Validation("The request needs a body.");

    // The write has happened, so an entry that can't be written fails the
    // request (a 500) and is never swallowed. Not the request's token.
    private async Task AppendAuditAsync(AuditEntry entry)
    {
        using CancellationTokenSource timeout = new(
            _auditTimeout,
            timeProvider
        );
        await auditLog.AppendAsync(entry, timeout.Token);
    }
}
