/*
 * Module Name
 *
 *      Spare.cs
 *
 * Reference
 *
 *      docs/architecture/inventory/inventory.md section 2
 *      docs/architecture/inventory/inventory.md section 3
 *      docs/architecture/inventory/inventory.md section 9
 *
 * Abstract
 *
 *      A spare part or supply aboard, its history of count changes and the
 *      four views of the list. Limits are named here; their values are
 *      documented in inventory section 9 only.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;
using NashaLib.Logbook;
using NashaLib.Settings;

namespace NashaLib.Inventory;

[JsonConverter(typeof(JsonStringEnumConverter<SpareView>))]
public enum SpareView
{
    All = 0,
    LowStock = 1,
    ToBuy = 2,
    RecentlyUsed = 3,
}

// A Tool or Equipment is owned, not consumed: no minimum, never Low stock or
// Recently used.
[JsonConverter(typeof(JsonStringEnumConverter<SpareKind>))]
public enum SpareKind
{
    Spare = 0,
    Tool = 1,
    Equipment = 2,
}

// The list's `kind` filter; a kind narrow the list and the counts.
[JsonConverter(typeof(JsonStringEnumConverter<SpareKindFilter>))]
public enum SpareKindFilter
{
    All = 0,
    Spare = 1,
    Tool = 2,
    Equipment = 3,
}

// One entry of a spare's history. Actors are External ID object ids.
public sealed record SpareChange(DateTimeOffset At, string By, int Delta);

public sealed record Spare(
    string Id,
    string VesselId,
    string Name,
    string Category,
    int OnHand,
    int Minimum,
    AuditStamp Stamp
)
{
    public string? Location { get; init; }

    public string? PartNumber { get; init; }

    public string? Fits { get; init; }

    public string? Notes { get; init; }

    public bool Critical { get; init; }

    // Flagged by hand for the To buy list; low stock needs no flag.
    public bool ToBuy { get; init; }

    // Set when the count goes down.
    public DateTimeOffset? LastUsedAt { get; init; }

    // Newest first, at most SpareLimits.MaxChanges.
    public IReadOnlyList<SpareChange> Changes { get; init; } = [];

    // Stored for every kind but Spare; absent means Spare.
    public SpareKind Kind { get; init; }

    // A Tool's or Equipment's price and purchase date: Money-area data (USD, whole amount
    // paid, not multiplied by the count). Null for a Spare.
    public decimal? Paid { get; init; }

    public DateTimeOffset? PurchasedAt { get; init; }

    // Photos, PDFs and links, the note's records; files are stored under
    // <vessel>/inventory/<spare>/<attachment>.
    public IReadOnlyList<NoteAttachment> Attachments { get; init; } = [];
}

public static class SpareLimits
{
    [FixedLimit(FixedLimitArea.Logbook, "Most spares aboard", "spares")]
    public const int MaxSpares = 500;

    [FixedLimit(FixedLimitArea.Logbook, "Longest spare name", "characters")]
    public const int MaxName = 100;

    [FixedLimit(FixedLimitArea.Logbook, "Longest spare location", "characters")]
    public const int MaxLocation = 80;

    [FixedLimit(FixedLimitArea.Logbook, "Longest part number", "characters")]
    public const int MaxPartNumber = 60;

    [FixedLimit(FixedLimitArea.Logbook, "Longest fits text", "characters")]
    public const int MaxFits = 100;

    [FixedLimit(FixedLimitArea.Logbook, "Longest spare notes", "characters")]
    public const int MaxNotes = 2000;

    [FixedLimit(FixedLimitArea.Logbook, "Most of one spare aboard", "items")]
    public const int MaxQuantity = 100000;

    [FixedLimit(FixedLimitArea.Logbook, "Changes kept on a spare", "changes")]
    public const int MaxChanges = 10;

    [FixedLimit(FixedLimitArea.Logbook, "Recently used window", "days")]
    public const int RecentlyUsedDays = 30;

    [FixedLimit(FixedLimitArea.Logbook, "Spares in the To buy panel", "spares")]
    public const int ToBuyPanel = 50;

    [FixedLimit(FixedLimitArea.Logbook, "Spares in a first page", "spares")]
    public const int DefaultPage = 50;

    [FixedLimit(FixedLimitArea.Logbook, "Most spares in one page", "spares")]
    public const int MaxPage = 100;

    [FixedLimit(FixedLimitArea.Logbook, "Largest price paid for a tool", "USD")]
    public const int MaxPaid = 1000000;
}
