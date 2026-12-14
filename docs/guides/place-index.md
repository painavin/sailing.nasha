# Place index: the GeoNames source, kinds and row rules

> Status: **DRAFT** (2026-12-14; the country lookup is built, place names are not). Open items #90 and #111, decisions [#130](../decisions/README.md#decision-130) and [#131](../decisions/README.md#decision-131). Code: [`Libs/NashaLib/Mapping/GeoNames/`](../../Libs/NashaLib/Mapping/GeoNames/) and its `Domain/` folder.

A segment's country comes from the GeoNames `allCountries` dump (about 13.5 million places), and its place name will; Natural Earth is gone (decision #131).
This guide covers what is built: reading the source rows, the place kinds, the distance function and the country lookup over the PMTiles file.
Every row is kept; the kinds are only a label, so a reader can choose any GeoNames class and code.

## Source and licence

`allCountries.zip` from `https://download.geonames.org/export/dump/` (about 400 MB; one UTF-8 text file `allCountries.txt`, tab separated, no header, 19 columns).
The code reads column 0 (geonameid), 1 (name), 4 and 5 (latitude, longitude), 6 and 7 (feature class and code), 8 (country code) and 14 (population) ([`GeoNamesRowParser`](../../Libs/NashaLib/Mapping/GeoNames/Domain/GeoNamesRowParser.cs)).
The class and code meanings were checked against the data itself (a count of every code), because the GeoNames codes page could not be fetched from the agent sandbox.
GeoNames is CC BY 4.0: any page that shows a name from it must credit it ("Place data from GeoNames (https://www.geonames.org), licensed under CC BY 4.0.").
In Azure the zip is the private `basemap` container's `geonames-<yyyymmdd>.zip` ([runbook section 3c](../runbooks/basemap-refresh.md)).

## Row rules

A row is malformed, and skipped (never a failure), when it has other than 19 columns, an id, latitude, longitude or population that does not parse, a latitude outside -90 to 90, a longitude outside -180 to 180, or an empty name. An empty population is 0, an empty country is none. A tab cannot be inside a name (it is the column separator, so such a row has too many columns).

## Kinds

The mapping is one table in code, [`PlaceKinds`](../../Libs/NashaLib/Mapping/GeoNames/Domain/PlaceKind.cs). Anything not listed is `other` and keeps its class and code.

| Kind | GeoNames class.code |
| --- | --- |
| `marina` | S.MAR |
| `anchorage` | H.ANCH, H.RDST (roadstead) |
| `harbour` | H.HBR, H.HBRX |
| `bay` | H.BAY, H.BAYS, H.BGHT, H.COVE, H.GULF, H.INLT |
| `island` | T.ISL, T.ISLS, T.ISLET, T.ISLF, T.ISLM, T.ISLT, T.ISLX, T.ATOL, T.RK, T.RKS (rocks), H.RF, H.RFC, H.RFX (reefs) |
| `town` | every class P code except PPLH (historical), PPLQ (abandoned) and PPLW (destroyed) |
| `region` | A.ADM1 |
| `other` | everything else, for example T.HLL, S.CSTL, H.MOOR, H.DCK |

There is no GeoNames "cay" code; cays are islets, islands or rocks. Moorings (H.MOOR) and docks (H.DCK) are not marinas and stay `other`.

## Distance

`GeoDistance.HaversineMetres` gives the great-circle distance in metres (mean earth radius 6,371,008.8 m); `GeoDistance.IsPoint` checks a latitude and longitude are finite and in range.

## Measured on the world file (for the record)

A throwaway streaming build over the whole 2026-12-13 file read 13,485,011 rows, 2 malformed, in 18.8 s, at about 450 MB resident. By kind: marina 1,790, anchorage 1,525, harbour 6,252, bay 133,086, island 243,227, town 5,173,600, region 3,865, other 7,921,664.

## Index format and the country lookup

The index is a PMTiles v3 file of vector tiles (MVT), **zoom 11 only**, layer `places`, built from `allCountries.zip` with tippecanoe: 13,485,011 places in 507,041 tiles, 417 MB, gzip for directories and tiles, the largest tile 145 KB gzipped. Each feature is a Point with `id`, `name`, `class`, `code`, `country` (ISO 3166-1 alpha-2, empty for places GeoNames gives no country, mostly undersea) and `population`. A tile carries a border of its neighbours' points, so the same place can be in two tiles (the lookup dedupes by `id`). The file is built outside the code and uploaded as `geonames-<yyyymmdd>.pmtiles` ([runbook section 3d](../runbooks/basemap-refresh.md)); locally it is `.nasha-data/geonames/allCountries.pmtiles` (`Nasha:Places:File`). In Azure the Owner chooses the file in Settings ("GeoNames file in use", `Nasha:Places:GeoNamesFile`, the `geonames-<yyyymmdd>.pmtiles` files in the container; decision [#132](../decisions/README.md#decision-132)); with none chosen, or a chosen one that is gone, the lookup answers null with one warning and a Rebuild leaves the countries empty. At host start the header and root directory of the chosen file are read in the background ([basemap guide](basemap.md#warming-the-first-map-load)).

**Reading.** [`IRangeSource`](../../Libs/NashaLib/Mapping/GeoNames/RangeSource.cs) reads `length` bytes at `offset` (`LocalRangeSource` for a file; `BlobRangeSource` for the one blob `ChosenGeoNamesFile` names, in the `basemap` container, with the host's managed identity and the same `BlobServiceClient` as the basemap). [`PmTilesReader`](../../Libs/NashaLib/Mapping/GeoNames/PmTilesReader.cs) reads the 127-byte header and the root directory in one 16 KiB read, leaf directories on demand (Hilbert tile id, varints, gzip) and then one tile; the header and directories are kept for the life of the process and the file is never read whole. [`MvtPointReader`](../../Libs/NashaLib/Mapping/GeoNames/MvtPointReader.cs) decodes the points of one layer. Both are our own, about 300 lines together: of the NuGet candidates (see below) none read a private blob by range with the host's identity, and the one MVT decoder that is maintained brings NetTopologySuite and protobuf-net 2.4.0 for one layer.

| Candidate | Version, licence, last release | Why not used |
| --- | --- | --- |
| `PMTiles.NET` | 0.1.2, MIT, 2024-12-21, 2.4 thousand downloads, one maintainer | No authenticated range source for a private blob, no cache bound, no async cancellation; its README says "not fully tested". Its tile bytes matched our reader in Trial 7. |
| `NetTopologySuite.IO.VectorTiles.Mapbox` | 1.1.0, MIT, 2024-08-14, 433 thousand downloads, NTS team | Pulls NetTopologySuite, `NetTopologySuite.IO.VectorTiles` and protobuf-net 2.4.0, and builds a geometry object for every place, to read one point layer. |
| `VexTile.Mapbox.VectorTile.*` | 1.0.6, 12 thousand downloads | Several packages for a rendering stack; unneeded. |

**The lookup** ([`GeoNamesCountries`](../../Libs/NashaLib/Mapping/GeoNames/GeoNamesCountries.cs), `IPositionCountries.CountryAtAsync`): the country of the **nearest place that has a country**, within `NearMetres`, else within `FarMetres` (12 nautical miles), else null (open ocean); the two radii are fixed limits in code ([settings reference](settings-reference.md)). Places with an empty country are skipped, duplicates by `id` dropped, distance is `GeoDistance.HaversineMetres`. Only the tiles the circle touches are read (Web Mercator tile x and y at zoom 11, longitude wrapped at the antimeridian; a latitude beyond the Web Mercator limit has no tile and gives null); the far step reads only when the near one found nothing. Decoded tiles are kept in a first-in first-out cache of 64. Because the nearest place within the near radius is also the nearest within the far one, the two steps give the same answer as one search at the far radius; the near step only avoids reading the outer tiles. If the file or a tile cannot be read the answer is null, one warning is logged per process and the run goes on.

**A style check without real coordinates.** Run a Rebuild locally, then count: how many of the 13 Stays and the Leg ends get a country, how many stay empty, and whether any country differs from what you expect for a known marina; the counter should still read the number of distinct codes. Never copy a coordinate or a stored country into a doc, test or commit.

**What the segment stores.** `StartCountry` and `EndCountry`, set by `PassageLogProcessor` after the split (a Stay at its centre, a Leg at both ends); see [GPS fix processing §5.3 item 6](../architecture/gps-fix-processing.md#53-the-splitter-legstaysplitter). Names are not stored yet.
