# SV Nasha — Requirements

> Status: **DRAFT for review**, collected 2026-12-06 (S3, S4, S9 reworded 2026-12-11 to match the code, decision #106)
> (A8 and A8a updated 2026-12-09, decision #61;
> P1 updated 2026-12-09, decisions #40 and #57;
> S7 and F7 updated 2026-12-09, decision #58;
> S7 exception for note photos 2026-12-10, decision #75;
> X6 audit note 2026-12-08).
> Sources: Shannon's concept PDF ([`docs/design/concepts/50 Nasha Exterior Graphics.pdf`](../design/concepts/50%20Nasha%20Exterior%20Graphics.pdf)), and discussion with Navin.
> Scope right now: **the server**, plus what it requires of the website.
> The devices on the boat are out of scope (see §14).
> Each requirement marked *(server contract)* states what the boat must do.
> The boat will be built to meet that.

---

## 1. Overview

**SV Nasha** (Sailing Vessel Nasha) is a 2020 Lagoon 42 catamaran. Her hailing port is Seattle, WA, and she is **currently in Florida**.
The site must not assume one cruising area.
Weather, tides, regulations and border crossings depend on wherever the boat is.

This website is:

1. The boat's **public face**: a beautiful landing page, a blog, and public stats.
2. A **private logbook**: projects, maintenance, logs, documents, photos and costs.
3. A **monitoring and control link** to the boat: live data, alarms to phones, and remote commands.

**Success criteria:** a complete, searchable, shareable history of everything done to and with Nasha. Safety alarms that don't fail silently. Low running costs and easy upkeep.

**The name:** **Na** from Navin + **Sha** from Shannon.

## 2. Users and access

| ID | Requirement |
|---|---|
| A1 | **Public:** anyone, no sign-in. Expected scale: **hundreds** of viewers. Sees the landing page, blog, public stats, and anything marked Public. |
| A2 | **Crew (semi-private):** signed-in, invited users. Expected scale: **tens**. Sees the exact live location and anything marked Crew or Public. |
| A3 | **Editors:** **a few** people. Can create and edit projects, tasks, logs, documents, photos and blog posts, and send commands to the boat. |
| A4 | **Owner/admin:** Navin. Manages users, roles and boat devices. Roles are Entra app roles, assigned in the Entra admin center (decision #35). |
| A5 | **Visibility by area and role (decision #36):** each area of the site has a fixed list of roles that can see it and that can edit it (the area table in [architecture §4](../architecture/architecture.md)). Items carry no visibility setting of their own. The server checks the role on every request, and Static Web Apps route rules gate each area's pages. *(Was: Public, Crew or Private per item, default Private.)* |
| A6 | Crew and editors sign in without creating a new account: Google, Apple, Microsoft or a one-time email code. |
| A7 | **No second sign-in factor (decision #34):** everyone, editors and the owner included, signs in with an email one-time code. The protection is the email account's own two-factor sign-in, plus server checks on every request and an audit trail (X4). *(Was: two-factor sign-in required for editors and the owner.)* |
| A8 | **Lookout role** (earlier called Shore contact, renamed in decision #61): the person ashore keeping an eye out for the boat. Separate from Crew. Sees the emergency information page (N12), float plans (N9) and the exact position **in real time, always** (2026-12-10: the same location rights as Crew, privacy zones apply to the public only), and nothing else: no logbook, money, documents or settings. |
| A8a | **Guest (decision #61):** anyone signed in who holds no role. Rights exactly as the public (A1): no private area, no extra page, no money, no documents. Implicit, never assigned by hand, replaced by any real role (A2-A4, A8). |
| A9 | **Account recovery and sessions:** <ul><li>a sealed **backup owner account**, so the owner can never be locked out</li><li>a list of signed-in sessions that can be revoked</li><li>email alerts on new sign-ins</li></ul> |
| A10 | **Consent before people appear publicly:** guests, crew, and **especially children**, appear in Public content only with their consent, recorded per person. Faces can be blurred, or the person left untagged. |

## 3. Brand and visual design

| ID | Requirement |
|---|---|
| D1 | The visual identity follows **page 4** of Shannon's concept PDF: <ul><li>the navy serif "NASHA" wordmark, with wave-flourish A crossbars, and "SEATTLE, WA" set beneath</li><li>the interlocking navy and teal wave emblem (use it as the site icon)</li><li>the crossing-curve lattice from the mainsail</li><li>the teal-to-deep-blue gradients and crossing ribbons</li></ul> |
| D2 | **Never use pages 6 and 7** (the red, orange and purple scheme). |
| D3 | The other pages are inspiration only: <ul><li>p1: a teal-to-indigo gradient with the logo centred</li><li>p2: oversized see-through numerals over a photo</li><li>p3 and p5: variants of the blue scheme</li><li>p8: a photo collage</li></ul> |
| D4 | Use Shannon's **original vector files** for the wordmark and emblem (Illustrator, SVG or PDF). *Pending: Navin to obtain them.* |

## 4. Landing page

| ID | Requirement |
|---|---|
| L1 | A **beautiful** landing page. It's the boat's public face. |
| L2 | The name is shown as "SV Nasha", meaning Sailing Vessel Nasha. |
| L3 | Tells the name's story: **Na**vin + **Sha**nnon. |
| L4 | Shows what "Nasha" means in several languages, in this order and in their native scripts: <ol><li>Russian, Ukrainian, Bulgarian (наша) and Serbian, Croatian, Slovak (naša): a sentence on the feminine possessive "our / ours"</li><li>Hindi and Sanskrit (नशा): a sentence on a deep, intoxicating passion. Spell it नशा, never नाश, which means "destruction".</li><li>Persian (نشئه): a sentence on "judge", "intoxication" or "ecstasy"</li><li>Arabic (نشأ): a sentence on "alive", "full of life" and the root n‑sh‑ʼ. *Confirm with a native speaker before launch.*</li></ol> |
| L5 | Starts with the photos in the concept PDF: the bow sailing photo (p2), the couple's selfie, the two cats, and the sunset from the bow (p8). Replace them with full-resolution originals when available. |
| L6 | Editors can add more photos later through the website, without code changes. |
| L7 | A **"Crew" section** featuring Navin, Shannon and the two ship's cats: **Irish**, the black cat, and **Saoirse**, the medium-haired cat (pronounced "SEER-sha", Irish for "freedom"). Both are female. Photos of both are in the concept PDF (p8). |
| L8 | The **stats page** carries the **season timelapse** card (S9) as a highlight; the landing page has none (decision #102); what is built is under S9. |
| L9 | **Stats bar:** counters on the landing page, for example miles sailed, passages, nights at anchor, countries visited. They are **calculated from the logged data** (S8), not typed in by hand, and follow the privacy rules. |
| L10 | The top of the landing page can be a **photo or a short background video**. The video must be compressed and have a still image to show while it loads, and phones on slow connections get the still image instead. |
| L11 | **Landing page sections**, with Blue Buddha Adventures as a reference: <ul><li>a grid of recent posts and journal entries</li><li>an "About us" teaser with short bios</li><li>category cards</li><li>a footer with social links (Facebook, Instagram, YouTube) and email sign-up</li></ul> |
| L12 | **Fonts and right-to-left text** for the meanings in L4: Devanagari, Cyrillic, and Arabic script (Arabic, Persian), with proper right-to-left layout. Load only the characters needed, so the fonts stay small. |

## 5. Public content and location privacy

| ID | Requirement |
|---|---|
| B1 | A **blog** for the public. Editors write the posts, which can include photos. A published post is public; drafts are seen by Editors and the Owner only (decision #36). Shared links show proper previews (title, image, summary). |
| B2 | **Journal:** short updates (a note and photos) for followers. Lighter than a blog post. Public once published (decision #36). |
| B3 | **Organising the blog:** <ul><li>categories and tags</li><li>**series**, for example "Refit, Part I and II"</li><li>authors with bios</li><li>estimated read time</li><li>search</li><li>share buttons</li><li>an **RSS feed**</li></ul> |
| B4 | **Email sign-up** for new blog posts and journal entries. People confirm their address before being added, and every email has a one-click unsubscribe. |
| B5 | **No blog comments at launch** (decided 2026-12-07). They may be added later if readers ask, and would need moderation and spam filtering. |
| B6 | **Hold a post until after departure:** a blog post or journal entry can wait to publish until the boat has left the place it describes, plus the usual delay (S3). |
| B7 | **Publishing tools:** drafts, scheduled publishing, preview, revision history, and **autosave that survives a dropped connection**. |
| S1 | A **public stats page** showing: <ul><li>the general location</li><li>general travel plans</li><li>boat stats such as power use, solar output and distance sailed</li></ul> Anything that doesn't harm privacy can be public. *Status 2026-12-11: the general plans text is an Owner setting served by the anonymous `GET /api/public/site` ([public site values](../architecture/public-site-values.md), decision #104); the region name is still a fixed copy.* |
| S2 | **Public location privacy** (updated 2026-12-11, decision #94: the boat's AIS is public, so the privacy is best effort and kept simple): <ul><li>The public sees **past passages only**, each as a line of real recorded GPS fixes rounded to about 11 m, after the delay (S3). Never the current position, and nothing inside a privacy zone (S4). Updated 2026-12-11 (decision #103): the rules are applied when the page asks, from the stored Legs, so a new Leg, a hide or a changed setting shows without a rebuild.</li><li>**Never add random jitter**, because averaging repeated readings reveals the true position.</li><li>There are no regions or grid squares and no hysteresis: they would hide nothing that the AIS does not already show (S11).</li></ul> |
| S3 | An anchorage's **exact location and track become public only after departure**, with a delay the owner sets in whole minutes (range and default: [settings reference](../guides/settings-reference.md#nasha-public-delayminutes); updated 2026-12-11, decision #98). The newest Leg and any Leg still open are never public, and a Leg that comes within the hold-back distance of where the boat is or may be is held back (rules: [GPS fix processing §6.2](../architecture/gps-fix-processing.md#62-the-rules-in-the-order-the-builder-applies-them)). **A delay of 0 switches the public privacy rules off**: the owner's deliberate choice, confirmed when saved and shown on the settings page; the newest and the open Leg then show too. *Updated 2026-12-12 (decision #107): the places the boat stayed (Stays) are published too, each with its kind (anchor, mooring or marina), through the same rules in the same order as the Legs; the newest Stay and an open Stay are never public, even with the rules off.* |
| S4 | **Privacy zones**, for example the home marina or private moorings (updated 2026-12-11). Tracks are trimmed at the edge of a zone plus a small margin, using real GPS fixes, and a passage that crosses a zone is split. While the privacy rules are on, these places are never public, and with no zone saved the public sees no passage at all; with the delay at 0 (S3) zones are not applied. *Updated 2026-12-12 (decision #107): a Stay is dropped when its circle touches a zone plus the margin.* |
| S5 | The owner can **hide or override** the public location at any time, for example "Somewhere in the Gulf Islands". *Status 2026-12-11: the **hide half is built**: the Owner can hide any single passage from the public, and show it again, with one click on its card (a field on the Leg, decision #100, read live by the public passages, decision #103; [GPS fix processing §6.9](../architecture/gps-fix-processing.md#69-hiding-a-passage-s5)). The **override text is not built**. Updated 2026-12-12 (decision #107): a Stay has its own eye, the same field and route as a Leg's, and hiding a Leg does not hide the Stay at its ends.* |
| S6 | Crew and the Lookout (A8) see the **exact, live** location, including inside a privacy zone. |
| S7 | **Strip location data (EXIF GPS) from photos** that are Public or Crew. The browser re-encodes every photo before upload, so the stored file has none; originals are not kept. Where and when a photo was taken is kept as separate capture data that only Owner and Editors can see (decision #58). **Exception, 2026-12-10 (decision #75, Navin's explicit choice):** photos attached to logbook project notes keep their EXIF, GPS included, so every Logbook role (Owner, Editor, Crew, Lookout) can read the location from the file; Guests and the public still see nothing. S7 is **not repealed**: every Public photo, and every Crew photo outside the Logbook notes, must still be stripped, and the keep mode must not be reused for them. |
| S8 | **Lifetime stats and map:** total miles, **passages** (each Leg is one, decision #99), **nights at anchor, on moorings and in marinas** (stays are detected automatically from the track; a night is a local midnight in the zone where the boat is, found from its position and stored on the Stay, decision #112), countries visited, and **one map of every track**. The public version follows S2–S5. *Status 2026-12-11: miles and passages are measured; nights by kind and countries are **pending**, with no detector built yet (stays have no kind and there are no place names).* |
| S9 | **Timelapse, a headline feature:** replay a single passage, a season, or every track ever sailed as an animated track on the map. <ul><li>Speed controls and a timeline you can drag.</li><li>Journal entries and photos (B2) appear where they were taken.</li><li>Optional overlays: boat speed and wind.</li><li>A **season timelapse card appears on the stats page** (decision #102), not on the landing page. A season is a calendar year (in the boat's time zone for crew, in UTC for the public, decision #102); only Legs play, back to back, with every Stay cut out.</li><li>Replays can be shared through a link, and **later exported as a video** (MP4) for social media.</li><li>Public and shared replays follow the visibility and privacy rules (S2–S5): delayed, privacy zones trimmed out, and never the current anchorage.</li><li>The server pre-computes simplified tracks for each passage and season, so replays load quickly.</li></ul> *Status 2026-12-11: **built** is the season card on the stats page (a calendar year in the boat's zone, speed controls, colour by speed, a draggable timeline, the Live panel; [timelapse](../architecture/timelapse.md)). **Not built:** a single-passage replay, every track ever sailed, journal entries and photos on the map, speed and wind overlays, share links, MP4 export, and stored pre-computed tracks (the year is built per request from the stored Legs or the public passages).* |
| S10 | **Share links** for followers without an account. Each link is private, **can be revoked**, has an optional **expiry date** and **password**, and is limited to what you choose: live position, track, conditions, photos. Every use of a link is logged. |
| S11 | **AIS overrides location privacy:** while Nasha's AIS transmits, her exact position is public on MarineTraffic and similar sites, whatever S2–S5 hide. The site reminds the owner of this and suggests switching AIS to silent mode where that's legal and safe, for example at anchor or in a marina. Switching it is a boat-side job. |

## 6. Projects, tasks and logs

| ID | Requirement |
|---|---|
| P1 | **Projects:** title, description, category, priority, status, **date created** (recorded automatically), start date, completion date, **due date** (optional), budget, actual cost, notes and tasks. Notes are a dated log of entries, each with optional photos and documents (receipts, manuals) and web links, including YouTube videos that play after a click (decision #57); receipts and invoices are in the Money area (decision #40). Budget and cost are in the money area, seen by Editors and the Owner only (decision #36). Statuses: Planned, Active, **Blocked** (with the reason it's blocked, such as waiting for parts), Complete, Cancelled (decisions #39 and #54: Testing is a task, not a project status, and Active was called In Progress). |
| P2 | **Tasks** belong to a project: name, status, due date, person assigned, notes. |
| P3 | **Dashboard:** active, planned, blocked, completed, high-priority and recently updated projects. Also upcoming and overdue maintenance, active alarms, and boat status. |
| P4 | **Maintenance log:** quick entries with date, equipment, engine hours, **parts used**, **vendor**, cost, note and photos. Lighter than a project. |
| P5 | **Passage log:** built automatically from GPS fixes the boat sends every few seconds, with no input needed. Each passage records: <ul><li>departure and arrival, **named automatically** from the nearest place</li><li>track, distance and duration</li><li>**boat speed and wind speed, average and maximum**</li><li>engine hours per engine</li></ul> Editors can add notes and photos. On arrival, a **trip summary** is sent to whoever has subscribed (Pushover or email). |
| P6 | **Ship's log:** manual entries such as weather, events and people aboard, shown alongside the automatic passage entries. |
| P7 | **Search** across projects, tasks, logs, documents and notes. Results come only from areas the person's role can see (decision #36). Built so far: projects, tasks and notes, with a search box on `/logbook/` ([site design](../architecture/site-design.md)); logs and documents are not searched yet. |

## 7. Documents, photos and equipment

| ID | Requirement |
|---|---|
| F1 | **Documents:** PDF manuals, wiring diagrams, equipment documentation, invoices, survey reports. Each links to projects or equipment. Documents are seen by Editors and the Owner, except a Crew documents folder (decision #36). |
| F2 | **Photos:** before and after shots, installation records, equipment photos. Includes a gallery view and automatic thumbnails. |
| F3 | Browsers upload files directly to storage. Files larger than a typical phone photo must upload reliably. |
| F4 | **Equipment register:** name, make and model, serial number, install date, warranty, manuals, location aboard. Projects, maintenance and logs link to equipment, giving "everything ever done to the watermaker". Also stores **exact part numbers**, suppliers, and notes on fit. For example, Yanmar 4JH57 engine mounts differ between saildrive and shaft-drive versions, and many online parts tools list the wrong size. |
| F5 | Any document or item can have an **expiry date**, which sends reminders through the notification system (§9). |
| F6 | **"The Boat" page:** <ul><li>a specs table: length, beam, draft, mast clearance, displacement, sail areas, engines, tank capacities</li><li>**equipment and upgrades, built automatically** from the equipment register (F4)</li><li>a **refit and upgrade history** built from projects marked Public, with before and after photos</li></ul> Each item follows its own visibility setting. |
| F7 | **Uploading from a phone:** many photos at once, **uploads that resume** after a dropped connection, and conversion of **iPhone HEIC photos** (and HEVC video where needed) into formats browsers can show, done **in the browser**, which also shrinks each photo to under 1 MB. The originals are **not** kept (decision #58). |

### 7a. New crew

| ID | Requirement |
|---|---|
| CR1 | **"Sailing with us" section** for prospective and new crew. Public or Crew, set per page. It covers: <ul><li>**rules aboard**: safety, watch-keeping, alcohol and drugs, smoking, saving water and power, using the electric heads (what can't be flushed), quiet hours</li><li>**what to bring**: soft bags rather than hard cases, non-marking shoes, foul-weather gear, seasickness remedies, passport and visas</li><li>what the boat provides</li><li>shared costs and the food kitty</li><li>how to get to the boat</li><li>what happens if someone leaves early</li><li>**two cats live aboard**, Irish and Saoirse, so people with allergies need to know before they apply</li></ul> Editors maintain all of it. |
| CR2 | **Application form:** sailing experience, certifications, swimming ability, **medical conditions and allergies**, diet, medications, emergency contact, travel insurance, and the dates they're available. |
| CR3 | **Onboarding steps,** each with its status: <ol><li>invited or applied</li><li>reviewed by the owner</li><li>approved</li><li>documents signed (CR4)</li><li>a pre-arrival checklist completed (packing, travel, documents)</li><li>**Crew access (A2) switches on for the dates aboard** and is removed by the owner afterwards (decision #35: Entra app roles have no automatic end date)</li></ol> |
| CR4 | **Signing documents online,** for example a waiver and assumption of risk, a crew agreement, the rules aboard, photo and social media consent (A10), and medical disclosure with consent to emergency treatment. Each signature records: <ul><li>the typed name and the person's explicit agreement</li><li>the time, and the IP address and browser</li><li>**the exact version of the document**, with a hash of its content</li></ul> A **PDF copy** is emailed to both sides. When a document changes, crew sign it again. |
| CR5 | **Sensitive crew data** (passport details, medical information) is **encrypted** and visible only to the owner. Medical details are also shown to the Lookout during an emergency (N12). It's **deleted automatically** a set time after the trip, unless the person agrees to keep it. |
| CR6 | Crew details feed the **people aboard** list on float plans (N9), the emergency page (N12) and border-crossing crew lists (LP5). |
| CR7 | **Legal review:** a **maritime lawyer** should review the waiver and the crew agreement. One rule in particular: on a recreational boat, money from crew must stay a **voluntary share of actual trip costs** (fuel, food, supplies). Otherwise the boat may count as **carrying passengers for hire** under US Coast Guard rules, which requires a licensed captain. The site records contributions against actual costs. |

## 8. Maintenance and safety

| ID | Requirement |
|---|---|
| M1 | **Maintenance schedules:** a task is due **by date, by engine hours, or whichever comes first**. Twin engines mean everything is tracked **per engine, port and starboard**. |
| M2 | **Engine hours come in automatically** from Signal K (`propulsion.<port/starboard>.runTime`). Manual entry is also allowed. |
| M3 | Starting schedule template. Intervals come from the manufacturers' manuals, not defaults: <ul><li>engine oil and filters, impellers, fuel filters</li><li>saildrive oil, saildrive rubber seal</li><li>saildrive and hull anodes</li><li>standing rigging inspection and replacement</li><li>watermaker membrane</li><li>bottom paint and haul-out</li><li>hull cleaning, needed far more often in warm water such as Florida's</li></ul> |
| M4 | **Safety gear and paperwork expiry tracking:** <ul><li>life raft service</li><li>EPIRB registration and battery</li><li>flares</li><li>fire extinguishers</li><li>re-arming kits for inflatable life jackets</li><li>first aid kit</li><li>Coast Guard documentation renewal</li><li>state registration (Florida while she's there, otherwise Washington; check each state's rules for documented vessels)</li><li>insurance renewal, including the insurer's hurricane-season conditions</li></ul> |
| M5 | Items that are due or overdue appear on the dashboard and trigger notifications. |
| M6 | **Lagoon 42 inspection template**, based on what other owners have reported (for example Blue Buddha's refit write-ups). These are to check on Nasha, not assumed problems: <ul><li>standing rigging swages, including the diamond stays: look for corrosion and cracks under the swage</li><li>dinghy davits: stainless steel corroding from the inside and cracking</li><li>escape hatches: check for any Goiot recall that applies</li><li>deck hatch and saloon window seals, and the bonding of the aft windows</li><li>boom-end topping lift attachment: wear</li><li>steering cables, and the bolts on the rudder quadrant</li><li>engine mounts</li><li>whether shower and sink drains share a manifold with the bilge</li><li>charging of both starter batteries</li></ul> |

## 9. Alarms and notifications

| ID | Requirement |
|---|---|
| N1 | Alarms reach **both phones**: Navin's **iPhone** and Shannon's **Android**. *Status 2026-12-12: the **people half and the test alarm are built and tested** (open item 40, not deployed): each person subscribes to the Pushover alarm app from their Account page, the Owner chooses who is on the alert list and in what order, and a person's key stays off every response, log and audit entry ([alarm delivery](../architecture/alarm-delivery.md)). **Not built:** real alarm sources and the escalation's wiring.* |
| N2 | **Delivery:** <ul><li>**Pushover** for Navin and Shannon. Emergency priority for alarms (repeats until acknowledged). Low or normal priority for everyday updates.</li><li>Browser push and email are **optional extras** for other crew and viewers. Browser notifications on phones are unreliable (Navin's experience with Edge), so **alarms never depend on them**.</li></ul> *Status 2026-12-12: the Pushover client, the application token in Key Vault and the subscription are built and tested ([alarm delivery](../architecture/alarm-delivery.md), decision #105): a person subscribes or leaves on Pushover's own page and returns to `/alerts/subscribed/`, the Owner can give a person an informational alert email (never the deciding channel), and the test alarm rings everyone at emergency priority and reads the acknowledgements. No real alarm source calls the sender yet.* |
| N3 | **Delivery is pluggable:** a custom phone app, SMS or **webhooks** (events sent automatically to another service, such as an assistant or automation tool) can be added later without changing the server. Each person chooses which events they receive and how. |
| N4 | **Alarm types** (thresholds configurable): <ul><li>**Location:** anchor drag (the boat's own watch is the first alarm and the server's independent check the second, decision #80), boat moved outside its marina area (theft)</li><li>**Bilge:** bilge pump running more often than set, high water in the bilge</li><li>**Power:** shore power lost, batteries low</li><li>**Conditions:** wind above a set speed, heel above a set angle, fridge or freezer temperature</li><li>**Engine room:** smoke, CO or heat. These are supplementary and **never** replace the alarms on board.</li><li>**Link:** boat gone silent</li><li>**Passage:** float plan overdue</li><li>**Records:** maintenance or expiry due</li></ul> |
| N4a | **Make alarms aware of context to cut false alarms.** For example, if shower or sink water drains into the bilge (see M6), compare bilge-pump runs with use of the freshwater pump. **Monitor each battery separately**: the house bank and **both starter batteries**. |
| N5 | **Every alarm has:** <ul><li>a severity level</li><li>hysteresis or a gap before it can clear, so it doesn't flicker</li><li>acknowledgement</li><li>**escalation**: if it isn't acknowledged within X minutes, alert the next person (Navin → Shannon → a third contact)</li><li>quiet hours for low-priority alarms</li><li>a full history</li></ul> |
| N6 | Alarms raised on the boat, carried as Signal K `notifications.*`, are sent on to the phones. |
| N7 | **Two independent alarm paths.** The boat may also alert the phones directly, through the same Pushover app (client side, later). The server must still raise alarms that only it can detect, chiefly "boat gone silent". |
| N8 | **"Offline on purpose" mode:** for example, Starlink switched off overnight to save power. It suppresses the "boat gone silent" alarm for a set time and can be snoozed. |
| N9 | **Float plan:** before a passage, an editor enters the destination, expected arrival time and people aboard. If the boat hasn't arrived by that time plus a margin, the server **alerts a chosen Lookout**. |
| N10 | **Named-storm watch.** Follow National Hurricane Center forecasts. Alert when the boat's position, or a planned destination, falls inside a storm's forecast cone or wind-probability area. Link to the boat's **hurricane plan**: a document setting out where to go, the haul-out or tie-down arrangements, and the insurer's rules. |
| N11 | **Regular end-to-end alarm tests:** a weekly test alarm goes all the way from the server to every alarm recipient and must be acknowledged. Includes a "send test alarm" button, and a **separate alert when nobody acknowledges a test**. A broken alarm path must never go unnoticed. *Status 2026-12-11: the **"send test alarm" button is built** (the Owner rings every recipient at emergency priority and sees who acknowledged; [alarm delivery](../architecture/alarm-delivery.md), decision #105). **Not built:** the weekly timer (the setting is "Coming soon") and the separate alert when nobody acknowledges a test.* |
| N12 | **Emergency information page** for Crew and the Lookout. It holds what a search-and-rescue service asks for: <ul><li>MMSI and call sign, EPIRB ID</li><li>a description of the hull and its colours, with photos</li><li>life raft and safety gear</li><li>people aboard (from the float plan)</li><li>medical notes</li><li>emergency contacts</li></ul> It links to the current float plan (N9) and the latest position. |

## 10. Boat link (server side)

| ID | Requirement |
|---|---|
| T1 | The boat is online via **Starlink**. All connections **start from the boat and go out**. Nothing on the boat accepts connections from the internet. |
| T2 | **A check-in endpoint** *(server contract)*: the boat's gateway sends an HTTPS request **every few seconds**. Each request: <ul><li>uploads the latest data</li><li>reports the results of earlier commands</li><li>serves as a heartbeat</li></ul> The **reply contains any commands waiting** for the boat. |
| T3 | **Device authentication (decision #32):** every boat device has its **own credential**: an Entra app registration with a **certificate credential** whose private key never leaves the device. It gets short-lived **OAuth 2.0 access tokens** (client credentials) and sends them with every request. The server validates each token (issuer, audience, the `Boat.CheckIn` role, an allowed device) on every request. Each device can be revoked on its own. *(Was: mutual TLS with our own CA.)* |
| T4 | **Data uses the Signal K format** *(server contract)*. Data is stored by Signal K path, and Signal K's metric units are converted for display. |
| T5 | **Late, out-of-order and buffered data is accepted.** The original timestamps are kept and duplicates are discarded. This lets the gateway catch up after an outage. |
| T6 | **Remote control:** commands are Signal K PUT requests (a path and a value). <ul><li>Only **editors and the owner** can send them, checked on the server for every command (decision #34: no second factor).</li><li>Every command **expires** and is never carried out late.</li><li>Every command is **recorded**: who sent it, when, and the boat's reply.</li><li>Commands can't be replayed, and running the same one twice has no extra effect.</li></ul> The gateway on the boat keeps the final say, with its own list of allowed commands and safety limits (client side, later). |
| T7 | **Boat state:** the server keeps what the website wants (for example "anchor alarm armed, 40 m radius", set only in the boat's own UI, decision #80) alongside what the boat reports, and shows any difference. |
| T8 | Raw high-rate data is kept for a limited time. Summarised data, passages and summary statistics are kept for good. |
| T9 | The server **warns before a device's credential (its certificate on the app registration) expires**. |
| T10 | **Choose what is recorded:** the owner picks which Signal K paths (instruments and sensors) are stored and shown, and on which page. Anything not chosen is discarded on arrival. |
| T11 | **History charts** for every recorded reading, with **notes pinned to points in time**, for example "replaced the house battery bank here". |

### 10a. Cameras

| ID | Requirement |
|---|---|
| C1 | **Cameras on the boat**, possibly several (for example cockpit, mast, interior). Each camera has its own **mode: Off, Private, Crew or Public**, and the owner or an editor can change it at any time from the website. |
| C2 | **Off means off.** The boat stops sending video, which also saves Starlink data. Turning a camera on or off is a boat command, so T6 applies: editors and the owner only, recorded, with an expiry. |
| C3 | **Changing a camera's mode takes effect within seconds**, including for people already watching. Moving a camera from Public to Private cuts off every public viewer straight away. Each viewer gets a short-lived, signed pass to watch the video, issued according to the camera's current mode. |
| C4 | **Video always flows from the boat to the cloud and out to viewers from there** (T1). The boat sends one stream no matter how many people watch. The boat authenticates its stream in the same way as its check-ins: a certificate or key for each device, which can be revoked. |
| C5 | **Privacy safeguards:** <ul><li>Before a camera goes Public, the site **warns** that scenery can give away the boat's location, which overrides S2, and can show that nobody is aboard.</li><li>Public streams can be set to show **only when underway**, or to show **delayed snapshots instead of live video**.</li><li>**Audio is off by default.** Florida requires everyone's consent before audio is recorded.</li></ul> |
| C6 | **Automatic shut-off:** a Public or Crew stream turns off after a set time unless someone renews it, so nobody forgets a camera that's live. The site shows the **number of viewers** and the **data used**. |
| C7 | **Limits to control costs:** a maximum number of public viewers at once, a lower resolution for public viewers, and a monthly cap on data out. Once the cap is reached, public viewers get snapshots only. |
| C8 | **Snapshots:** the boat can send still images every N minutes, even while video is off. They can be shown according to the camera's mode, and they feed the **timelapse** (S9), for example a day at anchor. |
| C9 | *Later phase:* **security mode** while the boat is unattended. Motion triggers snapshots and a Private alert (N4), and short clips are recorded to storage and kept for a set time. |
| C10 | **YouTube Live for Public mode.** <ul><li>Public camera streams go out on YouTube Live and are shown on our site in an embedded player that sets no cookies. YouTube carries the cost of serving any number of viewers, so C7's limits on public viewers and data stop mattering.</li><li>**Crew and Private streams never go to YouTube.** An "unlisted" YouTube link is only a secret link that anyone can pass on, not access control. Those streams use our own relay (C4), which only has to serve tens of viewers.</li><li>The **server manages YouTube through the YouTube Live Streaming API**: it creates, starts and ends broadcasts, and sets their privacy. Switching a camera away from Public **ends the broadcast** (C3).</li><li>The server tells the boat where to send the stream for the current mode: YouTube or our relay. The YouTube stream key is kept in Key Vault, given to the boat only while needed, and changed regularly.</li><li>YouTube **saves recordings of past live streams**. A setting decides whether each recording is kept public, made private, or deleted, because a saved recording can give away a past anchorage (S3).</li><li>Watch out for **copyrighted background music**, for example a marina bar's, which can get a stream taken down. Audio stays off by default (C5).</li><li>Live galley cooking sessions can be streamed the same way and linked to recipes (LP13).</li></ul> |

## 11. Data, export and audit

| ID | Requirement |
|---|---|
| X1 | **Export everything**, data and files, in open formats: JSON, CSV, **GPX for tracks**, and the original files. |
| X2 | **Printable documents:** a **season logbook** (PDF), and a **history package for a sale** (a PDF summary plus attachments) for a buyer or surveyor. |
| X3 | **Automatic backups** of the database and files from the start. Restoring is tested. |
| X4 | An **audit log** of every edit, command, role change, and every device certificate issued or revoked. Our own entries (edits, commands, alarm-recipient changes, device changes) are appended to **write-once (immutable) blob storage**; role changes come from **Entra's own audit log** (decision #38). |
| X5 | **Backups outside Azure:** a regular automatic export (X1) to storage the owner controls outside Azure, so the boat's history never depends on one cloud account. |
| X6 | **Keep the boat's records separate from personal content.** On a sale, the boat's records (maintenance, equipment, documents, logs) can be handed to the new owner, while personal content (blog, journal, recipes, crew, photos of the cats) stays with Navin and Shannon. The data is organised this way from the start. The audit log goes over only as an export that replaces every person's object id with an alias or their role; its original blobs are never handed over ([architecture §3.2](../architecture/architecture.md#32-blob-storage-svnashastorage-keys-disabled-entra-only)). |
| X7 | **Designed for more than one boat:** every record belongs to a vessel, so a future boat, or friends' boats, can be added without a redesign. Only one boat at launch. |

## 12. Platform and other qualities

| ID | Requirement |
|---|---|
| Q1 | Hosted entirely on **Microsoft Azure**. The target is **about $10–35 a month**. |
| Q2 | **Decided stack:** see the table after this section. |
| Q3 | **All times are stored in UTC** and shown in the boat's local time zone, which changes as the boat cruises. Stored dates are epoch milliseconds (decision #81); the API sends ISO. |
| Q4 | **Dropped** (Navin, 2026-12-11): units are no longer each user's choice. The site shows one fixed set. The ID stays so it is not reused. |
| Q5 | **Admin screens:** invite users, change roles, register and revoke boat devices, manage privacy zones. |
| Q6 | **Monitoring of the site itself:** a status page, alerts on server errors, rate limits on public pages. |
| Q7 | Pages work well on phones. |
| Q8 | The whole setup is defined as code in the repo and can be rebuilt from scratch. |
| Q9 | The boat page has **five sections**, following SailLogger: **Live, Journal, Logs, Stats, Timelapse**. What each visitor sees depends on their access level. Pages come in **light and dark** themes. Maps offer a **chart or map view and a satellite view**. |
| Q10 | **Domain: `sailingnasha.com`**, which Navin owns. It's **registered through Azure** (an App Service Domain), so its DNS is hosted in **Azure DNS** and the DNS records can be managed as code alongside everything else (Q8). Keep **auto-renew on**, and alert well before the domain expires: its renewal is billed to the same Azure subscription, so a billing problem (Q11) could also let the domain lapse. Needed before launch. It needs: <ul><li>HTTPS on the main domain and on `www`</li><li>email sending set up for the domain (SPF, DKIM, DMARC) so mail from the site isn't marked as spam</li></ul> Subdomains if needed, for example `api.` or `boat.` for the boat's check-ins. |
| Q11 | **Billing protection and spending alerts:** <ul><li>an Azure budget with alerts at set amounts, for example $25, $50 and $100 a month</li><li>alerts on billing problems, such as a card expiring</li><li>a backup way to pay</li></ul> If Azure suspends the subscription, **the alarms stop working**. |
| Q12 | **Test environment and a simulated boat:** a separate test setup from the live site, plus a simulator that **replays recorded Signal K data**. Alarms, passage building, commands and cameras can then be tested without the boat. |
| Q13 | **Accessibility to the WCAG 2.2 AA standard:** <ul><li>photos must have descriptions</li><li>videos have captions</li><li>everything works with a keyboard alone</li><li>timelapse and background video calm down for people who reduce motion on their device</li><li>text colours meet contrast rules, which **matters for teal on white**</li></ul> |
| Q14 | **Speed:** images in modern formats (AVIF/WebP) at sizes to fit each screen, served through a CDN. Pages load quickly on a slow or satellite connection, and the timelapse loads quickly too. |
| Q15 | **Search engines and sharing:** a sitemap, link previews (Open Graph) on every page, clean permanent addresses, and structured data (S9, LP13). |
| Q16 | **Visitor analytics that respect privacy:** no cookies and no consent banner, but page views and popular posts are still visible. |
| Q17 | **Legal:** a privacy policy, records of email consent, and data deletion on request, for subscribers and for visitors from the EU or California. |

**Decided stack:**

| Area | Choice |
|---|---|
| Website hosting and sign-in | Azure Static Web Apps (Standard plan), with Entra External ID |
| Server code | Azure Functions (Flex Consumption), TypeScript on Node |
| Database | Cosmos DB (free tier) |
| Files | Blob Storage |
| Secrets and certificates | Key Vault |
| Alarm delivery | Pushover |
| Monitoring | Application Insights and Azure Monitor |
| Infrastructure as code and deployment | Bicep and GitHub Actions |
| Boat link | Direct HTTPS check-ins with mutual TLS. No IoT Hub. |

## 13. Later phases

| ID | Requirement |
|---|---|
| LP1 | **Spare parts and consumables** with locations aboard (hull → cabin → locker) and minimum quantities, feeding a **shopping list**. |
| LP2 | **Fuel and expense log:** fuel bought, price and engine hours give fuel use per hour. Expenses are grouped (moorage, fuel, maintenance, insurance), with yearly totals and receipts attached. |
| LP3 | **Tank monitoring:** fuel, water and holding tank. Alarm at 80% holding tank, with pump-out reminders. Warn when entering a No Discharge Zone, for example the Florida Keys National Marine Sanctuary or Puget Sound. |
| LP4 | **Tides, currents and weather** near the boat, from NOAA, and from local agencies when abroad (for example Environment Canada), on the crew page. This supports timing passages through inlets and tidal channels. |
| LP5 | **Border crossings:** a crew list and a log of each crossing for every international trip, such as the Bahamas, Caribbean or Canada, and for re-entering the US. |
| LP6 | **Checklists:** departure, arrival, anchoring, leaving the boat unattended, winterizing. Also a **guest guide**: safety briefing, heads, gas shut-off, man overboard. |
| LP7 | **Damp and heat monitoring:** cabin humidity and temperature, heater, dehumidifier and air-conditioning status, mould-risk alerts. |
| LP8 | **Contractors:** rigger, diesel mechanic, canvas maker and others, with contact details and links to the work each has done. |
| LP9 | An offline mode, QR codes on equipment linking to its documentation, and a custom phone app (see N3). |
| LP10 | **AI assistant connector:** an MCP server so assistants such as Claude can read the boat's data, logs and maintenance records. Uses include summaries, explaining alarms, flagging unusual readings overnight, and logging boatyard invoices from photos. Safety rules: <ul><li>**read-only by default**; each kind of change is switched on separately, per connected app</li><li>assistants can **never send commands to the boat** (T6)</li><li>assistants can **never** turn off or weaken safety alarms (anchor, geofence, gone silent, bilge), change who receives alerts, or change visibility to Public</li><li>changes are rate-limited, recorded in the audit log (X4), and can be undone</li><li>access can be revoked at any time and expires if unused</li></ul> |
| LP11 | **Performance polars** (the boat's speed for each wind speed and angle) calculated from logged passages. |
| LP12 | **PredictWind integration:** import tracks and position from a PredictWind tracking link. |
| LP13 | **Recipes (galley cooking)**, a new kind of content alongside blog posts. It uses the same editor, area visibility (A5), categories, search, RSS and email sign-up (B3, B4). Each recipe has: <ul><li>a short story or intro, ingredients with quantities, **servings that can be scaled**, steps, photos, preparation and cooking time</li><li>**galley tags**: one-pot, no-oven, induction or propane, passage-friendly, made from provisions, made from the day's catch</li><li>a **YouTube cooking video**: either a link or an embed that sets no cookies (`youtube-nocookie.com`) and loads only when someone presses play</li><li>a print-friendly version</li><li>**structured recipe data** (schema.org `Recipe`), so search engines can show rich results</li><li>later: **add the ingredients to the shopping list** (LP1)</li></ul> Optional: show the YouTube channel's latest videos automatically, using the YouTube Data API. |
| LP14 | **Itinerary and calendar:** planned trips and maintenance due dates, with a calendar feed (iCal) that phones can subscribe to. Shared at the Crew or Public level, following S2. |
| LP15 | **Insurance values:** the value of each piece of equipment, plus photo evidence (F4), ready for a claim, for example after a storm. |
| LP16 | **Mailbox at sailingnasha.com** (Microsoft 365, Google Workspace, or forwarding), for example `crew@` or `hello@`. Until then, **site emails are sent from a no-reply address**, and replies and contact go through a **contact form** that forwards messages to Navin's existing email. The DNS records for sending (Q10) are set up so that **adding a mailbox later doesn't break them**. |

## 14. Out of scope for now

- Design of the **devices on the boat**: the gateway, Signal K or Node-RED setup on the Victron Cerbo GX, and sensors. They'll be built to meet the server contract above (T2–T6), plus the boat's own direct alerts (N7) and safety limits (T6).

## 15. Open questions and items to verify

1. ~~Does Flex accept client certificates?~~ **Replaced** by decision #32 (OAuth client credentials through the linked `/api` route); trial 1 now checks that route.
2. **Public location:** how coarse should regions be, and how long after departure does an anchorage become public? *Default: 24 h.*
3. Is the code on **GitHub**? Which **Azure region**? The boat moves, so the choice hardly affects speed. *Suggested: East US 2, near where the boat is now.*
4. **Shannon's vector design files** (D4).
5. **Native-speaker check** of the Arabic meaning (L4).
6. Confirm with Pushover whether emergency priority breaks through **silent mode on iPhone** (Critical Alerts), and check its message limits.
7. Check current **Entra External ID** pricing and sign-in options.
8. Who is the **third escalation contact** and the **float-plan Lookout**? (N5, N9)
9. **Map provider** for maps and the timelapse (Azure Maps, MapTiler, or OpenStreetMap-based maps), plus nautical chart overlays such as OpenSeaMap or NOAA charts. Compare cost and free allowances.
10. **Email service** for sign-ups and alerts: Azure Communication Services Email, or an alternative.
11. **Video service** for the cameras.
    - **Public:** YouTube Live (C10).
    - **Crew and Private:** our own media server on Azure (Container Apps or a small virtual machine), or a managed service such as Cloudflare Stream or Mux.
    - A managed service would break "Azure only" (Q1).
    - Also needed: **how many cameras**, the **Starlink data plan**, and whether the **YouTube channel is set up for live streaming** (it must be verified, and the first live stream may need a waiting period).
    - The YouTube channel address is also needed (LP13).
12. ~~Email on sailingnasha.com~~ **Decided 2026-12-07:** sending only at launch, set up from scratch. A mailbox for receiving comes later (LP16).
13. Who receives the **off-Azure backups** (X5), and where are they stored?
