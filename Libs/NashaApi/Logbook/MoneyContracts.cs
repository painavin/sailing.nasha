/*
 * Module Name
 *
 *      MoneyContracts.cs
 *
 * Reference
 *
 *      docs/architecture/logbook/money-card.md section 3
 *      docs/architecture/logbook/money-card.md section 4
 *
 * Abstract
 *
 *      The Money card's route and response. NashaWeb publishes them as
 *      OpenAPI, and the site's TypeScript types are generated from that
 *      document (never hand-written).
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System.Collections.Generic;
using System.Text.Json.Serialization;
using NashaLib.Logbook;

namespace NashaApi.Apis;

public static class MoneyRoutes
{
    // GET (Editor, Owner; everyone else gets 404).
    public const string Money = "vessels/{vesselId}/money";

    // Projects, Maintenance or Inventory.
    public const string AreaParameter = "area";

    // last-12-months (the default), this-year, year:2026 or all.
    public const string PeriodParameter = "period";

    // total (the default), year, month, category, series or kind.
    public const string GroupParameter = "group";
}

// The query string, as sent.
public sealed record MoneyQuery
{
    public string? Area { get; init; }

    public string? Period { get; init; }

    public string? Group { get; init; }
}

public sealed record MoneyRowResponse(
    string Key,
    string Label,
    decimal Spent,
    int Count
);

public sealed record MoneyResponse(
    [property: JsonConverter(typeof(JsonStringEnumConverter<MoneyArea>))]
        MoneyArea Area,
    string Period,
    [property: JsonConverter(typeof(JsonStringEnumConverter<MoneyGroup>))]
        MoneyGroup Group,
    IReadOnlyList<int> Years,
    decimal Spent,
    IReadOnlyList<MoneyRowResponse> Rows
);
