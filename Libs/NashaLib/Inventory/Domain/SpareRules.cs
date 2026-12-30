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

public static class SpareRules
{
    // Exactly at the minimum is not low; a minimum of 0 is never low.
    public static bool IsLow(Spare spare)
    {
        ArgumentNullException.ThrowIfNull(spare);
        return spare.Minimum > 0 && spare.OnHand < spare.Minimum;
    }

    public static bool IsToBuy(Spare spare) => spare.ToBuy || IsLow(spare);

    public static bool IsRecentlyUsed(Spare spare, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(spare);
        return spare.LastUsedAt is { } usedAt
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

    public static SparePage Page(
        IReadOnlyList<Spare> spares,
        SpareView view,
        string? query,
        DateTimeOffset now
    )
    {
        ArgumentNullException.ThrowIfNull(spares);
        List<Spare> sorted = spares
            .OrderBy(spare => spare.Name, StringComparer.OrdinalIgnoreCase)
            .ThenBy(spare => spare.Id, StringComparer.Ordinal)
            .ToList();
        List<Spare> items = sorted
            .Where(spare => InView(spare, view, now) && Matches(spare, query))
            .ToList();
        List<string> locations = sorted
            .Select(spare => spare.Location)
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
        return errors.Count == 0 ? Result.Success() : Error.Validation(errors);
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
