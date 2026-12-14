# Place index: the GeoNames source, kinds and row rules

> Status: **DRAFT** (2026-12-14; the index format is under trial). Open item #90, decision [#130](../decisions/README.md#decision-130). Code: [`Libs/NashaLib/Mapping/GeoNames/Domain/`](../../Libs/NashaLib/Mapping/GeoNames/Domain/).

A segment's country and place name will come from the GeoNames `allCountries` dump (about 13.5 million places) instead of Natural Earth.
This guide covers what is built: reading the source rows, the place kinds and the distance function.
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

## Index format (under trial)

The format is not decided. The trial is a PMTiles file at zoom 11 built with tippecanoe: 507,041 tiles, 417 MB, none over 1 MB. A later decision records the choice; Natural Earth is removed when the splitter switches over.
