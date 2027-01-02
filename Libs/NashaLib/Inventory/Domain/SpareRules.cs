/*
 * Module Name
 *
 *      SpareRules.cs
 *
 * Reference
 *
 *      docs/architecture/inventory/inventory.md section 2
 *      docs/architecture/inventory/inventory.md section 5
 *      docs/architecture/inventory/inventory.md section 9
 *
 * Abstract
 *
 *      The inventory rules as plain functions with no I/O: low stock, to buy,
 *      recently used, applying a change to the count, validation and the
 *      page answer. The clock is passed in.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.Linq;
using NashaLib.Common;
using NashaLib.Logbook;

namespace NashaLib.Inventory;

// Every count is over the whole list; Items is narrowed by view and search.
public sealed record SparePage(
    int All,
    int LowStock,
    int ToBuy,
    int RecentlyUsed,
    IReadOnlyList<Spare> Items,
    IReadOnlyList<Spare> ToBuyPanel,
    IReadOnlyList<string> Locations
);

// The list's filters: the card, the search text and the kind switch.
public sealed record SpareFilter(SpareView View, string? Query)
{
    public SpareKindFilter Kind { get; init; }
}

// A place in the list's order (name, then id), never an offset.
public sealed record SparePosition(string Name, string Id);

// One part of the ordered list; Next is the place after the last item, or
// null when there is no more.
public sealed record SpareSlice(
    IReadOnlyList<Spare> Items,
    SparePosition? Next
);

public static class SpareRules
{
    // `ordered` is Page's Items. Items strictly after `after` are taken, so an
    // item added, changed or deleted between pages cannot repeat or skip one.
    public static SpareSlice Slice(
        IReadOnlyList<Spare> ordered,
        SparePosition? after,
        int limit
    )
    {
        ArgumentNullException.ThrowIfNull(ordered);
        ArgumentOutOfRangeException.ThrowIfLessThan(limit, 1);
        List<Spare> rest = after is null
            ? [.. ordered]
            : ordered.Where(spare => IsAfter(spare, after)).ToList();
        List<Spare> taken = rest.Take(limit).ToList();
        SparePosition? next =
            rest.Count > limit
                ? new SparePosition(taken[^1].Name, taken[^1].Id)
                : null;
        return new SpareSlice(taken, next);
    }

    private static bool IsAfter(Spare spare, SparePosition after)
    {
        int byName = StringComparer.OrdinalIgnoreCase.Compare(
            spare.Name,
            after.Name
        );
        return byName > 0
            || (
                byName == 0
                && StringComparer.Ordinal.Compare(spare.Id, after.Id) > 0
            );
    }

    // Exactly at the minimum is not low; a minimum of 0 is never low, and a
    // Tool or Equipment is never low.
    public static bool IsLow(Spare spare)
    {
        ArgumentNullException.ThrowIfNull(spare);
        return spare.Kind == SpareKind.Spare
            && spare.Minimum > 0
            && spare.OnHand < spare.Minimum;
    }

    public static bool IsToBuy(Spare spare) => spare.ToBuy || IsLow(spare);

    public static bool IsRecentlyUsed(Spare spare, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(spare);
        return spare.Kind == SpareKind.Spare
            && spare.LastUsedAt is { } usedAt
            && now - usedAt <= TimeSpan.FromDays(SpareLimits.RecentlyUsedDays);
    }

    public static bool InView(
        Spare spare,
        SpareView view,
        DateTimeOffset now
    ) =>
        view switch
        {
            SpareView.LowStock => IsLow(spare),
            SpareView.ToBuy => IsToBuy(spare),
            SpareView.RecentlyUsed => IsRecentlyUsed(spare, now),
            _ => true,
        };

    // Name, part number, fits and location, ignoring case; empty matches all.
    public static bool Matches(Spare spare, string? query)
    {
        ArgumentNullException.ThrowIfNull(spare);
        string text = query?.Trim() ?? string.Empty;
        return text.Length == 0
            || new[]
            {
                spare.Name,
                spare.PartNumber,
                spare.Fits,
                spare.Location,
            }.Any(field =>
                field?.Contains(text, StringComparison.OrdinalIgnoreCase)
                == true
            );
    }

    public static bool InKind(Spare spare, SpareKindFilter kind) =>
        kind switch
        {
            SpareKindFilter.Spare => spare.Kind == SpareKind.Spare,
            SpareKindFilter.Tool => spare.Kind == SpareKind.Tool,
            SpareKindFilter.Equipment => spare.Kind == SpareKind.Equipment,
            _ => true,
        };

    // Sum of every Tool's price; null when no Tool has one.
    public static decimal? ToolsSpent(IReadOnlyList<Spare> spares) =>
        SpentOn(spares, SpareKind.Tool);

    // Sum of every Equipment's price; null when none has one.
    public static decimal? EquipmentSpent(IReadOnlyList<Spare> spares) =>
        SpentOn(spares, SpareKind.Equipment);

    private static decimal? SpentOn(IReadOnlyList<Spare> spares, SpareKind kind)
    {
        ArgumentNullException.ThrowIfNull(spares);
        List<decimal> prices = spares
            .Where(spare => spare.Kind == kind)
            .Select(spare => spare.Paid)
            .OfType<decimal>()
            .ToList();
        return prices.Count == 0 ? null : prices.Sum();
    }

    public static SparePage Page(
        IReadOnlyList<Spare> spares,
        SpareView view,
        string? query,
        DateTimeOffset now
    ) => Page(spares, new SpareFilter(view, query), now);

    // The kind narrows the list, the counts and the To buy panel alike;
    // locations stay those of every item.
    public static SparePage Page(
        IReadOnlyList<Spare> spares,
        SpareFilter filter,
        DateTimeOffset now
    )
    {
        ArgumentNullException.ThrowIfNull(spares);
        ArgumentNullException.ThrowIfNull(filter);
        SpareView view = filter.View;
        string? query = filter.Query;
        List<Spare> all = spares
            .OrderBy(spare => spare.Name, StringComparer.OrdinalIgnoreCase)
            .ThenBy(spare => spare.Id, StringComparer.Ordinal)
            .ToList();
        List<Spare> sorted = all.Where(spare => InKind(spare, filter.Kind))
            .ToList();
        List<Spare> items = sorted
            .Where(spare => InView(spare, view, now) && Matches(spare, query))
            .ToList();
        List<string> locations = all.Select(spare => spare.Location)
            .OfType<string>()
            .Where(location => location.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Order(StringComparer.OrdinalIgnoreCase)
            .ToList();
        return new SparePage(
            sorted.Count,
            sorted.Count(IsLow),
            sorted.Count(IsToBuy),
            sorted.Count(spare => IsRecentlyUsed(spare, now)),
            items,
            sorted.Where(IsToBuy).Take(SpareLimits.ToBuyPanel).ToList(),
            locations
        );
    }

    // `delta` and `toBuy` are the request's; at least one is needed. The count
    // never goes below 0. Runs inside the store's retry, so no I/O.
    public static Result<Spare> ApplyUse(
        Spare spare,
        int? delta,
        bool? toBuy,
        string by,
        DateTimeOffset now
    )
    {
        ArgumentNullException.ThrowIfNull(spare);
        ArgumentException.ThrowIfNullOrEmpty(by);

        if (delta is null && toBuy is null)
        {
            return Error.Validation(
                "delta",
                "Give an amount to change by, or the To buy flag."
            );
        }

        Spare next = spare with
        {
            ToBuy = toBuy ?? spare.ToBuy,
            Stamp = spare.Stamp with { UpdatedBy = by, UpdatedAt = now },
        };
        if (delta is not { } change)
        {
            return next;
        }

        Error? refusal = CheckDelta(spare.OnHand, change);
        if (refusal is not null)
        {
            return refusal;
        }

        List<SpareChange> changes = [new(now, by, change), .. spare.Changes];
        return next with
        {
            OnHand = spare.OnHand + change,
            LastUsedAt = change < 0 ? now : spare.LastUsedAt,
            Changes = changes.Take(SpareLimits.MaxChanges).ToList(),
        };
    }

    private static Error? CheckDelta(int onHand, int delta)
    {
        // Not Math.Abs: it throws for int.MinValue.
        if (
            delta == 0
            || delta > SpareLimits.MaxQuantity
            || delta < -SpareLimits.MaxQuantity
        )
        {
            return Error.Validation(
                "delta",
                "The change must be a whole number from 1 to "
                    + $"{SpareLimits.MaxQuantity}, up or down."
            );
        }

        if (onHand + delta < 0)
        {
            return Error.Validation("delta", $"Only {onHand} on hand.");
        }

        return onHand + delta > SpareLimits.MaxQuantity
            ? Error.Validation(
                "delta",
                $"At most {SpareLimits.MaxQuantity} can be on hand."
            )
            : null;
    }

    // A built spare against the limits and the logbook's categories.
    public static Result Validate(
        Spare spare,
        IReadOnlyCollection<string> categories
    )
    {
        ArgumentNullException.ThrowIfNull(spare);
        ArgumentNullException.ThrowIfNull(categories);

        Dictionary<string, string[]> errors = new(StringComparer.Ordinal);
        if (spare.Name.Length == 0 || spare.Name.Length > SpareLimits.MaxName)
        {
            errors["name"] =
            [
                "The name is needed, at most "
                    + $"{SpareLimits.MaxName} characters.",
            ];
        }

        if (!categories.Contains(spare.Category, StringComparer.Ordinal))
        {
            errors["category"] =
            [
                "Choose one of the categories in the logbook settings.",
            ];
        }

        TooLong(errors, "location", spare.Location, SpareLimits.MaxLocation);
        TooLong(
            errors,
            "partNumber",
            spare.PartNumber,
            SpareLimits.MaxPartNumber
        );
        TooLong(errors, "fits", spare.Fits, SpareLimits.MaxFits);
        TooLong(errors, "notes", spare.Notes, SpareLimits.MaxNotes);
        Quantity(errors, "onHand", spare.OnHand);
        Quantity(errors, "minimum", spare.Minimum);
        KindRules(errors, spare);
        Result files = LogbookRules.ValidateAttachments(spare.Attachments);
        if (files.IsFailure)
        {
            errors["attachments"] = [files.Error.Message];
        }

        return errors.Count == 0 ? Result.Success() : Error.Validation(errors);
    }

    // A Tool or Equipment has no minimum and is not critical; only those two
    // have a price.
    private static void KindRules(
        Dictionary<string, string[]> errors,
        Spare spare
    )
    {
        if (spare.Kind != SpareKind.Spare)
        {
            string kind = spare.Kind == SpareKind.Tool ? "A tool" : "Equipment";
            if (spare.Minimum != 0)
            {
                errors["minimum"] = [$"{kind} has no minimum: use 0."];
            }

            if (spare.Critical)
            {
                errors["critical"] = [$"{kind} cannot be a critical spare."];
            }

            if (
                spare.Paid is { } paid
                && (
                    paid < 0
                    || paid > SpareLimits.MaxPaid
                    || decimal.Round(paid, 2) != paid
                )
            )
            {
                errors["paid"] =
                [
                    "The price must be from 0 to "
                        + $"{SpareLimits.MaxPaid}, with two decimals at most.",
                ];
            }

            return;
        }

        if (spare.Paid is not null)
        {
            errors["paid"] = ["Only a tool or equipment has a price."];
        }

        if (spare.PurchasedAt is not null)
        {
            errors["purchasedAt"] =
            [
                "Only a tool or equipment has a purchase date.",
            ];
        }
    }

    private static void TooLong(
        Dictionary<string, string[]> errors,
        string field,
        string? text,
        int max
    )
    {
        if ((text?.Length ?? 0) > max)
        {
            errors[field] = [$"This can be at most {max} characters."];
        }
    }

    private static void Quantity(
        Dictionary<string, string[]> errors,
        string field,
        int value
    )
    {
        if (value is < 0 or > SpareLimits.MaxQuantity)
        {
            errors[field] =
            [
                "This must be a whole number from 0 to "
                    + $"{SpareLimits.MaxQuantity}.",
            ];
        }
    }
}
