/*
 * Module Name
 *
 *      PlaceNameRules.cs
 *
 * Abstract
 *
 *      Which GeoNames place names a Stay: the kinds in priority order, the
 *      radius of each, and the town cut-off. Pure, no I/O. The numbers
 *      are fixed limits (docs/guides/settings-reference.md) because they are
 *      tuned from the real file, not by the Owner.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System.Collections.Generic;
using System.Linq;
using NashaLib.Settings;
using NashaLib.Tracking;

namespace NashaLib.Mapping.GeoNames;

public static class PlaceNameRules
{
    // A marina is a few hundred metres across, so a Stay at its berth is within
    // this of the point.
    [FixedLimit(
        FixedLimitArea.Processing,
        "How far a marina may be from a Stay's centre to name it",
        "m"
    )]
    public const double MarinaMetres = 300;

    // An anchorage is an area, and the point GeoNames gives is its middle.
    [FixedLimit(
        FixedLimitArea.Processing,
        "How far an anchorage may be from a Stay's centre to name it",
        "m"
    )]
    public const double AnchorageMetres = 1_000;

    [FixedLimit(
        FixedLimitArea.Processing,
        "How far a harbour may be from a Stay's centre to name it",
        "m"
    )]
    public const double HarbourMetres = 1_000;

    // Bays and islands are large and their point is a centre, so the Stay may
    // be well off it.
    [FixedLimit(
        FixedLimitArea.Processing,
        "How far a bay may be from a Stay's centre to name it",
        "m"
    )]
    public const double BayMetres = 3_000;

    [FixedLimit(
        FixedLimitArea.Processing,
        "How far an island may be from a Stay's centre to name it",
        "m"
    )]
    public const double IslandMetres = 3_000;

    // A headland's point is its tip, and a Stay may lie in the lee or the bay
    // beside it.
    [FixedLimit(
        FixedLimitArea.Processing,
        "How far a point or headland may be from a Stay's centre to name it",
        "m"
    )]
    public const double PointMetres = 3_000;

    // A town is the last resort, so it may be farther than the water features,
    // but not so far that it names a neighbour.
    [FixedLimit(
        FixedLimitArea.Processing,
        "How far a town may be from a Stay's centre to name it",
        "m"
    )]
    public const double TownMetres = 5_000;

    // GeoNames class P includes hamlets and single houses; below this only a
    // very close one is a useful name.
    [FixedLimit(
        FixedLimitArea.Processing,
        "The population from which a town names a Stay at any distance within its radius"
    )]
    public const long TownMinPopulation = 1_000;

    [FixedLimit(
        FixedLimitArea.Processing,
        "How far a town below that population may be from a Stay's centre to name it",
        "m"
    )]
    public const double SmallTownMetres = 1_000;

    // The farthest radius, so one read of the tiles covers every kind.
    public const double SearchMetres = TownMetres;

    // The first kind in this order that has a place within its radius wins.
    public static IReadOnlyList<PlaceKind> Priority { get; } =
    [
        PlaceKind.Marina,
        PlaceKind.Anchorage,
        PlaceKind.Harbour,
        PlaceKind.Bay,
        PlaceKind.Island,
        PlaceKind.Point,
        PlaceKind.Town,
    ];

    public static double RadiusOf(PlaceKind kind) =>
        kind switch
        {
            PlaceKind.Marina => MarinaMetres,
            PlaceKind.Anchorage => AnchorageMetres,
            PlaceKind.Harbour => HarbourMetres,
            PlaceKind.Bay => BayMetres,
            PlaceKind.Island => IslandMetres,
            PlaceKind.Point => PointMetres,
            PlaceKind.Town => TownMetres,
            _ => 0,
        };

    public static string? Choose(
        IReadOnlyList<(GeoNamesPoint Place, double Metres)> near
    ) => ChoosePlace(near)?.Name;

    // The nearest qualifying place of the first kind that has one, with its
    // kind; null when nothing qualifies (open water).
    public static PlaceMatch? ChoosePlace(
        IReadOnlyList<(GeoNamesPoint Place, double Metres)> near
    )
    {
        System.ArgumentNullException.ThrowIfNull(near);

        foreach (PlaceKind kind in Priority)
        {
            string? name = near.Where(item =>
                    item.Place.FeatureClass is not null
                    && item.Place.FeatureCode is not null
                    && PlaceKinds.Of(
                        item.Place.FeatureClass,
                        item.Place.FeatureCode
                    ) == kind
                    && item.Metres <= RadiusOf(kind)
                    && (
                        kind != PlaceKind.Town
                        || item.Place.Population >= TownMinPopulation
                        || item.Metres <= SmallTownMetres
                    )
                )
                .OrderBy(item => item.Metres)
                .ThenBy(item => item.Place.Id)
                .Select(item => SegmentPlaces.OrNull(item.Place.Name))
                .FirstOrDefault(candidate => candidate is not null);
            if (name is not null)
            {
                return new PlaceMatch(name, kind);
            }
        }

        return null;
    }
}
