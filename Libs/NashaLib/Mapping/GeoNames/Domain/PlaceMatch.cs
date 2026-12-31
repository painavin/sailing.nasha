/*
 * Module Name
 *
 *      PlaceMatch.cs
 *
 * Reference
 *
 *      docs/architecture/mapping/basemap-and-places.md#kinds
 *
 * Abstract
 *
 *      The place a Stay's centre was named by: its name and its kind. The kind
 *      is null when the lookup knows only the name.
 *
 * Author
 *
 *      Navin Pai
 *
 */
namespace NashaLib.Mapping.GeoNames;

public sealed record PlaceMatch(string Name, PlaceKind? Kind);
