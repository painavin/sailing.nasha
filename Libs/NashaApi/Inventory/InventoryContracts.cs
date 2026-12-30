/*
 * Module Name
 *
 *      InventoryContracts.cs
 *
 * Reference
 *
 *      docs/architecture/inventory/inventory.md section 4
 *      docs/architecture/inventory/inventory.md section 5
 *
 * Abstract
 *
 *      The inventory API's routes, requests and responses. NashaWeb publishes
 *      them as OpenAPI, and the site's TypeScript types are generated from that
 *      document (never hand-written).
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using NashaLib.Inventory;

namespace NashaApi.Apis;

public static class InventoryRoutes
{
    // GET (Crew and above) and POST (Editor, Owner).
    public const string Spares = "vessels/{vesselId}/inventory";

    // PUT and DELETE (Editor, Owner).
    public const string Spare = "vessels/{vesselId}/inventory/{spareId}";

    // POST (Editor, Owner): change the count and/or the To buy flag.
    public const string Use = "vessels/{vesselId}/inventory/{spareId}/use";

    // The query-string names of GET Spares.
    public const string ViewParameter = "view";

    public const string QueryParameter = "q";
}

// What the page needs in one answer.
public sealed record InventoryResponse(
    InventoryCounts Counts,
    IReadOnlyList<SpareResponse> Items,
    IReadOnlyList<SpareResponse> ToBuy,
    IReadOnlyList<string> Locations
);

// Each view's count, never narrowed by the search text.
public sealed record InventoryCounts(
    int All,
    int LowStock,
    int ToBuy,
    int RecentlyUsed
);

public sealed record SpareResponse(
    string Id,
    string Name,
    string Category,
    int OnHand,
    int Minimum,
    bool Critical,
    bool ToBuy,
    bool Low,
    DateTimeOffset UpdatedAt,
    IReadOnlyList<SpareChangeResponse> Changes
)
{
    public string? Location { get; init; }

    public string? PartNumber { get; init; }

    public string? Fits { get; init; }

    public string? Notes { get; init; }

    public DateTimeOffset? LastUsedAt { get; init; }
}

// By is the person's display name, or null for someone who has left.
public sealed record SpareChangeResponse(
    DateTimeOffset At,
    string? By,
    int Delta
);

// Create. A new spare starts with OnHand; later counts change by `use`.
public sealed record CreateSpareRequest(
    string Name,
    string Category,
    int OnHand,
    int Minimum
)
{
    public string? Location { get; init; }

    public string? PartNumber { get; init; }

    public string? Fits { get; init; }

    public string? Notes { get; init; }

    public bool Critical { get; init; }

    // Flag it for the To buy list as it is created ("Add by hand").
    public bool ToBuy { get; init; }
}

// Edit: the descriptive fields only; never the count, the history or the
// To buy flag.
public sealed record UpdateSpareRequest(
    string Name,
    string Category,
    int Minimum
)
{
    public string? Location { get; init; }

    public string? PartNumber { get; init; }

    public string? Fits { get; init; }

    public string? Notes { get; init; }

    public bool Critical { get; init; }
}

// Delta is a non-zero whole number: the count changes by it, never below 0
// (400 on `delta`). "Bought" is a positive Delta with ToBuy false.
public sealed record UseSpareRequest
{
    public int? Delta { get; init; }

    public bool? ToBuy { get; init; }
}
