/*
 * Module Name
 *
 *      PublicAnswerNames.cs
 *
 * Reference
 *
 *      docs/architecture/tracking/gps-fix-privacy.md
 *
 * Abstract
 *
 *      Tests: the property names no public answer type may carry.
 *
 * Author
 *
 *      Navin Pai
 *
 */
using System;
using System.Collections.Generic;
using System.Linq;
using NashaApi.Apis;
using NashaLib.Tracking;

namespace NashaLib.Tests;

internal static class PublicAnswerNames
{
    // Case-insensitive fragments of a zone, country, place source or region.
    public static readonly string[] Banned =
    [
        "TimeZone",
        "Tz",
        "Zone",
        "Region",
        "Iana",
        "Country",
        "PlaceSource",
    ];

    // The cruising region is a deliberate public value of the site answer; the
    // builder's own input and counters never leave the server.
    private static readonly HashSet<(Type Type, string Name)> _allowed =
    [
        (typeof(PublicPassagesRequest), "Zones"),
        (typeof(PublicPassagesResult), "ZoneGpsFixesRemoved"),
        (typeof(PublicPassagesResult), "ZonePiecesDropped"),
        (typeof(PublicPassagesResult), "ZoneSegmentSplits"),
        (typeof(PublicSiteResponse), "Region"),
        (typeof(PublicSiteResponse), "CruisingRegion"),
    ];

    public static IEnumerable<Type> PublicTypes() =>
        typeof(PublicPassageSet)
            .Assembly.GetTypes()
            .Concat(typeof(PublicPassagesApi).Assembly.GetTypes())
            .Where(type =>
                type.Name.StartsWith("Public", StringComparison.Ordinal)
                && !type.Name.EndsWith("Options", StringComparison.Ordinal)
            )
            .Append(typeof(LifetimeStatsResponse));

    public static IEnumerable<string> Offenders(IEnumerable<Type> types) =>
        types
            .SelectMany(type =>
                type.GetProperties().Select(property => (type, property))
            )
            .Where(pair =>
                !_allowed.Contains((pair.type, pair.property.Name))
                && Banned.Any(fragment =>
                    pair.property.Name.Contains(
                        fragment,
                        StringComparison.OrdinalIgnoreCase
                    )
                )
            )
            .Select(pair => $"{pair.type.Name}.{pair.property.Name}");
}
