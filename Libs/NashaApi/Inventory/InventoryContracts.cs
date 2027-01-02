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
using System.Text.Json.Serialization;
using NashaLib.Inventory;
using NashaLib.Logbook;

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

    // All (default), Spare, Tool or Equipment.
    public const string KindParameter = "kind";

    // The next part of the table, and how many rows a part holds.
    public const string CursorParameter = "cursor";

    public const string LimitParameter = "limit";

    // An item's photos, PDFs and links, as a note's: POST asks for an upload
    // slot (Editor, Owner), GET gives a read link (Crew and above; a receipt:
    // Money readers), DELETE removes the file (Editor, Owner).
    public const string Attachments =
        "vessels/{vesselId}/inventory/{spareId}/attachments";

    public const string Attachment =
        "vessels/{vesselId}/inventory/{spareId}/attachments/{attachmentId}";

    // POST after the browser has uploaded: the server checks the file.
    public const string AttachmentComplete =
        "vessels/{vesselId}/inventory/{spareId}/attachments/{attachmentId}/complete";

    // POST for a fresh upload link for a file still Pending.
    public const string AttachmentUpload =
        "vessels/{vesselId}/inventory/{spareId}/attachments/{attachmentId}/upload";
}

// The list route's query string, as sent.
public sealed record InventoryListQuery
{
    public string? View { get; init; }

    public string? Query { get; init; }

    public string? Kind { get; init; }

    public string? Cursor { get; init; }

    public string? Limit { get; init; }
}

// What the page needs in one answer.
public sealed record InventoryResponse(
    InventoryCounts Counts,
    IReadOnlyList<SpareResponse> Items,
    IReadOnlyList<SpareResponse> ToBuy,
    IReadOnlyList<string> Locations
)
{
    // Sum of every Tool's Paid: a number for Editor and Owner, null for
    // everyone else and when no Tool has a price.
    public decimal? ToolsSpent { get; init; }

    // Sum of every Equipment's Paid, with the same Money rules.
    public decimal? EquipmentSpent { get; init; }

    // The table's rows are one page: Total counts every row of the view and
    // search, NextCursor is null on the last page.
    public int Total { get; init; }

    public string? NextCursor { get; init; }
}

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

    public SpareKind Kind { get; init; }

    // Money area: null for anyone who cannot read it, whatever is stored.
    public decimal? Paid { get; init; }

    public DateTimeOffset? PurchasedAt { get; init; }

    // A receipt (IsMoney) and a file's Capture are left out or nulled as for a
    // note.
    public IReadOnlyList<NoteAttachmentResponse> Attachments { get; init; } =
    [];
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

    // Null or Spare for a spare. A Tool or Equipment takes Minimum 0 and Critical false
    // (400 on the field otherwise); Paid and PurchasedAt are for a Tool or Equipment only
    // and Money-area: refused (400) from a caller who cannot edit Money.
    public SpareKind? Kind { get; init; }

    public decimal? Paid { get; init; }

    public DateTimeOffset? PurchasedAt { get; init; }

    // Links only; files go through the upload routes.
    public IReadOnlyList<NoteLinkRequest>? Links { get; init; }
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

    // As on create. A list of links replaces the item's links (files stay);
    // null leaves them as they were.
    public SpareKind? Kind { get; init; }

    public decimal? Paid { get; init; }

    public DateTimeOffset? PurchasedAt { get; init; }

    // Set by the assistant tool when it leaves paid or purchasedAt out: the
    // stored value stays. Not part of the site's request.
    [JsonIgnore]
    public bool KeepPaid { get; init; }

    [JsonIgnore]
    public bool KeepPurchasedAt { get; init; }

    public IReadOnlyList<NoteLinkRequest>? Links { get; init; }
}

// Delta is a non-zero whole number: the count changes by it, never below 0
// (400 on `delta`). "Bought" is a positive Delta with ToBuy false.
public sealed record UseSpareRequest
{
    public int? Delta { get; init; }

    public bool? ToBuy { get; init; }
}

// The new Pending attachment and where to upload it (the note's upload answer
// without an etag: an item has none).
public sealed record UploadSpareAttachmentResponse(
    NoteAttachmentResponse Attachment,
    UploadGrantResponse Upload
);

public sealed record UploadSpareAttachmentCommand(
    string VesselId,
    string SpareId,
    UploadAttachmentRequest Request
);

public sealed record SpareAttachmentRef(
    string VesselId,
    string SpareId,
    string AttachmentId
);
