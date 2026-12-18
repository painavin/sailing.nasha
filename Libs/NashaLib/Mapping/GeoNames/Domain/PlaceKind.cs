/*
 * Module Name
 *
 *      PlaceKind.cs
 *
 * Reference
 *
 *      docs/architecture/tracking/gps-fix-serving.md section 2
 *      docs/architecture/mapping/basemap-and-places.md#kinds
 *
 * Abstract
 *
 *      The closed set of place kinds, and the one table that maps a GeoNames
 *      feature class and code to a kind.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Frozen;
using System.Collections.Generic;

namespace NashaLib.Mapping.GeoNames;

public enum PlaceKind
{
    Marina,
    Anchorage,
    Harbour,
    Bay,
    Island,
    Point,
    Town,
    Region,
    Other,
}

// A label only: every row stays in the index with its own class and code, so a
// reader may pick any code.
public static class PlaceKinds
{
    // Keys are "<class>.<code>"; the design lists them.
    private static readonly FrozenDictionary<string, PlaceKind> _byCode =
        new Dictionary<string, PlaceKind>(StringComparer.Ordinal)
        {
            // Marina: a harbour facility for small boats.
            ["S.MAR"] = PlaceKind.Marina,

            // Anchorage: an area where vessels may anchor, and a roadstead.
            ["H.ANCH"] = PlaceKind.Anchorage,
            ["H.RDST"] = PlaceKind.Anchorage,

            // Harbour: a harbour and a harbour-like feature.
            ["H.HBR"] = PlaceKind.Harbour,
            ["H.HBRX"] = PlaceKind.Harbour,

            // Bay: bays, coves, bights, gulfs and inlets.
            ["H.BAY"] = PlaceKind.Bay,
            ["H.BAYS"] = PlaceKind.Bay,
            ["H.BGHT"] = PlaceKind.Bay,
            ["H.COVE"] = PlaceKind.Bay,
            ["H.GULF"] = PlaceKind.Bay,
            ["H.INLT"] = PlaceKind.Bay,

            // Island: islands, islets, cays, atolls, rocks and reefs.
            ["T.ISL"] = PlaceKind.Island,
            ["T.ISLS"] = PlaceKind.Island,
            ["T.ISLET"] = PlaceKind.Island,
            ["T.ISLF"] = PlaceKind.Island,
            ["T.ISLM"] = PlaceKind.Island,
            ["T.ISLT"] = PlaceKind.Island,
            ["T.ISLX"] = PlaceKind.Island,
            ["T.ATOL"] = PlaceKind.Island,
            ["T.RK"] = PlaceKind.Island,
            ["T.RKS"] = PlaceKind.Island,
            ["H.RF"] = PlaceKind.Island,
            ["H.RFC"] = PlaceKind.Island,
            ["H.RFX"] = PlaceKind.Island,

            // Point: points, capes and headlands (T.PT point, T.PTS points, T.CAPE
            // cape); never the water codes H. and S.
            ["T.PT"] = PlaceKind.Point,
            ["T.PTS"] = PlaceKind.Point,
            ["T.CAPE"] = PlaceKind.Point,

            // Region: first-level administrative areas.
            ["A.ADM1"] = PlaceKind.Region,
        }.ToFrozenDictionary(StringComparer.Ordinal);

    // Town: every populated place (class P) except the historical, abandoned
    // and destroyed ones.
    private static readonly FrozenSet<string> _notTowns = new[]
    {
        "PPLH",
        "PPLQ",
        "PPLW",
    }.ToFrozenSet(StringComparer.Ordinal);

    public static PlaceKind Of(string featureClass, string featureCode)
    {
        ArgumentNullException.ThrowIfNull(featureClass);
        ArgumentNullException.ThrowIfNull(featureCode);

        if (
            _byCode.TryGetValue(
                string.Concat(featureClass, ".", featureCode),
                out PlaceKind kind
            )
        )
        {
            return kind;
        }

        return featureClass == "P" && !_notTowns.Contains(featureCode)
            ? PlaceKind.Town
            : PlaceKind.Other;
    }

    public static string Word(PlaceKind kind) =>
        kind.ToString().ToLowerInvariant();

    public static bool TryParse(string? word, out PlaceKind kind) =>
        Enum.TryParse(word, ignoreCase: true, out kind) && Enum.IsDefined(kind);
}
