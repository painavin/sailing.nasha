# Settings reference

> Status: **DRAFT** (2026-12-11). Source: the catalog, [`SettingsCatalog.cs`](../../Libs/NashaLib/Settings/Domain/SettingsCatalog.cs). How settings work: [admin settings](admin-settings.md).

> **GENERATED: do not edit by hand.** After changing a catalog entry, run `NashaApp settings docs` and commit the file. A unit test fails if the two differ.

Every setting of the site and its default value. The catalog is the only source of defaults; link here (for example `settings-reference.md#nasha-public-holdbacknm`) instead of restating one.
An anchor is the key in lower case with every character that is not a letter or a digit replaced by `-`.

**121 settings:** 50 wired, 52 coming soon, 19 shown only (facts and links).

## Contents

| Area | Settings | Wired |
|---|---|---|
| [General](#area-general) | 11 | 2 |
| [Public and privacy](#area-public) | 18 | 3 |
| [Map and tracking](#area-map) | 28 | 24 |
| [Projects](#area-projects) | 8 | 6 |
| [Media](#area-media) | 8 | 6 |
| [People and access](#area-people) | 6 | 0 |
| [Alerts and devices](#area-alerts) | 22 | 4 |
| [Advanced](#area-advanced) | 11 | 5 |
| [About](#area-about) | 9 | 0 |

Fixed constants that are not settings: [139 listed below](#constants-not-settings).

## Kinds

| Kind | Meaning |
|---|---|
| Value | Stored and editable on the settings page once wired. A stored value replaces the default. |
| Fact | Shown, holds nothing, never saved. The Default column is what the page shows. |
| Action | A button on the page. The Default column is its label; it works only when Wired. |
| Link | A link on the page, shown only. |

Status: **Wired** means something reads the stored value today (the Used by column names it). **Coming soon** means the row is shown but a save is refused. **Shown only** is a fact or a link.

<a id="area-general"></a>

## General

### The boat

| Setting | Key | Kind | Default | Range or choices | Unit | Status | Who may edit | What it does | Used by | Notes | Source |
|---|---|---|---|---|---|---|---|---|---|---|---|
| <a id="nasha-general-boatname"></a>Boat name | `Nasha:General:BoatName` | Value | SV Nasha | 1 to 60 characters | - | Coming soon | Owner | Shown in the header, the page titles and link previews. | none yet | - | content/site.ts |
| <a id="nasha-general-hailingport"></a>Hailing port | `Nasha:General:HailingPort` | Value | Seattle, WA | 1 to 60 characters | - | Coming soon | Owner | Where she is registered. Not where she is now. | none yet | - | requirements §1 |
| <a id="nasha-logbook-boattimezone"></a>Boat time zone | `Nasha:Logbook:BoatTimeZone` | Value | America/New_York | a time zone from the shared list "time-zones" | - | Wired | Owner | Times on the site are shown in this zone. A stay needs a midnight in the zone where it is; this zone is used for that only when no zone can be found from the position. Stored times stay in UTC. | LogbookApi | - | LogbookOptions.BoatTimeZone; D1; Q3 |

### Season card

| Setting | Key | Kind | Default | Range or choices | Unit | Status | Who may edit | What it does | Used by | Notes | Source |
|---|---|---|---|---|---|---|---|---|---|---|---|
| <a id="nasha-general-cruisingregion"></a>Cruising region | `Nasha:General:CruisingRegion` | Value | Florida | 1 to 40 characters; pattern `^[^0-9]+$` | - | Coming soon | Owner | One region name, never a place. Published the moment you save. | none yet | publishes at once | S1, S2 |
| <a id="nasha-general-generalplans"></a>General plans | `Nasha:General:GeneralPlans` | Value | (empty) | up to 280 characters | - | Wired | Owner | A sentence or two about the season, shown as plain text on the Where we are page. Visitors see a new text within a few minutes of saving; every save is audited like any setting. Leave it empty to show nothing. | PublicSiteApi | publishes at once | PublicSiteApi; S1, S3 |

### Site

| Setting | Key | Kind | Default | Range or choices | Unit | Status | Who may edit | What it does | Used by | Notes | Source |
|---|---|---|---|---|---|---|---|---|---|---|---|
| <a id="nasha-general-defaulttheme"></a>Default theme | `Nasha:General:DefaultTheme` | Value | Auto | Auto, Light, Dark | - | Coming soon | Owner | Visitors can still switch. Auto follows their device. | none yet | provisional default | decision #25; Q9 |
| <a id="nasha-general-analytics"></a>Visitor analytics | `Nasha:General:Analytics` | Value | on | on or off | - | Coming soon | Owner | Page views and popular posts, with no cookies and no consent banner. | none yet | provisional default | Q16 |
| <a id="nasha-general-contactforwardto"></a>Contact form goes to | `Nasha:General:ContactForwardTo` | Value | (empty) | up to 120 characters | - | Coming soon | Owner | Messages from the contact form are forwarded here. | none yet | provisional default; sensitive: never logged | LP16 |
| <a id="nasha-general-emailsignupandrss"></a>Email sign-up and RSS | `Nasha:General:EmailSignupAndRss` | Value | on | on or off | - | Coming soon | Owner | Let followers subscribe to new posts by email or feed. | none yet | provisional default | B3, B4 |
| <a id="nasha-general-holdpostsuntildeparture"></a>Hold posts until after departure | `Nasha:General:HoldPostsUntilDeparture` | Value | on | on or off | - | Coming soon | Owner | A post about a place waits until we have left it, plus the public delay. | none yet | provisional default | B6 |
| <a id="nasha-general-recipes"></a>Recipes section | `Nasha:General:Recipes` | Value | off | on or off | - | Coming soon | Owner | Show galley recipes alongside the journal. | none yet | provisional default | LP13 |

<a id="area-public"></a>

## Public and privacy

### When places become public

| Setting | Key | Kind | Default | Range or choices | Unit | Status | Who may edit | What it does | Used by | Notes | Source |
|---|---|---|---|---|---|---|---|---|---|---|---|
| <a id="nasha-public-delayminutes"></a>Public delay after departure | `Nasha:Public:DelayMinutes` | Value | 24:00 (1440 minutes) | 00:00 to 72:00 | minutes | Wired | Owner | How long after we leave before an exact anchorage and track can show. 00:00 switches the public privacy rules off: everyone sees every passage, including the one in progress, and privacy zones and the hold-back are ignored. | PublicPassageSource | confirm lowering | S3; PublicTrackingOptions.DelayMinutes |
| <a id="nasha-public-holdbacknm"></a>Keep clear of the boat's current position | `Nasha:Public:HoldBackNm` | Value | 25 nautical miles | 0 to 500 | nautical miles | Wired | Owner | A past passage is held back if any part of it comes within this distance of where the boat is now, or was in the period before it became public. | PublicPassageSource | confirm setting to 0 | S4; the public passages builder |

### Privacy zones

| Setting | Key | Kind | Default | Range or choices | Unit | Status | Who may edit | What it does | Used by | Notes | Source |
|---|---|---|---|---|---|---|---|---|---|---|---|
| <a id="nasha-public-privacyzones"></a>Privacy zones | `Nasha:Public:PrivacyZones` | Value | none (set on the settings page) | up to 50 items | - | Wired | Owner | Places trimmed out of every public track, such as a home marina. Owner only. Removing one or shrinking its radius needs a confirmation. | PublicPassageSource | sensitive: never logged; confirm removing or shrinking | S4; decision #88 |

### Passages

| Setting | Key | Kind | Default | Range or choices | Unit | Status | Who may edit | What it does | Used by | Notes | Source |
|---|---|---|---|---|---|---|---|---|---|---|---|
| <a id="nasha-public-passagevisibility"></a>Public passages | `Nasha:Public:PassageVisibility` | Value | none | up to 100 items | - | Coming soon | Owner | Every past passage is public by default. Switch one off to hide it. | none yet | provisional default | S3 |

### Reminders

| Setting | Key | Kind | Default | Range or choices | Unit | Status | Who may edit | What it does | Used by | Notes | Source |
|---|---|---|---|---|---|---|---|---|---|---|---|
| <a id="nasha-public-aisreminder"></a>AIS reminder | `Nasha:Public:AisReminder` | Value | on | on or off | - | Coming soon | Owner | Remind me that while AIS transmits, her exact position is public on ship-tracking sites. | none yet | provisional default | S11 |
| <a id="nasha-public-photolocation"></a>Photo location | `Nasha:Public:PhotoLocation` | Fact | Always removed | 1 to 500 characters | - | Shown only | nobody here | GPS and camera data are removed from every Public or Crew photo. | none yet | - | S7; decision #58 |

### Share links

| Setting | Key | Kind | Default | Range or choices | Unit | Status | Who may edit | What it does | Used by | Notes | Source |
|---|---|---|---|---|---|---|---|---|---|---|---|
| <a id="nasha-share-defaultexpirydays"></a>Default expiry | `Nasha:Share:DefaultExpiryDays` | Value | 30 days | 1 to 365 | days | Coming soon | Owner | New share links stop working after this long. | none yet | provisional default | S10 |
| <a id="nasha-share-passwordbydefault"></a>Ask for a password by default | `Nasha:Share:PasswordByDefault` | Value | on | on or off | - | Coming soon | Owner | New share links start with a password field filled in. | none yet | provisional default | S10 |
| <a id="nasha-share-defaultcontent"></a>What a new link shows | `Nasha:Share:DefaultContent` | Value | Live position: off, Track: off, Conditions: on, Photos: on | up to 100 items | - | Coming soon | Owner | The starting choices when you make a link for a follower. | none yet | provisional default | S10 |
| <a id="nasha-share-manage"></a>Existing links | `Nasha:Share:Manage` | Action | Manage links | 1 to 500 characters | - | Coming soon | Owner | See, revoke and read the use log of every link. Every use is logged. | none yet | - | S10 |

### Cameras

| Setting | Key | Kind | Default | Range or choices | Unit | Status | Who may edit | What it does | Used by | Notes | Source |
|---|---|---|---|---|---|---|---|---|---|---|---|
| <a id="nasha-cameras-onlyunderway"></a>Public cameras only while underway | `Nasha:Cameras:OnlyUnderway` | Value | on | on or off | - | Coming soon | Owner | Hide public streams at anchor and in marinas. | none yet | provisional default | C5 |
| <a id="nasha-cameras-delayedsnapshots"></a>Delayed snapshots instead of live video | `Nasha:Cameras:DelayedSnapshots` | Value | on | on or off | - | Coming soon | Owner | Public viewers get still images, never live video. | none yet | provisional default | C5 |
| <a id="nasha-cameras-audio"></a>Audio | `Nasha:Cameras:Audio` | Fact | Off | 1 to 500 characters | - | Shown only | nobody here | Florida needs everyone's consent before audio is recorded. | none yet | - | C5 |
| <a id="nasha-cameras-maxpublicviewers"></a>Most public viewers at once | `Nasha:Cameras:MaxPublicViewers` | Value | 25 viewers | 1 to 500 | viewers | Coming soon | Owner | Above this, viewers get snapshots. | none yet | provisional default | C7 |
| <a id="nasha-cameras-monthlycapgb"></a>Monthly data cap for public video | `Nasha:Cameras:MonthlyCapGb` | Value | 100 GB | 1 to 2000 | GB | Coming soon | Owner | Once reached, public viewers get snapshots only. | none yet | provisional default | C7 |
| <a id="nasha-cameras-publicresolution"></a>Public resolution | `Nasha:Cameras:PublicResolution` | Value | 720p | 480p, 720p, 1080p | - | Coming soon | Owner | Lower than what the crew sees. | none yet | provisional default | C7 |
| <a id="nasha-cameras-snapshotminutes"></a>Snapshot every | `Nasha:Cameras:SnapshotMinutes` | Value | 10 minutes | 1 to 120 | minutes | Coming soon | Owner | How often the boat sends a still, even with video off. | none yet | provisional default | C8 |
| <a id="nasha-cameras-youtubelive"></a>Public streams on YouTube Live | `Nasha:Cameras:YouTubeLive` | Value | off | on or off | - | Coming soon | Owner | Embedded with no cookies. Crew and Private streams never go there. | none yet | provisional default | C10 |

<a id="area-map"></a>

## Map and tracking

### Basemap

| Setting | Key | Kind | Default | Range or choices | Unit | Status | Who may edit | What it does | Used by | Notes | Source |
|---|---|---|---|---|---|---|---|---|---|---|---|
| <a id="nasha-basemap-tilesfile"></a>Basemap file in use | `Nasha:Basemap:TilesFile` | Value | (empty) | chosen at run time (source "basemap-tiles") | - | Wired | Owner | The dated map file the map loads. Pick one of the maptiles files in the basemap container. | BasemapApi | - | docs/guides/basemap.md; decision #88 |
| <a id="nasha-places-geonamesfile"></a>GeoNames file in use | `Nasha:Places:GeoNamesFile` | Value | (empty) | chosen at run time (source "geonames-places") | - | Wired | Owner | The dated GeoNames place file used to give each stay its country. Pick one of the geonames files in the basemap container. | ChosenGeoNamesFile | - | docs/guides/place-index.md; decision #132 |
| <a id="nasha-basemap-seamapfile"></a>Seamap file in use | `Nasha:Basemap:SeamapFile` | Value | (empty) | chosen at run time (source "seamap-tiles") | - | Wired | Owner | The dated Seamap seamark file (buoys, beacons, lights, hazards). Pick one of the seamap files in the basemap container. With none chosen the seamarks are simply not available. | BasemapApi | - | docs/guides/basemap.md; decision #133 |
| <a id="nasha-basemap-geonamespublic"></a>Draw GeoNames places on the public map | `Nasha:Basemap:GeoNamesPublic` | Value | off | on or off | - | Wired | Owner | Draws place dots and names on the public map from zoom 11. A display switch only: it hides and protects nothing. It does nothing until a GeoNames file is chosen above. | PublicSiteApi | publishes at once | docs/architecture/public-site-values.md; decision #133 |
| <a id="nasha-basemap-geonamesprivate"></a>Draw GeoNames places on the private map | `Nasha:Basemap:GeoNamesPrivate` | Value | off | on or off | - | Wired | Owner | The same for the crew and Owner map. A display switch only. It does nothing until a GeoNames file is chosen above. | PublicSiteApi | publishes at once | docs/architecture/public-site-values.md; decision #133 |
| <a id="nasha-basemap-seamappublic"></a>Draw Seamap seamarks on the public map | `Nasha:Basemap:SeamapPublic` | Value | off | on or off | - | Wired | Owner | Draws buoys, beacons, lights and hazards on the public map. A display switch only: it hides and protects nothing. It does nothing until a Seamap file is chosen above. | PublicSiteApi | publishes at once | docs/architecture/public-site-values.md; decision #133 |
| <a id="nasha-basemap-seamapprivate"></a>Draw Seamap seamarks on the private map | `Nasha:Basemap:SeamapPrivate` | Value | off | on or off | - | Wired | Owner | The same for the crew and Owner map. A display switch only. It does nothing until a Seamap file is chosen above. | PublicSiteApi | publishes at once | docs/architecture/public-site-values.md; decision #133 |

### Legs and stays

| Setting | Key | Kind | Default | Range or choices | Unit | Status | Who may edit | What it does | Used by | Notes | Source |
|---|---|---|---|---|---|---|---|---|---|---|---|
| <a id="nasha-tracking-segments-gaphours"></a>Gap between GPS fixes | `Nasha:Tracking:Segments:GapHours` | Value | 1 hours | 0.25 to 72 | hours | Wired | Owner | A silence longer than this between two GPS fixes counts as a gap; a gap never ends a leg or stay by itself. Fractions are allowed. The average speed across a gap says whether the boat sat still (the GPS fix before it is stopped) or was under way untracked (it is moving); the GPS fix after the gap is judged on its own speed, and a stay's time runs to it after a sat-still gap. A leg shares its first or last GPS fix with the neighbouring stay only when no gap lies between them. A change shows in the stored legs and stays after a Rebuild; a normal run applies it only from the newest segment on. | PassageLogProcessor | - | D1; SegmentOptions.GapHours |
| <a id="nasha-tracking-segments-staydiameterm"></a>Stay diameter | `Nasha:Tracking:Segments:StayDiameterM` | Value | 400 metres | 50 to 2000 | metres | Wired | Owner | Twice the anchor scope plus margin for GPS error. A change shows in the stored legs and stays after a Rebuild; a normal run applies it only from the newest segment on. | PassageLogProcessor | - | D1; SegmentOptions.StayDiameterM |
| <a id="nasha-tracking-segments-stayminminutes"></a>Shortest stay | `Nasha:Tracking:Segments:StayMinMinutes` | Value | 30 minutes | 5 to 720 | minutes | Wired | Owner | The least time a stop must last to be a stay candidate. It is a stay only if it also spans a midnight in the boat time zone; otherwise it is a pause inside the leg. A change shows in the stored legs and stays after a Rebuild; a normal run applies it only from the newest segment on. | PassageLogProcessor | - | D1; SegmentOptions.StayMinMinutes |
| <a id="nasha-tracking-segments-movingspeedkn"></a>Moving speed | `Nasha:Tracking:Segments:MovingSpeedKn` | Value | 0.5 knots | 0.1 to 5 | knots | Wired | Owner | Faster than this over ground counts as underway. A change shows in the stored legs and stays after a Rebuild; a normal run applies it only from the newest segment on. | PassageLogProcessor | - | D1; SegmentOptions.MovingSpeedKn |
| <a id="nasha-tracking-segments-movingminutes"></a>Time to change state | `Nasha:Tracking:Segments:MovingMinutes` | Value | 10 minutes | 1 to 60 | minutes | Wired | Owner | Moving or stopping must last this long before a leg starts or ends, so a brief dip or spike splits nothing. A change shows in the stored legs and stays after a Rebuild; a normal run applies it only from the newest segment on. | PassageLogProcessor | - | D1; SegmentOptions.MovingMinutes |
| <a id="nasha-tracking-segments-maxplausiblespeedkn"></a>Speed gate | `Nasha:Tracking:Segments:MaxPlausibleSpeedKn` | Value | 20 knots | 5 to 100 | knots | Wired | Owner | A GPS fix that implies a faster move than this from the last good GPS fix is dropped as a GPS jump. A change shows in the stored legs and stays after a Rebuild; a normal run applies it only from the newest segment on. | PassageLogProcessor | - | D1; SegmentOptions.MaxPlausibleSpeedKn |
| <a id="nasha-tracking-segments-minleggpsfixes"></a>Fewest GPS fixes in a leg | `Nasha:Tracking:Segments:MinLegGpsFixes` | Value | 2 GPS fixes | 2 to 20 | GPS fixes | Wired | Owner | A leg with fewer GPS fixes is dropped and counted, not stored. A change shows in the stored legs and stays after a Rebuild; a normal run applies it only from the newest segment on. | PassageLogProcessor | - | D1; SegmentOptions.MinLegGpsFixes |
| <a id="nasha-tracking-segments-laidupnights"></a>Nights for a Laid up stay | `Nasha:Tracking:Segments:LaidUpNights` | Value | 60 nights | 1 to 3650 | nights | Wired | Owner | A stay with this many nights or more is marked Laid up and hidden from the public until you show it; its nights count in no night counter. A change shows in the stored stays after a Rebuild; a normal run applies it only from the newest segment on. | PassageLogProcessor | - | open item #123; SegmentOptions.LaidUpNights |
| <a id="nasha-tracking-segments-apirangedays"></a>Segments shown by default | `Nasha:Tracking:Segments:ApiRangeDays` | Value | 30 days | 1 to 3660 | days | Wired | Owner | How far back the segments list goes when no range is asked for. | SegmentsApi | - | D0; SegmentOptions.ApiRangeDays |
| <a id="nasha-tracking-segments-apimaxrangedays"></a>Widest segments range | `Nasha:Tracking:Segments:ApiMaxRangeDays` | Value | 366 days | 1 to 3660 | days | Wired | Owner | The longest range one request for segments may ask for. | SegmentsApi | - | D0; SegmentOptions.ApiMaxRangeDays |
| <a id="nasha-tracking-segments-apimaxsegments"></a>Most segments in one answer | `Nasha:Tracking:Segments:ApiMaxSegments` | Value | 2000 segments | 100 to 20000 | segments | Wired | Owner | Above this the request is refused and the range must be narrowed. | SegmentsApi | - | D0; SegmentOptions.ApiMaxSegments |

### Tracks

| Setting | Key | Kind | Default | Range or choices | Unit | Status | Who may edit | What it does | Used by | Notes | Source |
|---|---|---|---|---|---|---|---|---|---|---|---|
| <a id="nasha-tracking-simplification"></a>Track simplification | `Nasha:Tracking:Simplification` | Value | Balanced | Fine, Balanced, Light | - | Coming soon | Owner | How much detail to drop from drawn tracks. Stored GPS fixes are never changed. | none yet | provisional default | plan/gps-tracking.md |
| <a id="nasha-tracking-pollminutes"></a>Check the Garmin feed every | `Nasha:Tracking:PollMinutes` | Value | 10 minutes | 1 to 60 | minutes | Coming soon | Owner | How often the server asks for new GPS fixes. | none yet | provisional default | plan/gps-tracking.md (inReach poller) |
| <a id="nasha-tracking-faststoredays"></a>Keep GPS fixes in the fast store for | `Nasha:Tracking:FastStoreDays` | Value | 60 days | 30 to 90 | days | Coming soon | Owner | Not used yet. GPS fixes are kept in the fast store without an expiry until the daily archive exists; this will then say how long they stay there before only the archive holds them. | none yet | provisional default | plan/gps-tracking.md (archive tier); decision #82 |

### Processing

| Setting | Key | Kind | Default | Range or choices | Unit | Status | Who may edit | What it does | Used by | Notes | Source |
|---|---|---|---|---|---|---|---|---|---|---|---|
| <a id="nasha-tracking-processnow"></a>Process positions | `Nasha:Tracking:ProcessNow` | Action | Process positions | 1 to 500 characters | - | Wired | Owner | Brings the legs and stays, the public passages and the lifetime stats up to date from the stored positions: it queues a run that starts at once, and the card shows when it is done. New positions are also processed on their own a few minutes after they arrive, so use this after fixing a track or changing a setting on this page. Rebuild throws away every stored leg and stay and works them out again with the current settings. | ProcessApi | - | D8; ProcessApi |
| <a id="nasha-tracking-process-delayminutes"></a>Wait after new positions | `Nasha:Tracking:Process:DelayMinutes` | Value | 5 minutes | 1 to 60 | minutes | Wired | Owner | How long to wait after new positions arrive before the log is rebuilt. A longer wait means fewer runs while the boat is moving. | ProcessRequests | - | D8; ProcessOptions.DelayMinutes |
| <a id="nasha-tracking-process-runleaseminutes"></a>How long a run may hold the lock | `Nasha:Tracking:Process:RunLeaseMinutes` | Value | 12 minutes | 1 to 60 | minutes | Wired | Owner | A run that stops without finishing blocks the next one for this long, then the next run takes over. | ProcessRunner | - | D8; ProcessOptions.RunLeaseMinutes |
| <a id="nasha-tracking-process-runbudgetseconds"></a>Time one run may use | `Nasha:Tracking:Process:RunBudgetSeconds` | Value | 240 seconds | 15 to 540 | seconds | Wired | Owner | A run stops between steps when this much time has passed. The hosting limit is 10 minutes, so the most is 9 minutes; a longer run is cut off. | ProcessRunner | - | D8; ProcessOptions.RunBudgetSeconds |
| <a id="nasha-tracking-process-queuestopmarginseconds"></a>Stop this long before the time limit | `Nasha:Tracking:Process:QueueStopMarginSeconds` | Value | 10 seconds | 1 to 30 | seconds | Wired | Owner | Processing works through the GPS fixes in pieces and stops this many seconds before the time one run may use, after writing what it has finished. A run from new GPS fixes then queues the rest by itself; the Process button asks you to press it again. | ProcessRunner | - | D8; ProcessOptions.QueueStopMarginSeconds |

### Lifetime stats

| Setting | Key | Kind | Default | Range or choices | Unit | Status | Who may edit | What it does | Used by | Notes | Source |
|---|---|---|---|---|---|---|---|---|---|---|---|
| <a id="nasha-stats-since"></a>Count lifetime stats from | `Nasha:Stats:Since` | Value | 2025-01-01T00:00:00Z | a date and time (UTC) | - | Wired | Owner | Miles, nights and countries start on this date. | LifetimeStatsProcessor | - | S8, L9; LifetimeStatsOptions.Since |
| <a id="nasha-map-timelapseoverlays"></a>Timelapse overlays | `Nasha:Map:TimelapseOverlays` | Value | off | on or off | - | Coming soon | Owner | Show boat speed and wind on timelapse by default. | none yet | provisional default | S9 |

<a id="area-projects"></a>

## Projects

### Categories

| Setting | Key | Kind | Default | Range or choices | Unit | Status | Who may edit | What it does | Used by | Notes | Source |
|---|---|---|---|---|---|---|---|---|---|---|---|
| <a id="nasha-logbook-categories"></a>Project categories | `Nasha:Logbook:Categories` | Value | Electrical, Plumbing, Rigging, Engines, Electronics, Hull, Interior, Safety, Housekeeping, Exterior, Miscellaneous, Imported | up to 100 items | - | Wired | Owner | The list people pick from. "Imported" is kept for imported projects. | LogbookApi | - | LogbookOptions.Categories; decision #37 |

### People

| Setting | Key | Kind | Default | Range or choices | Unit | Status | Who may edit | What it does | Used by | Notes | Source |
|---|---|---|---|---|---|---|---|---|---|---|---|
| <a id="nasha-logbook-assignableroles"></a>Who can be assigned tasks | `Nasha:Logbook:AssignableRoles` | Value | owner: on, editor: on, crew: on | up to 100 items | - | Wired | Owner | Roles whose members appear in the assignee list. | LogbookApi | - | LogbookOptions.AssignableRoles; decision #43 |

### List sizes

| Setting | Key | Kind | Default | Range or choices | Unit | Status | Who may edit | What it does | Used by | Notes | Source |
|---|---|---|---|---|---|---|---|---|---|---|---|
| <a id="nasha-logbook-plannedpagesize"></a>Planned section page size | `Nasha:Logbook:PlannedPageSize` | Value | 10 projects | 1 to 100 | projects | Wired | Owner | Projects shown before "Load more". | LogbookApi | - | LogbookOptions.PlannedPageSize |
| <a id="nasha-logbook-completedpagesize"></a>Completed section page size | `Nasha:Logbook:CompletedPageSize` | Value | 10 projects | 1 to 100 | projects | Wired | Owner | Projects shown before "Load more". | LogbookApi | - | LogbookOptions.CompletedPageSize |
| <a id="nasha-logbook-opensectionlimit"></a>Open section limit | `Nasha:Logbook:OpenSectionLimit` | Value | 200 projects | 10 to 1000 | projects | Wired | Owner | The most open projects shown in one pane. | LogbookApi | - | LogbookOptions.OpenSectionLimit |
| <a id="nasha-logbook-maxpagesize"></a>Largest page a request can ask for | `Nasha:Logbook:MaxPageSize` | Value | 100 projects | 10 to 1000 | projects | Wired | Owner | A safety cap on any page of projects. | LogbookApi | - | LogbookOptions.MaxPageSize |

### Maintenance

| Setting | Key | Kind | Default | Range or choices | Unit | Status | Who may edit | What it does | Used by | Notes | Source |
|---|---|---|---|---|---|---|---|---|---|---|---|
| <a id="nasha-maintenance-dueby"></a>A task is due | `Nasha:Maintenance:DueBy` | Value | Whichever first | Date, Engine hours, Whichever first | - | Coming soon | Owner | By date, by engine hours, or whichever comes first. Tracked per engine. | none yet | provisional default | M1 |
| <a id="nasha-maintenance-reminddays"></a>Remind me before a task is due | `Nasha:Maintenance:RemindDays` | Value | 14 days | 1 to 90 | days | Coming soon | Owner | How far ahead the Records alert fires. | none yet | provisional default | M1; N4 Records |

<a id="area-media"></a>

## Media

### Links

| Setting | Key | Kind | Default | Range or choices | Unit | Status | Who may edit | What it does | Used by | Notes | Source |
|---|---|---|---|---|---|---|---|---|---|---|---|
| <a id="nasha-media-uploadurlminutes"></a>Upload link lifetime | `Nasha:Media:UploadUrlMinutes` | Value | 30 minutes | 1 to 120 | minutes | Wired | Owner | How long a photo or PDF upload link works. A dropped upload resumes within it. | InMemoryMediaStore | - | MediaOptions.UploadUrlMinutes; architecture §3.2 |
| <a id="nasha-media-readurlminutes"></a>Read link lifetime | `Nasha:Media:ReadUrlMinutes` | Value | 3 minutes | 1 to 60 | minutes | Wired | Owner | How long a link to view a photo or PDF works. | InMemoryMediaStore | - | MediaOptions.ReadUrlMinutes |

### Uploads

| Setting | Key | Kind | Default | Range or choices | Unit | Status | Who may edit | What it does | Used by | Notes | Source |
|---|---|---|---|---|---|---|---|---|---|---|---|
| <a id="nasha-media-blocksizebytes"></a>Upload block size | `Nasha:Media:BlockSizeBytes` | Value | 4194304 bytes | 262144 to 16777216 | bytes | Wired | Owner | The size of each piece a large file goes up in. | LogbookApi | - | MediaOptions.BlockSizeBytes |
| <a id="nasha-media-stalependinghours"></a>Clean up unfinished uploads after | `Nasha:Media:StalePendingHours` | Value | 24 hours | 1 to 168 | hours | Wired | Owner | A started upload older than this is removed. | CleanPendingCommand | - | MediaOptions.StalePendingHours |

### Limits

| Setting | Key | Kind | Default | Range or choices | Unit | Status | Who may edit | What it does | Used by | Notes | Source |
|---|---|---|---|---|---|---|---|---|---|---|---|
| <a id="nasha-media-maxphotobytes"></a>Largest photo | `Nasha:Media:MaxPhotoBytes` | Value | 1000000 bytes | 200000 to 5000000 | bytes | Wired | Owner | The largest photo the server accepts for a new upload. Photos already attached stay valid. The browser shrinks every photo under this before it goes up. | LogbookApi | - | MediaOptions.MaxPhotoBytes |
| <a id="nasha-media-maxpdfmib"></a>Largest PDF | `Nasha:Media:MaxPdfMiB` | Value | 50 MiB | 5 to 200 | MiB | Wired | Owner | The largest PDF the server accepts for a new upload. PDFs already attached stay valid. Manuals can run to tens of MiB. | LogbookApi | - | MediaOptions.MaxPdfMiB |
| <a id="nasha-media-photolongedgepx"></a>Photo long edge | `Nasha:Media:PhotoLongEdgePx` | Value | 2048 px | 1024 to 4096 | px | Coming soon | Owner | Photos are scaled so their longest side is this many pixels. | none yet | - | site-design §8; decision #60 |

### Privacy

| Setting | Key | Kind | Default | Range or choices | Unit | Status | Who may edit | What it does | Used by | Notes | Source |
|---|---|---|---|---|---|---|---|---|---|---|---|
| <a id="nasha-media-photolocation"></a>Location in stored photos | `Nasha:Media:PhotoLocation` | Fact | Always removed | 1 to 500 characters | - | Shown only | nobody here | Every photo is re-encoded in the browser, so no location is kept. | none yet | - | S7; decision #58 |

<a id="area-people"></a>

## People and access

### Roles

| Setting | Key | Kind | Default | Range or choices | Unit | Status | Who may edit | What it does | Used by | Notes | Source |
|---|---|---|---|---|---|---|---|---|---|---|---|
| <a id="nasha-people-roles"></a>Roles | `Nasha:People:Roles` | Link | Open Entra admin center | 1 to 500 characters | - | Shown only | nobody here | Change this in the Entra admin center or with NashaApp users. | none yet | read only: set in Entra; read: Editor | decision #35, #55 |
| <a id="nasha-people-rolelist"></a>Who has which role | `Nasha:People:RoleList` | Fact | none | up to 100 items | - | Shown only | nobody here | Change this in the Entra admin center or with NashaApp users. | none yet | read only: set in Entra; read: Editor | decision #43, #55; A5 |

### Sign-up

| Setting | Key | Kind | Default | Range or choices | Unit | Status | Who may edit | What it does | Used by | Notes | Source |
|---|---|---|---|---|---|---|---|---|---|---|---|
| <a id="nasha-people-signupwindow"></a>Sign-up window | `Nasha:People:SignupWindow` | Fact | Managed in Entra | 1 to 500 characters | - | Shown only | nobody here | Change this in the Entra admin center or with NashaApp users. | none yet | read only: set in Entra; read: Editor | decision #55 |

### Invitations

| Setting | Key | Kind | Default | Range or choices | Unit | Status | Who may edit | What it does | Used by | Notes | Source |
|---|---|---|---|---|---|---|---|---|---|---|---|
| <a id="nasha-people-invitations"></a>Invitations | `Nasha:People:Invitations` | Value | none | up to 100 items; each item matches `^[^@\s]+@[^@\s]+\.[^@\s]+$` | - | Coming soon | Owner | Invite a person and choose their role. | none yet | provisional default | Q5; CR3 |

### Crew

| Setting | Key | Kind | Default | Range or choices | Unit | Status | Who may edit | What it does | Used by | Notes | Source |
|---|---|---|---|---|---|---|---|---|---|---|---|
| <a id="nasha-people-crewaccessbydates"></a>Crew access follows dates aboard | `Nasha:People:CrewAccessByDates` | Value | on | on or off | - | Coming soon | Owner | Crew access switches on for their dates and off afterwards. | none yet | provisional default | CR3 |

### Audit

| Setting | Key | Kind | Default | Range or choices | Unit | Status | Who may edit | What it does | Used by | Notes | Source |
|---|---|---|---|---|---|---|---|---|---|---|---|
| <a id="nasha-people-auditlog"></a>Audit log | `Nasha:People:AuditLog` | Action | Open audit log | 1 to 500 characters | - | Coming soon | Owner | Every edit, command, device change and role change. | none yet | - | X4 |

<a id="area-alerts"></a>

## Alerts and devices

### Who is alerted

| Setting | Key | Kind | Default | Range or choices | Unit | Status | Who may edit | What it does | Used by | Notes | Source |
|---|---|---|---|---|---|---|---|---|---|---|---|
| <a id="nasha-alerts-recipients"></a>Alarm recipients, in order | `Nasha:Alerts:Recipients` | Value | none | 1 to 5 items; each item matches `^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$` | - | Wired | Owner | People who have subscribed to Pushover alarms, first to last. Change the list on the Who is alerted card. Every change is confirmed and written to the audit log. | AlertRecipients | sensitive: never logged; confirm every edit | N5; open question 8 |
| <a id="nasha-alerts-pushoversubscriptionurl"></a>Pushover subscription address | `Nasha:Alerts:PushoverSubscriptionUrl` | Value | (empty) | up to 120 characters; pattern `^https://pushover\.net/subscribe/[A-Za-z0-9-]{8,80}$` | - | Wired | Owner | The address Pushover gave this site's alarm app, which people use to subscribe. Without it nobody can subscribe. Every change is confirmed and written to the audit log. | PushoverSubscriptions | sensitive: never logged; confirm every edit | N1; open item 40 |
| <a id="nasha-alerts-escalateminutes"></a>Escalate if not acknowledged within | `Nasha:Alerts:EscalateMinutes` | Value | 10 minutes | 1 to 60 | minutes | Wired | Owner | Then the next person on the list is alerted. | TestAlarmService | provisional default; sensitive: never logged; confirm every edit | N5 |
| <a id="nasha-alerts-delivery"></a>Delivery | `Nasha:Alerts:Delivery` | Fact | Pushover, emergency | 1 to 500 characters | - | Shown only | nobody here | Alarms go out by Pushover at emergency priority, to the phones of the people on the list. An informational email also goes to anyone with an alert email. Browser notifications are never relied on. | none yet | - | CLAUDE.md alarms |

### Test alarm

| Setting | Key | Kind | Default | Range or choices | Unit | Status | Who may edit | What it does | Used by | Notes | Source |
|---|---|---|---|---|---|---|---|---|---|---|---|
| <a id="nasha-alerts-weeklytest"></a>Weekly test alarm | `Nasha:Alerts:WeeklyTest` | Value | on | on or off | - | Coming soon | Owner | A test goes to everyone and must be acknowledged. If nobody does, that is its own alert. | none yet | provisional default | N11 |
| <a id="nasha-alerts-sendtest"></a>Send a test alarm now | `Nasha:Alerts:SendTest` | Action | Send test | 1 to 500 characters | - | Wired | Owner | Goes to every recipient. | TestAlarmApi | - | N11 |

### Quiet hours

| Setting | Key | Kind | Default | Range or choices | Unit | Status | Who may edit | What it does | Used by | Notes | Source |
|---|---|---|---|---|---|---|---|---|---|---|---|
| <a id="nasha-alerts-quiethours"></a>Quiet hours for low-priority alarms | `Nasha:Alerts:QuietHours` | Value | on | on or off | - | Coming soon | Owner | Never applies to safety alarms. | none yet | provisional default | N5 |
| <a id="nasha-alerts-quietfrom"></a>Quiet from | `Nasha:Alerts:QuietFrom` | Value | 22:00 | 1 to 5 characters; pattern `^([01]\d\|2[0-3]):[0-5]\d$` | - | Coming soon | Owner | In the boat's time zone (HH:mm). | none yet | provisional default | N5 |
| <a id="nasha-alerts-quietuntil"></a>Quiet until | `Nasha:Alerts:QuietUntil` | Value | 07:00 | 1 to 5 characters; pattern `^([01]\d\|2[0-3]):[0-5]\d$` | - | Coming soon | Owner | In the boat's time zone (HH:mm). | none yet | provisional default | N5 |

### Thresholds

| Setting | Key | Kind | Default | Range or choices | Unit | Status | Who may edit | What it does | Used by | Notes | Source |
|---|---|---|---|---|---|---|---|---|---|---|---|
| <a id="nasha-alerts-silentminutes"></a>Boat gone silent after | `Nasha:Alerts:SilentMinutes` | Value | 30 minutes | 5 to 240 | minutes | Coming soon | Owner | No check-in for this long raises the Link alarm. | none yet | provisional default; sensitive: never logged; confirm every edit | N4 Link |
| <a id="nasha-alerts-windknots"></a>Wind above | `Nasha:Alerts:WindKnots` | Value | 30 knots | 5 to 80 | knots | Coming soon | Owner | Conditions alarm. | none yet | provisional default; sensitive: never logged; confirm every edit | N4 Conditions |
| <a id="nasha-alerts-heeldegrees"></a>Heel above | `Nasha:Alerts:HeelDegrees` | Value | 20 degrees | 5 to 45 | degrees | Coming soon | Owner | Conditions alarm. | none yet | provisional default; sensitive: never logged; confirm every edit | N4 Conditions |
| <a id="nasha-alerts-bilgerunsperhour"></a>Bilge pump runs more than | `Nasha:Alerts:BilgeRunsPerHour` | Value | 6 per hour | 1 to 60 | per hour | Coming soon | Owner | Runs per hour before the Bilge alarm. | none yet | provisional default; sensitive: never logged; confirm every edit | N4 Bilge |
| <a id="nasha-alerts-batterylowpercent"></a>Battery low below | `Nasha:Alerts:BatteryLowPercent` | Value | 30 % | 5 to 80 | % | Coming soon | Owner | House bank charge. | none yet | provisional default; sensitive: never logged; confirm every edit | N4 Power |
| <a id="nasha-alerts-fridgemaxcelsius"></a>Fridge warmer than | `Nasha:Alerts:FridgeMaxCelsius` | Value | 8 °C | 0 to 20 | °C | Coming soon | Owner | Fridge or freezer temperature alarm. | none yet | provisional default; sensitive: never logged; confirm every edit | N4 Conditions |
| <a id="nasha-alerts-cleargapminutes"></a>Gap before an alarm can clear | `Nasha:Alerts:ClearGapMinutes` | Value | 5 minutes | 1 to 60 | minutes | Coming soon | Owner | Stops an alarm flickering on and off. | none yet | provisional default; sensitive: never logged; confirm every edit | N5 |
| <a id="nasha-alerts-anchorradius"></a>Anchor watch radius | `Nasha:Alerts:AnchorRadius` | Fact | Set on the boat | 1 to 500 characters | - | Shown only | nobody here | Set on the boat's own screen, shown here for reference. | none yet | - | T7; decision #80 |

### Passages

| Setting | Key | Kind | Default | Range or choices | Unit | Status | Who may edit | What it does | Used by | Notes | Source |
|---|---|---|---|---|---|---|---|---|---|---|---|
| <a id="nasha-alerts-floatplanlookout"></a>Float plan Lookout | `Nasha:Alerts:FloatPlanLookout` | Value | Second recipient | Second recipient, Third recipient | - | Coming soon | Owner | Who is alerted if the boat has not arrived by the plan plus the margin. | none yet | provisional default | N9; open question 8 |
| <a id="nasha-alerts-floatplanmarginminutes"></a>Float plan margin | `Nasha:Alerts:FloatPlanMarginMinutes` | Value | 60 minutes | 15 to 720 | minutes | Coming soon | Owner | Extra time after the expected arrival. | none yet | provisional default | N9 |
| <a id="nasha-alerts-offlineonpurposehours"></a>Offline on purpose, default | `Nasha:Alerts:OfflineOnPurposeHours` | Value | 8 hours | 1 to 24 | hours | Coming soon | Owner | How long "offline on purpose" hushes the silent alarm. Can be snoozed. | none yet | provisional default | N8 |
| <a id="nasha-alerts-stormwatch"></a>Named-storm watch | `Nasha:Alerts:StormWatch` | Value | on | on or off | - | Coming soon | Owner | Alert when the boat or a destination is inside a storm's forecast cone. | none yet | provisional default | N10 |

### Boat devices

| Setting | Key | Kind | Default | Range or choices | Unit | Status | Who may edit | What it does | Used by | Notes | Source |
|---|---|---|---|---|---|---|---|---|---|---|---|
| <a id="nasha-alerts-devices"></a>Devices allowed to check in | `Nasha:Alerts:Devices` | Value | none | up to 100 items | - | Coming soon | Owner | Only these can send data and receive commands. Revoking one takes effect at once. | none yet | provisional default | T3; decision #32; Q5 |

<a id="area-advanced"></a>

## Advanced

### Basemap tokens

| Setting | Key | Kind | Default | Range or choices | Unit | Status | Who may edit | What it does | Used by | Notes | Source |
|---|---|---|---|---|---|---|---|---|---|---|---|
| <a id="nasha-basemap-tokenlifetimeminutes"></a>Token lifetime | `Nasha:Basemap:TokenLifetimeMinutes` | Value | 60 minutes | 5 to 1440 | minutes | Wired | Owner | How long a map token works. Longer means fewer renewals; it must be longer than the renewal margin. | BasemapApi | - | BasemapTokenOptions.TokenLifetimeMinutes |
| <a id="nasha-basemap-renewalmarginminutes"></a>Renewal margin | `Nasha:Basemap:RenewalMarginMinutes` | Value | 15 minutes | 1 to 60 | minutes | Wired | Owner | The map renews its token this long before it ends. | BasemapApi | - | BasemapTokenOptions.RenewalMarginMinutes |
| <a id="nasha-basemap-ratelimitperminute"></a>Token rate limit | `Nasha:Basemap:RateLimitPerMinute` | Value | 60 per minute per IP | 5 to 600 | per minute per IP | Wired | Owner | Requests per minute from one address before it is refused. | BasemapApi | - | BasemapTokenOptions.RateLimitPerMinute |
| <a id="nasha-basemap-containername"></a>Basemap container | `Nasha:Basemap:ContainerName` | Fact | basemap | 1 to 500 characters | - | Shown only | nobody here | The blob container the tiles live in. | none yet | - | BasemapTokenOptions.ContainerName |

### Site limits

| Setting | Key | Kind | Default | Range or choices | Unit | Status | Who may edit | What it does | Used by | Notes | Source |
|---|---|---|---|---|---|---|---|---|---|---|---|
| <a id="nasha-site-apicallsinflight"></a>API calls in flight per page | `Nasha:Site:ApiCallsInFlight` | Value | 3 calls | 1 to 10 | calls | Coming soon | Owner | Keeps a page load within the Functions app's memory. | none yet | - | site-design §8; decision #78 |
| <a id="nasha-logbook-hardmaxpagesize"></a>Hard page size limit | `Nasha:Logbook:HardMaxPageSize` | Fact | 1000 | 1 to 500 characters | - | Shown only | nobody here | No setting can raise a page above this. | none yet | - | LogbookOptions.HardMaxPageSize |
| <a id="nasha-logbook-latestnotes"></a>Newest notes on a project | `Nasha:Logbook:LatestNotes` | Value | 5 notes | 5 to 100 | notes | Wired | Owner | Notes shown before "Show older notes". | LogbookApi | - | architecture §8 latestNotes |
| <a id="nasha-site-publicratelimitperminute"></a>Rate limit on public pages | `Nasha:Site:PublicRateLimitPerMinute` | Value | 60 per minute per IP | 10 to 1000 | per minute per IP | Wired | Owner | Protects the site from floods of requests. | StatsApi | - | Q6 |

### Testing

| Setting | Key | Kind | Default | Range or choices | Unit | Status | Who may edit | What it does | Used by | Notes | Source |
|---|---|---|---|---|---|---|---|---|---|---|---|
| <a id="nasha-testing-showsimulatedvessel"></a>Show simulated vessel | `Nasha:Testing:ShowSimulatedVessel` | Value | off | on or off | - | Coming soon | Owner | Adds the simulator's boat and marks its alarms [SIM]. | none yet | provisional default | Q12; decision #26 |

### Data

| Setting | Key | Kind | Default | Range or choices | Unit | Status | Who may edit | What it does | Used by | Notes | Source |
|---|---|---|---|---|---|---|---|---|---|---|---|
| <a id="nasha-data-export"></a>Export everything | `Nasha:Data:Export` | Action | Export | 1 to 500 characters | - | Coming soon | Owner | A download of all logbook data you can read. | none yet | - | Q17 |
| <a id="nasha-data-reset"></a>Reset settings to defaults | `Nasha:Data:Reset` | Action | Reset… | 1 to 500 characters | - | Coming soon | Owner | Puts every value on this page back. Asks to confirm first. | none yet | - | new |

<a id="area-about"></a>

## About

### This build

| Setting | Key | Kind | Default | Range or choices | Unit | Status | Who may edit | What it does | Used by | Notes | Source |
|---|---|---|---|---|---|---|---|---|---|---|---|
| <a id="nasha-about-version"></a>Version | `Nasha:About:Version` | Fact | unknown | 1 to 500 characters | - | Shown only | nobody here | The site and API release. | none yet | - | build info |
| <a id="nasha-about-build"></a>Build | `Nasha:About:Build` | Fact | unknown | 1 to 500 characters | - | Shown only | nobody here | The commit this was built from. | none yet | - | build info |
| <a id="nasha-about-environment"></a>Environment | `Nasha:About:Environment` | Fact | unknown | 1 to 500 characters | - | Shown only | nobody here | Where this is running. | none yet | - | NashaOptions.Environment |

### How it is set up

| Setting | Key | Kind | Default | Range or choices | Unit | Status | Who may edit | What it does | Used by | Notes | Source |
|---|---|---|---|---|---|---|---|---|---|---|---|
| <a id="nasha-about-functionsmemory"></a>Functions memory | `Nasha:About:FunctionsMemory` | Fact | 2048 MB | 1 to 500 characters | - | Shown only | nobody here | One instance on Flex Consumption. | none yet | - | Infra/modules/functionApp.bicep instanceMemoryMB |
| <a id="nasha-about-functionsconcurrency"></a>Functions concurrency | `Nasha:About:FunctionsConcurrency` | Fact | 16 | 1 to 500 characters | - | Shown only | nobody here | Requests one instance handles at once. | none yet | - | site-design §8 |
| <a id="nasha-about-cosmosthroughput"></a>Cosmos throughput | `Nasha:About:CosmosThroughput` | Fact | 1000 RU/s | 1 to 500 characters | - | Shown only | nobody here | Shared by the logbook and telemetry containers. | none yet | - | Infra/modules/cosmos.bicep freeTierThroughput |
| <a id="nasha-about-monthlybudget"></a>Monthly budget | `Nasha:About:MonthlyBudget` | Fact | $150 | 1 to 500 characters | - | Shown only | nobody here | The Visual Studio credit. Changed in Bicep, not here. | none yet | - | Infra/main.bicep budgetAmount |
| <a id="nasha-about-egressalert"></a>Egress alert | `Nasha:About:EgressAlert` | Fact | 20 GB a day | 1 to 500 characters | - | Shown only | nobody here | Blob egress a day that raises an alert. | none yet | - | Infra/main.bicep egressAlertGb |
| <a id="nasha-about-azureregion"></a>Azure region | `Nasha:About:AzureRegion` | Fact | East US 2 | 1 to 500 characters | - | Shown only | nobody here | Everything runs in one resource group. | none yet | - | tech-stack §6 |

<a id="constants-not-settings"></a>

## Constants (not settings)

These limits are **fixed in the code and are not settings**: the settings page does not show them, an owner cannot change them, and changing one is a code change. They are listed here so they can be tracked. Each value is read from the constant itself, so this list cannot drift. To list a new one, put `[FixedLimit(...)]` on the constant and run `NashaApp settings docs`.

**139 constants.**

### Privacy and public output

| Constant | Value | What it does |
|---|---|---|
| `PrivacyZones.MaxZones` | 50 zones | Most privacy zones the settings list holds; must equal PublicTrackingOptions.MaxPrivacyZones |
| `PublicPassagesApi.CacheControlRulesOff` | no-store | Cache header of the public passages answer while the privacy rules are off |
| `PublicPassagesApi.CoordinateDecimals` | 4 decimals | Decimal places in the public passages answer |
| `PublicPassagesBuilder.FutureTolerance` | 15 minutes | A GPS fix or Leg dated further ahead of the clock than this has an untrusted time |
| `PublicPassagesBuilder.MaxPassages` | 100 passages | Most passages in the public record; the newest are kept |
| `PublicPassagesBuilder.MaxPlausibleSpeedKnots` | 40 kn | A step between two GPS fixes faster than this is a jump: no line is drawn through it |
| `PublicPassagesBuilder.MaxPointsPerPassage` | 100 points | Most points in one public passage; the line is simplified until it fits |
| `PublicPassagesBuilder.MinStepMetres` | 25 m | GPS fixes with no time between them are a jump only if further apart than this |
| `PublicPassagesBuilder.OutputDecimals` | 4 decimals | Decimal places kept in a published coordinate (about 11 m) |
| `PublicPassagesBuilder.StartToleranceM` | 20 m | First simplification tolerance of a public passage; it doubles until the passage fits |
| `PublicPassagesBuilder.ZoneSegmentMarginNm` | 0.2 nm | Extra distance beyond a privacy zone's radius inside which GPS fixes are dropped from a public passage |
| `PublicTrackingOptions.MaxPrivacyZones` | 50 zones | Most privacy zones the public tracking options accept; must equal PrivacyZones.MaxZones |

### Position data and processing

| Constant | Value | What it does |
|---|---|---|
| `GeoNamesCountries.FarMetres` | 22224 m | How far the nearest GeoNames place with a country may be, second try (12 nautical miles); farther is open ocean |
| `GeoNamesCountries.NearMetres` | 3000 m | How far the nearest GeoNames place with a country may be, first try, for the country of a segment |
| `GpsFix.MaxFutureSkew` | 1 day | A GPS fix dated further ahead of the clock than this is rejected at ingest |
| `GpsFixIngest.ChunkSize` | 2000 GPS fixes | GPS fixes written to the store in one call |
| `GpsFixIngest.MaxRawPayloadBytes` | 67108864 bytes | Largest raw import file accepted; a larger one is refused (64 MiB) |
| `GpsFixReads.Window` | 31 days | The span of GPS fixes read in one store query for the public passages and lifetime stats |
| `PassageLogProcessor.ReadWindow` | 31 days | The span of GPS fixes read in one query when the segments are built |
| `PlaceNameRules.AnchorageMetres` | 1000 m | How far an anchorage may be from a Stay's centre to name it |
| `PlaceNameRules.BayMetres` | 3000 m | How far a bay may be from a Stay's centre to name it |
| `PlaceNameRules.HarbourMetres` | 1000 m | How far a harbour may be from a Stay's centre to name it |
| `PlaceNameRules.IslandMetres` | 3000 m | How far an island may be from a Stay's centre to name it |
| `PlaceNameRules.MarinaMetres` | 300 m | How far a marina may be from a Stay's centre to name it |
| `PlaceNameRules.PointMetres` | 3000 m | How far a point or headland may be from a Stay's centre to name it |
| `PlaceNameRules.SmallTownMetres` | 1000 m | How far a town below that population may be from a Stay's centre to name it |
| `PlaceNameRules.TownMetres` | 5000 m | How far a town may be from a Stay's centre to name it |
| `PlaceNameRules.TownMinPopulation` | 1000 | The population from which a town names a Stay at any distance within its radius |
| `ProcessRequestHandler.MaxAttempts` | 3 attempts | Tries for one queued processing request (matches maxDequeueCount in host.json) |
| `ProcessRequests.MergeAttempts` | 5 attempts | Tries to merge a processing request into the run record when it keeps changing |
| `ProcessRunner.LockAttempts` | 3 attempts | Tries to take the run lock when the record keeps changing |
| `SettingsService.MaxChanges` | 20 changes | Recent settings changes kept in the change history |
| `TrackingApi.LatestDaysToTry` | 7 days | How many of the newest days with GPS fixes are tried for the latest GPS fix |
| `TrackingApi.MaxGpsFixes` | 100000 GPS fixes | Most GPS fixes the tracks answer reads; over this the caller must narrow the range |
| `TrackingApi.MaxPoints` | 5000 points | Most points returned across all legs; the tolerance grows until the answer fits |
| `TrackingApi.StartToleranceM` | 20 m | First simplification tolerance of the tracks answer; it doubles until the answer fits |

### Requests, caches and page sizes

| Constant | Value | What it does |
|---|---|---|
| `AlertsRoutes.MaxEmailBytes` | 512 bytes | Largest body the alert email call accepts |
| `AlertsRoutes.MaxEmptyBodyBytes` | 256 bytes | Largest body the alarm routes that need none accept |
| `AlertsRoutes.MaxReturnBytes` | 1024 bytes | Largest body the Pushover return call accepts |
| `AlertsRoutes.MaxTokenBytes` | 256 bytes | Largest body the Pushover token call accepts |
| `ApiTiming.SlowThreshold` | 3 seconds | An API call slower than this is logged as slow |
| `BasemapApi.ListingCacheLifetime` | 5 minutes | How long the list of map files in the container is cached |
| `BoatTokenValidator.MaxHeaderLength` | 16384 characters | Longest authorization header a boat request may send |
| `ClientLogApi.MaxRequestBytes` | 2048 bytes | Largest body the client log call accepts |
| `ClientLogApi.PerCallerLimit` | 30 entries | Client log entries accepted from one caller per minute, per server instance |
| `ClientLogApi.TotalLimit` | 120 entries | Client log entries accepted from all callers together per minute, per server instance |
| `ClientPrincipalHeader.MaxEncodedLength` | 8192 characters | Longest sign-in principal header accepted; a longer one is refused unread |
| `ClientPrincipalHeader.MaxRoles` | 16 roles | Most roles a sign-in principal may carry |
| `KeyVaultSecretStore.CacheSeconds` | 60 seconds | How long a secret read from Key Vault is kept in memory before it is read again |
| `LogbookApi.MaxRequestBytes` | 32768 bytes | Largest body the logbook calls accept |
| `LogbookApi.SearchesPerMinute` | 20 searches | Logbook searches one signed-in person may run per minute, per server instance |
| `LogbookLimits.DashboardPanelSize` | 10 items | Items on each logbook dashboard panel |
| `LogbookLimits.MaxAttachmentBytes` | 209715200 bytes | Largest PDF the local development upload endpoint accepts, whatever the Largest PDF setting says |
| `LogbookSearch.MaxQueryLength` | 100 characters | Longest logbook search text |
| `LogbookSearch.MaxResults` | 500 projects | Most projects one logbook search returns |
| `LogbookSearch.MaxWords` | 8 words | Most words in one logbook search |
| `PassageVisibilityRoutes.MaxRequestBytes` | 256 bytes | Largest body the passage visibility call accepts |
| `PassageVisibilityRoutes.MaxSegmentIdLength` | 128 characters | Longest segment id the passage visibility call accepts |
| `PeopleListings.MaxTake` | 50 people | Most people one people list call returns |
| `ProcessRoutes.MaxRequestBytes` | 1024 bytes | Largest body the Process positions call accepts |
| `PublicPassagesApi.CacheControl` | public, max-age=300 | How long browsers and the edge may keep the public passages answer |
| `PublicPassagesApi.CacheLifetime` | 1 minute | How long the public passages answer is kept in memory per instance |
| `PublicPassagesApi.FailureCacheLifetime` | 5 seconds | How long a failed or corrupt public passages computation is remembered |
| `PublicSiteApi.CacheControl` | public, max-age=60 | How long browsers and the edge may keep the public site values answer |
| `PublicSiteApi.CacheLifetime` | 1 minute | How long the public site values answer is kept in memory per instance |
| `PushoverLimits.MaxBodyLength` | 1024 characters | Longest message body Pushover accepts |
| `PushoverLimits.MaxExpireSeconds` | 10800 seconds | Longest time Pushover keeps repeating an emergency message |
| `PushoverLimits.MaxRepeats` | 50 repeats | Most times Pushover repeats one emergency message |
| `PushoverLimits.MaxTitleLength` | 250 characters | Longest message title Pushover accepts |
| `PushoverLimits.MinPollSeconds` | 5 seconds | Fastest the site reads a Pushover receipt |
| `PushoverLimits.MinRetrySeconds` | 30 seconds | Shortest repeat interval Pushover accepts for an emergency message |
| `RequestTimer.MaxPhases` | 8 phases | Most timing phases one API call records |
| `RolesApi.MaxRequestBytes` | 65536 bytes | Largest body the sign-in roles call accepts |
| `SettingsApi.MaxRequestBytes` | 32768 bytes | Largest body the settings calls accept |
| `SettingsReader.CacheLifetime` | 30 seconds | How long stored settings are cached before they are read again |
| `StatsApi.CacheControl` | public, max-age=60 | How long browsers and the edge may keep the lifetime stats answer |
| `StayKindRoutes.MaxRequestBytes` | 256 bytes | Largest body the stay kind call accepts |
| `StayKindRoutes.MaxSegmentIdLength` | 128 characters | Longest segment id the stay kind call accepts |
| `TestAlarmLimits.CooldownSeconds` | 120 seconds | How long after one test alarm finishes the next one may be sent |
| `TestAlarmLimits.HistoryKept` | 5 tests | How many finished test alarms are kept to show |
| `TestAlarmRoutes.MaxRequestBytes` | 256 bytes | Largest body the Send test alarm call accepts |
| `UntrustedText.MaxLogLength` | 128 characters | Longest untrusted text written to a log line; longer text is cut |

### Clocks and lifetimes

| Constant | Value | What it does |
|---|---|---|
| `BasemapApi.ClockSkew` | 5 minutes | How far before now a map tile signature starts, so a slow client clock still works |
| `BlobMediaStore.ClockSkew` | 5 minutes | How far before now a media link starts, so a slow client clock still works |
| `BlobMediaStore.KeyLifetime` | 4 hours | How long a media access key lasts |
| `BoatTokenValidator.ClockSkew` | 1 minute | Clock difference allowed when checking a boat token |
| `PersonRecord.RefreshAfter` | 1 day | A person record is rewritten when the new sign-in is more than this later than the stored one |
| `PushoverAttempts.Lifetime` | 15 minutes | How long a Pushover subscribe or unsubscribe link stays valid after the person pressed the button |

### Logbook text and size limits

| Constant | Value | What it does |
|---|---|---|
| `LogbookLimits.AttachmentOverheadBytes` | 512 bytes | Stored size assumed for one attachment apart from its text |
| `LogbookLimits.MaxAttachmentsDocumentBytes` | 1800000 bytes | Estimated stored size allowed for one note's attachments, so a note stays under the database item limit |
| `LogbookLimits.MaxAttachmentsPerNote` | 1000 attachments | Most files and links one note can hold |
| `LogbookLimits.MaxBlockedReasonLength` | 500 characters | Longest blocked reason |
| `LogbookLimits.MaxCaptionLength` | 300 characters | Longest attachment caption |
| `LogbookLimits.MaxDescriptionLength` | 4000 characters | Longest project description |
| `LogbookLimits.MaxFileNameLength` | 255 characters | Longest attachment file name |
| `LogbookLimits.MaxLinkTitleLength` | 120 characters | Longest note link title |
| `LogbookLimits.MaxLinkUrlLength` | 2048 characters | Longest web address in a note link |
| `LogbookLimits.MaxNoteTextLength` | 4000 characters | Longest note text |
| `LogbookLimits.MaxNotesPerProject` | 500 notes | Most notes one project can hold |
| `LogbookLimits.MaxTaskNameLength` | 200 characters | Longest task name |
| `LogbookLimits.MaxTaskNotesLength` | 4000 characters | Longest task notes |
| `LogbookLimits.MaxTasksPerProject` | 100 tasks | Most tasks one project can hold |
| `LogbookLimits.MaxTitleLength` | 200 characters | Longest project title |

### Timeouts and retries

| Constant | Value | What it does |
|---|---|---|
| `AcsAlertMailer.RetryDelaySeconds` | 2 seconds | How long to wait before sending an alarm email again after a server error |
| `CosmosClientSettings.MaxRetryAttemptsOnRateLimitedRequests` | 3 retries | Retries of a database request the service throttled |
| `CosmosClientSettings.MaxRetryWaitTimeOnRateLimitedRequests` | 10 seconds | Longest total wait while retrying throttled database requests |
| `CosmosClientSettings.RequestTimeout` | 10 seconds | Longest wait for one database request |
| `CosmosGpsFixStore.MaxParallelPartitions` | 8 partitions | Partitions of GPS fixes written at the same time |
| `CosmosGpsFixStore.MaxRetryAfter` | 30 seconds | Longest wait honoured when the database says to retry later |
| `CosmosGpsFixStore.MaxThrottleRetries` | 6 retries | Retries of a throttled GPS fix write or delete |
| `CosmosLifetimeStatsStore.MaxWriteAttempts` | 3 attempts | Tries to save the lifetime stats record when two writers collide |
| `CosmosLogbookStore.FinishTimeout` | 1 minute | How long finishing a project delete may run after the caller gives up |
| `CosmosLogbookStore.MaxSweepRounds` | 10 rounds | Rounds of deleting the children of a deleted project until none are left |
| `CosmosPeopleStore.MaxWriteAttempts` | 3 attempts | Tries to save a person record when two writers collide |
| `CosmosSegmentStore.MaxWriteAttempts` | 3 attempts | Tries to save the segments when two writers collide |
| `CosmosSettingsStore.MaxWriteAttempts` | 5 attempts | Tries to save a setting when two writers collide |
| `EntraConnector.SignInTimeout` | 30 seconds | Longest wait for an Azure sign-in token or a directory call |
| `EntraConnector._refreshBefore` | 5 minutes | A cached directory token is renewed this long before it expires |
| `GraphEntraDirectory.MaxTries` | 4 attempts | Tries for one directory call that is throttled or unavailable |
| `GraphEntraDirectory._longestRetryWait` | 1 minute | Longest wait between tries of a directory call |
| `LogbookApi.AuditAppendTimeout` | 30 seconds | How long an audit log write may run after the caller disconnects |
| `LogbookApi.MutationAttempts` | 8 attempts | Tries to save a note when several photos upload at once and race |
| `PushoverLimits.AttemptTimeoutSeconds` | 15 seconds | How long one try of a Pushover call may take |
| `PushoverLimits.RetryAttempts` | 2 retries | How many times a Pushover call is tried again after a server error or a timeout |
| `PushoverLimits.RetryDelaySeconds` | 5 seconds | How long to wait before trying a Pushover call again after a server error |
| `PushoverLimits.TotalTimeoutSeconds` | 50 seconds | How long a Pushover call may take in all, with its retries |
| `SettingValidator._patternTimeout` | 0.2 seconds | Longest time one setting text pattern may take to match |
| `SqliteDatabase.BusyTimeout` | 30 seconds | How long a writer waits for another process's write in the local database |

### Audit log

| Constant | Value | What it does |
|---|---|---|
| `AuditLimits.MaxChangedFields` | 50 fields | Most changed fields in one audit entry |
| `AuditLimits.MaxFieldNameLength` | 100 characters | Longest changed field name in an audit entry |
| `AuditLimits.MaxTargetIdLength` | 200 characters | Longest target id in an audit entry |
| `BlobAuditLog.MaxPartsPerDay` | 100 files | Most files one day of the audit log may spill into |
| `TestAlarmLimits.MaxAuditName` | 40 characters | Longest person name written to the audit log for a test alarm |

### Command line only

| Constant | Value | What it does |
|---|---|---|
| `CleanOrphansCommand.MaxDeletionsPerRun` | 500 files | Most files one clean-orphans run deletes |
| `CleanPendingCommand.Attempts` | 3 attempts | Tries to remove a stale pending attachment from a busy note |
| `SettingsCommands.MaxFileBytes` | 65536 bytes | Largest zones file the settings command reads; a larger one is refused unread |
| `SettingsFile.MaxImportBytes` | 262144 bytes | Largest settings file import reads; a larger one is refused unread |
| `UsersRemoveCommand.PurgeTries` | 4 attempts | Tries to purge a removed person while the directory still answers not found |
| `UsersRemoveCommand.PurgeWait` | 5 seconds | Wait between purge tries |
