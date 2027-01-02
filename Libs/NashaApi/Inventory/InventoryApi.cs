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
 *      IInventoryStore, then appends to IAuditLog once after the write. Every
 *      refusal is a 404. A Tool's or Equipment's price and date are Money-area data.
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
    InventoryFiles files,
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

    public Task<Result<InventoryResponse>> ListAsync(
        NashaPrincipal principal,
        string vesselId,
        string? view,
        string? query,
        CancellationToken cancellationToken
    ) => ListAsync(principal, vesselId, view, query, null, cancellationToken);

    public Task<Result<InventoryResponse>> ListAsync(
        NashaPrincipal principal,
        string vesselId,
        string? view,
        string? query,
        string? kind,
        CancellationToken cancellationToken
    ) =>
        ListAsync(
            principal,
            vesselId,
            new InventoryListQuery
            {
                View = view,
                Query = query,
                Kind = kind,
            },
            cancellationToken
        );

    // `kind` (All, Spare, Tool or Equipment) narrows the list, the counts and the To buy
    // panel; Tools spent is over every Tool. Items is one page of the name
    // order; the counts, To buy, locations and Tools spent are never paged.
    public async Task<Result<InventoryResponse>> ListAsync(
        NashaPrincipal principal,
        string vesselId,
        InventoryListQuery request,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(request);
        Result access = CheckAccess(principal, vesselId, edit: false);
        if (access.IsFailure)
        {
            return access.Error;
        }

        if (!TryParseView(request.View, out SpareView parsed))
        {
            return Error.Validation(
                InventoryRoutes.ViewParameter,
                "The view must be All, LowStock, ToBuy or RecentlyUsed."
            );
        }

        if (!TryParseKind(request.Kind, out SpareKindFilter kindFilter))
        {
            return Error.Validation(
                InventoryRoutes.KindParameter,
                "The kind must be All, Spare, Tool or Equipment."
            );
        }

        Result<int> limit = ParseLimit(request.Limit);
        if (limit.IsFailure)
        {
            return limit.Error;
        }

        InventoryScope scope = InventoryScope.Of(
            parsed,
            kindFilter,
            request.Query
        );
        SparePosition? after = null;
        if (!string.IsNullOrEmpty(request.Cursor))
        {
            Result<SparePosition> decoded = InventoryCursor.Decode(
                request.Cursor,
                vesselId,
                scope
            );
            if (decoded.IsFailure)
            {
                return decoded.Error;
            }

            after = decoded.Value;
        }

        IReadOnlySet<Role> roles = roleGuard.GetEffectiveRoles(principal);
        IReadOnlyList<Spare> spares = await store.ListAsync(
            vesselId,
            cancellationToken
        );
        SparePage page = SpareRules.Page(
            spares,
            new SpareFilter(parsed, request.Query) { Kind = kindFilter },
            timeProvider.GetUtcNow()
        );
        SpareSlice slice = SpareRules.Slice(page.Items, after, limit.Value);
        LogbookPeople people = await PeopleAsync(cancellationToken);
        return new InventoryResponse(
            new InventoryCounts(
                page.All,
                page.LowStock,
                page.ToBuy,
                page.RecentlyUsed
            ),
            slice
                .Items.Select(spare => ToResponse(spare, roles, people))
                .ToList(),
            page.ToBuyPanel.Select(spare => ToResponse(spare, roles, people))
                .ToList(),
            page.Locations
        )
        {
            ToolsSpent = AreaRules.CanRead(roles, Area.Money)
                ? SpareRules.ToolsSpent(spares)
                : null,
            EquipmentSpent = AreaRules.CanRead(roles, Area.Money)
                ? SpareRules.EquipmentSpent(spares)
                : null,
            Total = page.Items.Count,
            NextCursor = slice.Next is null
                ? null
                : InventoryCursor.Encode(vesselId, scope, slice.Next),
        };
    }

    // Absent is the default page; a larger number is cut to the most.
    private static Result<int> ParseLimit(string? limit)
    {
        if (string.IsNullOrEmpty(limit))
        {
            return SpareLimits.DefaultPage;
        }

        return
            int.TryParse(
                limit,
                System.Globalization.NumberStyles.None,
                System.Globalization.CultureInfo.InvariantCulture,
                out int asked
            )
            && asked >= 1
            ? Math.Min(asked, SpareLimits.MaxPage)
            : Error.Validation(
                InventoryRoutes.LimitParameter,
                "The limit must be a whole number of 1 or more."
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

        IReadOnlySet<Role> roles = roleGuard.GetEffectiveRoles(principal);
        Result money = LogbookRules.CheckMoneyEdit(
            request.Paid is not null || request.PurchasedAt is not null,
            roles
        );
        if (money.IsFailure)
        {
            return money.Error;
        }

        Result<IReadOnlyList<NoteAttachment>> links = NoteLinks.Build(
            LogbookApi.ToInputs(request.Links),
            otherAttachments: 0
        );
        if (links.IsFailure)
        {
            return links.Error;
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
            Kind = request.Kind ?? SpareKind.Spare,
            Paid = request.Paid,
            PurchasedAt = request.PurchasedAt,
            Attachments = links.Value,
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
                CreatedFields(request)
            )
        );
        return ToResponse(
            created.Value,
            roles,
            await PeopleAsync(cancellationToken)
        );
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

        IReadOnlySet<Role> roles = roleGuard.GetEffectiveRoles(principal);
        bool carriesMoney =
            request.Paid is not null || request.PurchasedAt is not null;
        Result money = LogbookRules.CheckMoneyEdit(carriesMoney, roles);
        if (money.IsFailure)
        {
            return money.Error;
        }

        // Someone who cannot edit Money keeps the stored price and date.
        bool canEditMoney = AreaRules.CanEdit(roles, Area.Money);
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
                IReadOnlyList<NoteAttachment> attachments = current.Attachments;
                if (request.Links is not null)
                {
                    List<NoteAttachment> files = current
                        .Attachments.Where(attachment =>
                            !NoteLinks.IsLink(attachment.Kind)
                        )
                        .ToList();
                    Result<IReadOnlyList<NoteAttachment>> links =
                        NoteLinks.Build(
                            LogbookApi.ToInputs(request.Links),
                            files.Count
                        );
                    if (links.IsFailure)
                    {
                        return links.Error;
                    }

                    attachments = [.. files, .. links.Value];
                }

                Spare next = current with
                {
                    Kind = request.Kind ?? current.Kind,
                    Paid =
                        canEditMoney && !request.KeepPaid
                            ? request.Paid
                            : current.Paid,
                    PurchasedAt =
                        canEditMoney && !request.KeepPurchasedAt
                            ? request.PurchasedAt
                            : current.PurchasedAt,
                    Attachments = attachments,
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
        return ToResponse(
            updated.Value,
            roles,
            await PeopleAsync(cancellationToken)
        );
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

        await files.DeleteAsync(vesselId, spareId, cancellationToken);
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
        return ToResponse(
            updated.Value,
            roleGuard.GetEffectiveRoles(principal),
            await PeopleAsync(cancellationToken)
        );
    }

    // The one place a stored spare becomes a response; the file routes
    // (InventoryMediaApi) call it with the caller's roles.
    public async Task<SpareResponse> ToResponseAsync(
        Spare spare,
        IReadOnlySet<Role> roles,
        CancellationToken cancellationToken
    ) => ToResponse(spare, roles, await PeopleAsync(cancellationToken));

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
        IReadOnlySet<Role> roles,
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
            Kind = spare.Kind,
            Paid = AreaRules.CanRead(roles, Area.Money) ? spare.Paid : null,
            PurchasedAt = AreaRules.CanRead(roles, Area.Money)
                ? spare.PurchasedAt
                : null,
            Attachments = VisibleAttachments(spare, roles)
                .Select(attachment => LogbookApi.ToResponse(attachment, roles))
                .ToList(),
        };

    // A receipt only for those who can read Money.
    private static IEnumerable<NoteAttachment> VisibleAttachments(
        Spare spare,
        IReadOnlySet<Role> roles
    ) =>
        AreaRules.CanRead(roles, Area.Money)
            ? spare.Attachments
            : spare.Attachments.Where(attachment => !attachment.IsMoney);

    private static bool TryParseKind(string? kind, out SpareKindFilter parsed)
    {
        parsed = SpareKindFilter.All;
        return string.IsNullOrEmpty(kind)
            || (
                Enum.TryParse(kind, ignoreCase: true, out parsed)
                && Enum.IsDefined(parsed)
            );
    }

    private static List<string> CreatedFields(CreateSpareRequest request)
    {
        List<string> fields = ["name", "category", "onHand", "minimum"];
        Add(fields, "kind", request.Kind is not null);
        Add(fields, "paid", request.Paid is not null);
        Add(fields, "purchasedAt", request.PurchasedAt is not null);
        Add(fields, "links", request.Links is { Count: > 0 });
        return fields;
    }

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
        Add(fields, "kind", before.Kind != after.Kind);
        Add(fields, "paid", before.Paid != after.Paid);
        Add(fields, "purchasedAt", before.PurchasedAt != after.PurchasedAt);
        Add(fields, "links", !LinksOf(before).SequenceEqual(LinksOf(after)));
        return fields;
    }

    private static IEnumerable<NoteAttachment> LinksOf(Spare spare) =>
        spare.Attachments.Where(attachment =>
            NoteLinks.IsLink(attachment.Kind)
        );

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
