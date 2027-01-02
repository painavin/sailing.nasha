# Alarm delivery and alert people: the one reference

> Feature: [Alarm delivery](../../features.md#alarm-delivery).
> Last updated: 2027-01-02 (a disabled person is skipped as a recipient; earlier: 2026-12-30 (Bicep sets the two alarm email settings; the code's own address is `www.svnasha.com`; docs review: the site's address `www.svnasha.com`, closed item numbers removed, links and statuses corrected). Earlier: 2026-12-21 (the float plan overdue alarm is dropped; earlier: 2026-12-20 (the no-body alert routes refuse a cross-site request, section 12). The single reference for who is alerted, how a person subscribes to our Pushover application, and how an alarm is sent: the fields on a person, the subscribe flow, the Pushover client, the secret stores, the test alarm and escalation state machines, every alert route, the settings and the cards. Built from the code on `main` (the code is the truth). **Nothing here is wired to a real alarm source yet**: only the test alarm is built ([section 18](#18-not-built)).

An alarm that cannot be delivered is itself an alarm: nothing in this path swallows a failure.
A Pushover key, an email address, a receipt and Pushover's `acknowledged_by` are personal or secret and never appear in an answer, a log line or an audit entry.

**Where the numbers live.** Every tunable setting (a key in the settings catalog) has its default, range and unit in the generated [settings reference](../../guides/settings-reference.md), and only there. Constants in code (limits, the attempt lifetime, the cool-down, the cache time) are in its [constants table](../../guides/settings-reference.md#constants-not-settings). This page says what each one does and links to it; Pushover's own limits ([section 3](#3-what-was-measured-navins-application-2026-12-11)) are facts about their service, not ours.

Contents: [1 Purpose and glossary](#1-purpose-and-glossary) · [2 Overview](#2-overview) · [3 What was measured](#3-what-was-measured-navins-application-2026-12-11) · [4 The parts](#4-the-parts) · [5 Stored records](#5-stored-records) · [6 The people](#6-the-people) · [7 Subscribing and leaving](#7-subscribing-and-leaving) · [8 The Pushover module](#8-the-pushover-module) · [9 Secret stores and the token](#9-secret-stores-and-the-token) · [10 The test alarm](#10-the-test-alarm) · [11 Emergency timing and escalation](#11-emergency-timing-and-escalation) · [12 Routes](#12-routes) · [13 Settings](#13-settings) · [14 The cards](#14-the-cards) · [15 Failures and edge cases](#15-failures-and-edge-cases) · [16 Things that must stay](#16-things-that-must-stay) · [17 Tests](#17-tests) · [18 Not built](#18-not-built)

## 1. Purpose and glossary

An alarm needs to reach real phones, so each person who may be alarmed has a **subscription to our Pushover application** (their own, theirs to leave), and the Owner decides **who is on the alert list and in what order**.

There is no sign-up form of our own: Pushover's own page does the sign-in and the confirmation, and sends the person back to our page with a key that belongs to our application only (not their Pushover account key) and works on every phone they have on Pushover.

| Term | Meaning |
|---|---|
| Key (`pushoverKey`) | The subscription key Pushover returns for our application: 30 letters and digits, specific to the person and to our application, valid for all their devices. Personal data and an alarm channel. |
| Application token | Our Pushover application's own secret. Needed for every Pushover call. A secret, not a setting ([9.2](#92-the-pushover-application-token)). |
| Subscription | A person's own act of giving us a key, through Pushover's page. Only they can subscribe or leave. |
| Alert list | `Nasha:Alerts:Recipients`: person ids in escalation order. |
| Eligible | A person who holds a working role (Crew, Lookout, Editor, Owner) and has not left (`PersonRecord.CanBeAlerted`). |
| Alert email | An informational email the Owner adds to a person. It can never acknowledge or decide an alarm. |
| `rand` | The random value that ties a return link to one open subscribe or unsubscribe attempt ([7.2](#72-the-random-value-rand)). |
| Attempt | The one open subscribe or unsubscribe try on a person (`pendingPushover`). |
| Receipt | What Pushover returns for an emergency message; the handle to read, and cancel, its repeats. Only the application token can use it. |
| Emergency priority | Pushover priority 2: repeats every `retry` seconds until acknowledged or `expire`. |
| Test alarm | A real emergency message to everyone on the list, to prove the whole path works. |
| Run | One test alarm, from start to its outcome: the stored `TestAlarmRun`. |
| Skipped person | Someone on the list who was **not** rung, with a plain reason. They stay in the run as Failed. |
| Email only, not rung | A listed person with an alert email and no key. Named on the card; not a Failed entry. |
| Abort | The test alarm stops itself because a phone is ringing and the record cannot say so ([10.3](#103-the-send-loop-and-the-abort)). |

Plain rules:

- The **key is personal data and an alarm channel**. It is stored on the person's record, never in a response, a log line, an audit entry or an error text.
- A **subscription is the person's own act**: a person can subscribe or leave only themself. The Owner can remove a stored key, which does **not** unsubscribe the person at Pushover (they can still do that themselves).
- **Who is alerted** is the alert list. Only someone who has **subscribed** can be added. Removing someone from the list does not unsubscribe them.
- A person who has **left** is never alerted. Only the four working roles can be.

## 2. Overview

```mermaid
flowchart TD
    A["A person presses Subscribe on their Account page"] --> B["Pushover's own page: sign in, confirm"]
    B --> C["Return page: the key comes back; the server checks it and stores it on the person"]
    C --> D["The Owner adds them to the alert list, in escalation order"]
    D --> E["The Owner presses Test alarm"]
    E --> F["Every key is checked; nothing is sent yet"]
    F --> G["Everyone with a working key is rung at emergency priority; each outcome is stored"]
    G --> H["Receipts are polled: by the Owner's open page every 6 s, and by the once-a-minute timer in NashaFn"]
    H --> I{"Everyone answered, or the time ran out?"}
    I -- "no" --> H
    I -- "yes" --> J["Open receipts are cancelled; the outcome is stored; the result is audited once"]
    G -. "a send or a save fails part-way" .-> X["Abort: cancel every receipt rung, close the record, audit, fail loudly"]
```

The same Pushover module, secret store and state machines are what a real alarm will use; the alarm sources and `EscalationMachine`'s wiring are not built ([section 11](#11-emergency-timing-and-escalation)).

## 3. What was measured (Navin's application, 2026-12-11)

These facts are the spec for [`PushoverClient`](../../../Libs/NashaLib/Notify/Pushover/PushoverClient.cs).

| Call | Request | Answer |
|---|---|---|
| Send | `POST https://api.pushover.net/1/messages.json` with `token`, `user`, `message`, optional `title`, `priority`, `retry`, `expire`, `tags` | `{"status":1,"request":"...","receipt":"..."}`; the receipt is for priority 2 only |
| Read a receipt | `GET /1/receipts/<receipt>.json?token=` | `acknowledged` (0 or 1), `acknowledged_at`, `acknowledged_by` (an **account** key: never carried or stored), `acknowledged_by_device`, `last_delivered_at`, `expired`, `expires_at`, `called_back` (unix seconds, 0 for none) |
| Cancel | `POST /1/receipts/<receipt>/cancel.json` with `token` | status 1 |
| Cancel by tag | `POST /1/receipts/cancel_by_tag/<tag>.json` with `token`; cancels every open receipt sent with that tag, so a second call is harmless | status 1 |
| Validate a key | `POST /1/users/validate.json` with `token`, `user`; **sends nothing** | good: `{"status":1,"group":0,"devices":["..."],"licenses":[]}`; dead: `{"user":"invalid","errors":["user key is invalid"],"status":0}` |
| A bad application token | any call | `{"token":"invalid","errors":["application token is invalid"],"status":0}` |

- Emergency priority (2) needs `retry` of at least 30 s and `expire` of at most 10,800 s (3 hours); Pushover repeats at most 50 times.
- A receipt is polled no faster than every 5 s and lives about a week.
- HTTP 429 once the account's 10,000 messages a month are used. Pushover advises waiting at least 5 s before retrying a 5xx.
- The URL-based subscription (`Nasha:Alerts:PushoverSubscriptionUrl`, [section 7](#7-subscribing-and-leaving)) returns a key specific to our application, valid for all of a person's devices; a blank key with `pushover_unsubscribed=1` means they left. Pushover also documents a `pushover_unsubscribed_user_key` field; it was not seen and is never relied on.

The numeric limits are named constants in [`PushoverLimits`](../../../Libs/NashaLib/Notify/Pushover/PushoverOptions.cs) (listed in the [constants table](../../guides/settings-reference.md#constants-not-settings)); this document owns the reasoning, that class owns the values.

## 4. The parts

```mermaid
flowchart TD
    subgraph UI["Settings and account pages"]
        card["Test alarm card"]
        people["Who is alerted card"]
        acct["Account: Pushover alarms"]
        ret["Return page /alerts/subscribed/"]
    end
    subgraph HOSTS["Hosts: thin"]
        web["NashaWeb: /api/alerts/*"]
        fn["NashaFn: the same routes, and a once-a-minute timer"]
    end
    api["AlertsApi and TestAlarmApi: role before body"]
    subs["PushoverSubscriptions, AlertPeopleAdmin"]
    svc["TestAlarmService"]
    tam["TestAlarmMachine: pure state machine"]
    esc["EscalationMachine: pure state machine"]:::notbuilt
    src["Real alarm sources (not built)"]:::notbuilt
    rec["IAlertRecipients: people with a key or an alert email"]
    ppl[("People store: person records with the alert fields")]
    set[("Owner settings: Recipients, EscalateMinutes")]
    sec[("Secret store: the application token")]
    rec1[("Test alarm record: names, outcomes, times")]
    aud[("Audit log: names only")]
    push["PushoverClient"]
    mail["IAlertMailer: information only"]
    ext["Pushover"]
    kv["Key Vault in Azure, a local table in development, memory in tests"]
    card --> web
    card --> fn
    people --> web
    acct --> web
    ret --> web
    web --> api
    fn --> api
    api --> subs
    api --> svc
    subs --> ppl
    subs --> aud
    subs --> push
    subs --> sec
    svc --> rec
    rec --> ppl
    rec --> set
    svc --> set
    svc --> rec1
    svc --> aud
    svc --> push
    svc --> mail
    push --> sec
    sec --> kv
    push --> ext
    svc -. "asks what to do next" .-> tam
    src -. "would start" .-> esc
    esc -. "same events and actions" .-> push
    subgraph KEY["Key"]
        k1["a part or a store"] -->|"data: a read or a write"| k2["a part or a store"]
        k3["a part"] -.->|"control: starts, calls or asks"| k4["another part"]
        k5["not built"]:::notbuilt
    end
    classDef notbuilt stroke-dasharray: 5 5
```

| Part | File |
|---|---|
| Pushover client, options, limits, failure kinds | `Libs/NashaLib/Notify/Pushover/` |
| Secret stores | `Libs/NashaLib/Common/SecretStore/` (`ISecretStore` and the three implementations in `SecretStores.cs`) |
| Who can be alerted, the subscribe flow, the Owner's list admin | `Libs/NashaLib/Notify/Alerts/` (`AlertRecipients`, `PushoverSubscriptions`, `PushoverAttempts`, `AlertPeopleAdmin`, `AlertRecipientsCheck`) |
| Alert email | `Libs/NashaLib/Notify/Alerts/AlertMailers.cs` |
| State machines | `Libs/NashaLib/Notify/Domain/TestAlarmMachine.cs`, `EscalationMachine.cs` |
| Test alarm service and its record | `Libs/NashaLib/Notify/Alerts/TestAlarmService.cs`, `TestAlarmStores.cs` |
| Registration | `Libs/NashaLib/Notify/NotifyServices.cs` (`AddNashaNotify`), called by `AddNashaApi` |
| Alert routes (logic) | `Libs/NashaApi/Alerts/AlertsApi.cs`, `TestAlarmApi.cs` |
| Alert routes (hosts) | NashaWeb `Apis/Alerts/AlertsEndpoints.cs`; NashaFn `Apis/Http/Alerts/AlertsFunctions.cs`, `TestAlarmFunctions.cs` |
| The pages and cards | `Webs/NashaSite/src/components/alerts/` (Account section, return page), `Webs/NashaSite/src/components/admin/settings/` (`AlertPeopleCard.tsx`, `TestAlarmCtl.tsx`) |

## 5. Stored records

| Record | Where and id | Holds | Written by | Read by | Visibility |
|---|---|---|---|---|---|
| Person's alert fields | The person record `person:{objectId}` (people store; Cosmos, local SQLite or memory) | `pushoverKey`, `pushoverSubscribedAt`, `alertEmail`, `pendingPushover` ([6.1](#61-the-fields-on-a-person)) | `PushoverSubscriptions`, `AlertPeopleAdmin`, `AlertRecipients` (clearing a dead key), all through `IPeopleAlertStore.UpdateAsync` | The same, and `AlertRecipients` | Private. The key and the unmasked email never leave the server. |
| Pushover token | Secret `pushover-token` (`SecretNames.PushoverToken`) in `ISecretStore` ([9.1](#91-secret-stores)) | The application token | `AlertPeopleAdmin.SetTokenAsync` | `PushoverClient`, on every call | Secret. Never returned, logged or audited. |
| Token note | `logbook`; id `alerts:pushover-token` | When the token was last replaced and the name of who did it | `AlertPeopleAdmin.SetTokenAsync` | `AlertPeopleAdmin.GetTokenAsync` | Owner only (`{ set, updatedAt }`) |
| Test alarm record | `logbook`; id `test-alarm:{vessel}`, written with an ETag ([10.4](#104-the-stored-record)) | The running or last test and the last `TestAlarmLimits.HistoryKept` finished ones: names, outcomes, times, receipts | `TestAlarmService` | `TestAlarmService`, `TestAlarmApi` | Owner only. No key, no email, no `acknowledged_by`. |
| Audit entry | Audit log | Action, actor, target, field names; names of people only | `PushoverSubscriptions`, `AlertPeopleAdmin`, `AlertRecipients`, `TestAlarmService` | Owner tooling | Private. Actions are in [9.3](#93-audit-of-alert-changes) and [10.5](#105-the-audit). |
| Alert list and subscription address | Owner settings (`Nasha:Alerts:Recipients`, `Nasha:Alerts:PushoverSubscriptionUrl`) | Person ids; the address | The settings page | `AlertRecipients`, `PushoverSubscriptions` | Owner only; sensitive, never logged |

## 6. The people

### 6.1 The fields on a person

On `person:{objectId}` (`PersonRecord`, `Libs/NashaLib/People/Domain/PersonRecord.cs`; the rest of the record is in [architecture §8](../logbook/logbook.md)):

| Field | Holds |
|---|---|
| `pushoverKey` | The subscription key (30 letters and digits), or null |
| `pushoverSubscribedAt` | When it was stored (UTC), or null |
| `alertEmail` | An informational email the Owner added (lower case), or null. Never decides an alarm. |
| `pendingPushover` | The one open subscribe or unsubscribe attempt: a hash of the random value, its expiry and its kind, or null |

**A sign-in never touches them.** A sign-in builds a fresh record from the claims, so every write path that is not an alert change takes the stored alert fields over (`PersonRecord.WithStoredFieldsOf`, used by `CosmosPeopleStore` and `InMemoryPeopleStore`), and `PersonRecord.NeedsWrite` does not look at them, so an alert change alone never makes a sign-in rewrite the record.

`PeopleAlertFieldsFacts` covers both stores. An alert change goes through `IPeopleAlertStore.UpdateAsync` (read, change, write with a retry), which never touches the sign-in fields.

`PersonRecord.CanBeAlerted` is true for someone who holds a working role and whose account is not disabled (`DisabledAt`; [people, section 1](../people/people.md#1-the-people-list-and-person-keys)). A recipient who is disabled is skipped and listed as "No longer on the team"; nothing moves them off the list.

### 6.2 Who is alerted

The alert list is `Nasha:Alerts:Recipients` ([section 13](#13-settings)). `SettingsService` checks (`AlertRecipientsCheck.CheckAsync`, run in its one save path) that **anyone being added** may be alerted and has subscribed; someone already on the list stays savable, so the Owner can always take others off. The check holds on `PUT /api/settings/...`, on `settings set` (dry run and `--apply`) and on a settings file import.

An import or a reset goes through the same confirmation and the minimum of one entry. An import plan reports an unsubscribed or unknown id as a problem on `Nasha:Alerts:Recipients` and writes nothing; the other keys of the file are planned as before. A host that cannot check (no people store) refuses every change to the list, never accepts it.

`IAlertRecipients.ListAsync` (the sender's view) returns, in the list's order, the people who may be alerted and have a key or an alert email; an id the store no longer knows, a person who left, or someone with no channel is skipped. `ListWithSkippedAsync` also returns those skipped people with their reason, which the test alarm shows ([10.2](#102-the-service)).

## 7. Subscribing and leaving

```mermaid
flowchart TD
    start(["POST /api/alerts/pushover/return: { rand, pushoverUserKey, unsubscribed, declined }"]) --> own{"The signed-in person's own record: exists, CanBeAlerted, has an open attempt?"}
    own -- "no" --> bad
    own -- "yes" --> match{"PushoverAttempts.Matches: SHA-256 of rand equals the stored hash (fixed-time compare)?"}
    match -- "no: wrong, forged or replayed" --> bad
    match -- "yes" --> live{"PushoverAttempts.IsLive: before the expiry, and not further ahead than the lifetime plus the clock-skew allowance?"}
    live -- "no: expired" --> bad
    live -- "yes" --> declined{"declined=1?"}
    declined -- "yes" --> declinedok["ApplyAsync: clear the attempt only. Outcome: declined"]
    declined -- "no" --> blank{"Key blank?"}
    blank -- "yes" --> leave{"Kind is Unsubscribe, or unsubscribed=1?"}
    leave -- "yes" --> left["ApplyAsync: clear the key and the attempt. Outcome: unsubscribed, audited by name"]
    leave -- "no" --> bad
    blank -- "no" --> kind{"Kind is Subscribe, unsubscribed is not set, and the key is 30 letters and digits (IsKeyShape)?"}
    kind -- "no: wrong kind or malformed key" --> bad
    kind -- "yes" --> ask["IPushoverClient.ValidateAsync: asks Pushover; sends nothing"]
    ask --> askok{"Pushover answered?"}
    askok -- "no: Pushover down or token bad" --> fail["Return that failure; nothing stored"]
    askok -- "yes" --> accepted{"Pushover accepts the key (Valid)?"}
    accepted -- "no: dead key" --> refuse["Refused with its own plain message; never stored"]
    accepted -- "yes" --> store["ApplyAsync: store key and date, clear the attempt (single use, re-checked inside the write). Outcome: subscribed, audited by name"]
    bad["One plain message, no change at all: That link is no longer valid"]
```

```mermaid
sequenceDiagram
    autonumber
    actor P as Person (signed in)
    participant B as Browser (Account page)
    participant A as NashaApi
    participant S as Pushover subscribe page
    participant R as Return page /alerts/subscribed/

    P->>B: presses Subscribe
    B->>A: POST /api/alerts/pushover/subscribe
    A->>A: random 128 bit rand, store only its SHA-256, expiry and kind on this person (replaces any earlier attempt)
    A-->>B: { url } = subscription address + success and failure links (each carries the rand)
    B->>S: navigate to url
    S->>P: sign in to Pushover, confirm
    alt confirmed
        S->>R: success link + pushover_user_key (our application's key for this person)
    else left (already subscribed)
        S->>R: success link + pushover_user_key= (blank) + pushover_unsubscribed=1
    else declined
        S->>R: failure link (declined=1)
    end
    R->>R: read the query, remove it from the address bar (history.replaceState)
    R->>A: POST /api/alerts/pushover/return { rand, pushoverUserKey, unsubscribed, declined }
    A->>A: the checks above
    A->>S: validate the key (sends nothing)
    A->>A: store key and date, clear the attempt (single use), audit by name
    A-->>R: { outcome: subscribed | unsubscribed | declined }
    R-->>P: plain message and a link back to the account
```

### 7.1 The address Pushover is sent

`PushoverSubscriptions.BeginAsync` (behind `POST /api/alerts/pushover/subscribe` and `/unsubscribe`) answers `{ url }`: the setting **`Nasha:Alerts:PushoverSubscriptionUrl`** (Navin enters the whole address Pushover gave him, `https://pushover.net/subscribe/<code>`; the pattern is in the [settings reference](../../guides/settings-reference.md#nasha-alerts-pushoversubscriptionurl)), then `?success=` and `&failure=`, each the URL-encoded return link (`ReturnAddress`):

- success: `<site>/alerts/subscribed/?rand=<rand>`
- failure: `<site>/alerts/subscribed/?rand=<rand>&declined=1`

Pushover requires both links to **start with the subscription's base address**, which is set to the site's public address; otherwise it shows an error and stops. The site's address is the option **`Nasha:Site:PublicUrl`** ([section 13](#13-settings)), never a literal in code.

Nothing is sent when the address setting is unset or malformed: the answer is "The Owner must set the Pushover subscription address first." Beginning an attempt is refused for someone who cannot be alerted, and an unsubscribe is refused for someone who is not subscribed.

### 7.2 The random value (`rand`)

- 128 bits from the system's cryptographic generator, base64url (22 characters). **Only its SHA-256 is stored** (`PushoverAttempts.Begin`), with the expiry and the kind. The plain value is in no log and no audit entry.
- **One attempt at a time**: pressing the button again replaces the stored one, so the earlier link stops working.
- **Lifetime** (`PushoverAttempts.Lifetime`, in the [constants table](../../guides/settings-reference.md#constants-not-settings)). It is checked against the injected clock (`IsLive`); a clock moved back by more than a minute does not keep a link alive.
- It is compared with `CryptographicOperations.FixedTimeEquals` (`Matches`); `PushoverAttemptsFacts` checks the source still uses it.
- It is **single use**: a successful return, or a decline, clears it (the clear is checked again inside the write, so two returns at once apply it once).
- It guards against a forged return link: without it an attacker could send someone to a link that stores the attacker's key and sends that person's alarms to the attacker.

### 7.3 What a return may change

`PushoverSubscriptions.CompleteAsync` (behind `POST /api/alerts/pushover/return`) reads the **signed-in person's own** record (never one named in the request) and then:

| Attempt kind | Comes back | Result |
|---|---|---|
| Subscribe | a well-formed key (30 letters and digits) that Pushover accepts when asked (`ValidateAsync`, which sends nothing) | key and date stored |
| Subscribe | blank key and `pushover_unsubscribed=1` | key cleared (the person left from the same page) |
| Subscribe | blank key without that flag | refused |
| Unsubscribe | blank key | key cleared |
| Unsubscribe | a key | refused |
| either | `declined=1` | attempt cleared, nothing else changes |

Refused with **one plain message and no change at all**, never saying which check failed: no open attempt, a wrong, forged, replayed or expired `rand`, a kind that does not match, a malformed key, a person who can no longer be alerted.

A key Pushover does not accept is refused with its own plain message and is never stored (a dead alarm channel). If Pushover cannot be asked, that failure is returned and nothing is stored.

### 7.4 The return page `/alerts/subscribed/`

`Webs/NashaSite/src/pages/alerts/subscribed/index.astro` with the island `SubscribedReturn.tsx`. Not in the main navigation, not in the sitemap, gated to the four roles by the `/alerts/*` rule.

- It reads `rand`, `pushover_user_key`, `pushover_unsubscribed` and `declined`, **removes the query from the address bar at once** (`history.replaceState`) so the key is not left in the browser history, and sends it once to the return route with the generated client.
- It says plainly: "You are subscribed. Alarms will ring your phone." / "You are unsubscribed." / "You did not subscribe." / "That link is no longer valid.
  - Go back to your account and press Subscribe again." / for a signed-out person, that nothing was saved and to sign in and press Subscribe again / for a failure, that the subscription may not have been saved.
  - Each with a link back to `/account/`.
- It stores nothing from a half-finished attempt: the server stores only after every check passes.

## 8. The Pushover module

- A plain `HttpClient` from `IHttpClientFactory` with the standard resilience handler (`Microsoft.Extensions.Http.Resilience`). It retries only a 5xx, a timeout or a network error, waiting the retry delay between tries; **a 4xx and a 429 are never retried**. **The send itself is never retried** (`PushoverClient.NoRetry` on its request, read by the retry predicate in `NotifyServices`): Pushover has no idempotency key, so a retry after a timeout could ring a phone twice. The caller cancels by tag instead ([10.3](#103-the-send-loop-and-the-abort)). Cancel, receipt reads and validation are idempotent and keep the retry. The circuit breaker is set so high that earlier failures cannot make an alarm refuse to try.
- Options: `Nasha:Pushover:BaseAddress` ([section 13](#13-settings)).
- The application token is read from `ISecretStore` (`SecretNames.PushoverToken`) on **every call**, so a new token is used at once. An unset or unreadable token is a loud failure (`TokenMissing`), never a skipped send.
- Every failure is a `Result` carrying Pushover's own text, with the token and the user key replaced by `[removed]`. The kind rides in `Error.Details` (`PushoverFailure`), so a caller can tell:

| Kind | When | Error kind |
|---|---|---|
| `InvalidUserKey` | `"user":"invalid"` | Validation |
| `InvalidToken` | `"token":"invalid"` | Conflict |
| `TokenMissing` | no token saved, or the store cannot be read | Conflict |
| `LimitReached` | HTTP 429 | RateLimited |
| `Rejected` | status 0 for another reason, or an emergency answer with no receipt | Conflict |
| `Unavailable` | timeout, network error, 5xx, an unreadable answer. **For a send this is an unknown outcome**: Pushover may have accepted the message | Conflict |
| `InvalidMessage` | refused here: body over its limit, title over its limit, an emergency without retry or expire, retry or expire out of range, more than the repeat limit | Validation |

- `CancelByTagAsync(tag)` cancels every open receipt carrying the tag. **The tag is per person per run** (rule in [10.2](#102-the-service), step 6): a cancel by tag must reach only the send in doubt.
- `ValidateAsync` answers a dead key as a **success** with `Valid = false` (the caller clears it); a bad token or an outage is a failure.
- A log line says only the operation and the failure kind. The factory's request logging is removed for this client because the receipt call carries the token in its query string.
- **Telemetry:** the receipt call carries the token in its query. .NET 9 and later already blank the query in `IHttpClientFactory` log lines and `HttpClient` events (the `System.Net.Http.DisableUriRedaction` switch must stay off).
  - Application Insights' own dependency record keeps the full address, so `Webs/NashaFn/QueryRedactingTelemetryProcessor.cs`, an `ITelemetryProcessor` registered in `Program.cs`, cuts the query off every dependency's `Data` and `Name` (`?redacted`) before it is sent; `QueryRedactingTelemetryProcessorFacts` covers it.
  - NashaWeb has no Application Insights, so it needs nothing. Not checked against a live Application Insights resource: after the first real receipt read, look at a `dependencies` row for api.pushover.net.

## 9. Secret stores and the token

### 9.1 Secret stores

| Store | Where | Used |
|---|---|---|
| `KeyVaultSecretStore` | Key Vault `svnasha-kv`, with the function app's managed identity | Test and Prod |
| `SqliteSecretStore` | a `secrets` table in the local SQLite file (plain text, development only, never production) | Local with `Nasha:Storage:Provider=Sqlite` |
| `InMemorySecretStore` | memory | Local with the memory provider, and tests |

- A secret that was never set is a **success with a null value**; an unreadable store is a failure whose text names the HTTP status and Azure's code, never the response body.
- Key Vault: the vault name is `Nasha:SecretStore:VaultName` ([section 13](#13-settings)). Reads are cached for `KeyVaultSecretStore.CacheSeconds`; a save clears the entry (also when the save failed); a clock that went back counts as expired.
- Reading needs `Key Vault Secrets User` (already assigned). Writing uses a **custom role that holds only the set-secret data action**, `Microsoft.KeyVault/vaults/secrets/setSecret/action` (`Infra/modules/functionAppRoles.bicep`, assigned at the vault). It adds no read, list, delete, purge or recover.
- A secret name is 1 to 127 letters, digits and hyphens in every store, so a name that works locally works in Azure.

### 9.2 The Pushover application token

The token is a secret, not a catalog setting. It is stored through `ISecretStore` (Key Vault in Azure). Beside the settings a small non-secret document `alerts:pushover-token` holds when it was last replaced and the name of who did it. The token is never returned, logged, put in an exception text or the audit entry (`AlertPeopleAdminFacts` serialises every answer and the audit and looks for it).

```mermaid
flowchart TD
    enter["Owner types the token in the write-only field (never prefilled)"] --> put["PUT /api/alerts/pushover-token: Owner only, role checked before the body"]
    put --> shape{"30 letters and digits (IsKeyShape)?"}
    shape -- "no" --> v400["400: not a Pushover application token. Nothing changed"]
    shape -- "yes" --> check["IPushoverClient.CheckTokenAsync: Pushover's application-limits call, no user key"]
    check --> ok{"Pushover confirms the token?"}
    ok -- "invalid token" --> v400b["400: Pushover says it is not valid. Nothing changed"]
    ok -- "unwilling, limit reached or unreachable" --> c412["412 (Conflict): not saved. Nothing changed"]
    ok -- "yes" --> audit["Audit first: alerts.pushover.token.changed, name only. If this cannot be written the secret stays as it was"]
    audit --> set["ISecretStore.SetAsync: Key Vault set-secret (custom role that can only set), cache entry cleared"]
    set --> setok{"Stored?"}
    setok -- "no" --> inc["Second audit entry alerts.pushover.token.change-failed; the failure is returned loudly"]
    setok -- "yes" --> note["Write the token note: updatedAt and by"]
    note --> noteok{"Written?"}
    noteok -- "no" --> inc2["alerts.pushover.token.change-failed; 412 saying to save again"]
    noteok -- "yes" --> done["Answer { set, updatedAt }. The token is never in the answer"]
    done --> read["Every PushoverClient call reads the token afresh through ISecretStore (Key Vault Secrets User)"]
```

`PUT /api/alerts/pushover-token` is `AlertPeopleAdmin.SetTokenAsync`: write-only, body `{ token }`, the diagram above. A failure after the audit entry writes a second entry, `alerts.pushover.token.change-failed`, and says so loudly.

### 9.3 Audit of alert changes

Audit entries carry names only, never a key, a token, an email or the `rand`: `alerts.pushover.subscribed`, `alerts.pushover.unsubscribed`, `alerts.pushover.key.cleared`, `alerts.email.set`, `alerts.email.cleared`, `alerts.pushover.token.changed`, `alerts.pushover.token.change-failed`. The entry's target is the person's opaque key and its one field is `name: <display name>`. A change to the list or the address is the ordinary alarm-setting entry. The test alarm's own entries are in [10.5](#105-the-audit).

## 10. The test alarm

### 10.1 The state machine

`TestAlarmMachine` is pure: `(state, event, time) -> (next state, actions)`, no I/O and no clock of its own.

| | Values |
|---|---|
| Per person | Pending, Sent, Acknowledged, Expired, Failed |
| Overall | Running; then AllAcknowledged, SomeAcknowledged, NoneAcknowledged, DeliveryFailed |
| Events | `AlarmSent(receipt)`, `AlarmPolled(acknowledged, at, expired)`, `AlarmSendFailed(text, keyInvalid)`, `AlarmTimeout`, `AlarmCancel` |
| Actions | `SendAction`, `PollReceiptAction`, `CancelReceiptAction` |

```mermaid
stateDiagram-v2
    [*] --> Pending: Start (TestAlarmMachine.Start, one SendAction each)
    [*] --> Failed: a skipped person, added by the service from the start
    Pending --> Sent: AlarmSent with a receipt
    Pending --> Failed: AlarmSendFailed
    Pending --> Failed: AlarmSent with no receipt
    Pending --> Failed: AlarmTimeout at or after the expiry, or AlarmCancel
    Sent --> Acknowledged: AlarmPolled acknowledged
    Sent --> Expired: AlarmPolled expired (Pushover's own flag)
    Sent --> Expired: AlarmTimeout at or after the expiry, or AlarmCancel (CancelReceiptAction)
    Acknowledged --> [*]
    Expired --> [*]
    Failed --> [*]
```

```mermaid
stateDiagram-v2
    [*] --> Running
    Running --> DeliveryFailed: nobody Pending or Sent, and nobody Acknowledged or Expired
    Running --> AllAcknowledged: nobody Pending or Sent, and every person Acknowledged
    Running --> SomeAcknowledged: nobody Pending or Sent, and at least one but not every person Acknowledged
    Running --> NoneAcknowledged: nobody Pending or Sent, someone Expired, and nobody Acknowledged
    DeliveryFailed --> [*]
    AllAcknowledged --> [*]
    SomeAcknowledged --> [*]
    NoneAcknowledged --> [*]
```

Rules, each with a test in `Tests/NashaLib.Tests/Notify/TestAlarmMachineFacts.cs`:

- Start with nobody is a **validation failure**, never "all acknowledged". A person listed twice or a zero wait is refused.
- The result is **final**: a late or duplicate event never changes it. A late `AlarmSent` (or a second receipt for the same person, or one for someone not in the test) is answered with a `CancelReceiptAction`, so it does not keep ringing a phone.
- An acknowledgement is never undone by a later poll. A reported acknowledgement time is clamped between the send and now.
- Outcome: DeliveryFailed when nobody was ever reached; AllAcknowledged only when **every** person acknowledged; SomeAcknowledged when at least one but not all; otherwise NoneAcknowledged.
- `AlarmTimeout` before the expiry is ignored; **exactly on the expiry** it counts. It expires every Sent person, fails the Pending ones, and cancels the Sent receipts.
- **Time never goes backwards:** each event is applied at `max(now, last event)`. A poll scheduled in the future (the clock went back) counts as due, so polling cannot stall; Pushover's own `expired` flag ends a person without waiting for our clock.
- Polls are due at most every `PushoverLimits.MinPollSeconds` (`TestAlarmMachine.PollsDue`).
- An emergency answer with no receipt is a failed delivery, not a send nobody can follow.

### 10.2 The service

`TestAlarmService.StartAsync` (one test at a time, in this order):

1. Settings are read through `ISettingsReader.GetAsync`; unset recipients throw the settings' own `InvalidOperationException` (loud, by design).
2. A running test whose time has passed is finished first. A test still running refuses with **409** ("A test alarm is already running"), and so does one whose aborted run still has a cancel pending; within `TestAlarmLimits.CooldownSeconds` of the last one finishing it refuses with **429**. A finish time in the future (the clock went back) does not block.
3. **Every recipient's key is validated first; nothing is sent.** A dead key is cleared with `IAlertRecipients.ClearPushoverKeyAsync` and named in the answer ("needs to subscribe again"). A bad token or an outage stops the test before anything rings.
4. If nobody has a working subscription: 400, nothing sent, nothing stored. **Everyone listed who is not rung is a run entry too**: `IAlertRecipients.ListWithSkippedAsync` returns each listed person who was left out with a plain reason ("No longer on the team.", "No longer has a role that can be alerted.", "Has no Pushover key or alert email."; the stored display name, never an id or an email), and a person whose key Pushover just refused is added the same way.
   - Each becomes an `AlarmPerson` in the **Failed** state from the start, so the outcome can never be AllAcknowledged while anyone listed was not rung, and the card and the answer's words say "Not rung: Lars."
   - (`ListAsync` still returns only the people who can be alerted).
5. The record is stored (running), then the "test alarm sent" audit entry is written. **If the audit cannot be written the test is closed and the call fails**; nothing rang.
6. Everyone with a key is rung one after another, in the list's order, at emergency priority: retry and expire from `EmergencyTiming` ([section 11](#11-emergency-timing-and-escalation)).
   - **A send that ends with an unknown outcome** (`Unavailable`) is never retried and never reads "Not rung": the run cancels by **that person's own tag** with `CancelByTagAsync`, then words the person "May have rung" (cancel worked) or "May be ringing; cancel failed" (cancel failed; the failure is also added as a problem, and the original failure text is kept).
   - **The tag is per person per run** (`TestAlarmService.TagOf`): `test-{run id}-{person id}`, the person's stored id (a GUID; never a name, an email or a key, as tags go to Pushover). Only letters, digits, hyphens and underscores are allowed, at most `MaxTagLength` (80) characters; Pushover documents no tag limits (checked 2026-12-19 on pushover.net/api), so this is the conservative rule. Every tag is built before the first send: an id that breaks the rule makes `TagOf` throw `ArgumentException`, and the run aborts (audit outcome Aborted) before anyone is rung, with the Owner-facing text "the id of <display name> cannot be used as a tag" (never the id or the tag). *Why (Navin, 2026-12-19):* Pushover cancels every open receipt carrying a tag, so a tag shared by the run let one person's unknown send cancel the live receipts of people rung earlier. *Rejected:* a second run-wide tag on each send (no cancel needs it: an abort cancels each receipt by its own id, and the only cancel by tag is for the send in flight, which has no receipt).
   - Each outcome is stored as it happens, and **a phone is never left ringing with no record**: if the save after a send fails or is Busy, the record is read again, the outcome is applied on top of what is stored now (so a poll the timer wrote in between is kept, never overwritten) and the save is tried once more (`SaveWithRetryAsync`).
   - If that fails too, or a send throws, or the token or Key Vault cannot be used part-way through, the run is **aborted**: every receipt rung in this run is cancelled, the record is closed if it can be, an audit entry "outcome: Aborted" is written, and the caller gets a Conflict error saying so, which is **412** on the wire (`AbortAsync`; [10.3](#103-the-send-loop-and-the-abort)).
   - **What aborts the run.** Any failure of one person's step (send, save, read-back, or clearing a dead key), including a store that **throws** (Cosmos throws on a 429 or 503 rather than returning a result), leads to the abort; a client disconnect (cancellation) aborts too and then lets the cancellation go on.
   - The context holds every receipt rung so far before any later I/O, so none is missed. In the abort the cancels come first, then the record close inside a try/catch (a throw there only means "The record itself could not be updated" is added to the message and nothing is overwritten if the record now holds a different run), then the audit entry **always**, written with `CancellationToken.None`; if the audit itself fails that exception reaches the caller loudly.
   - The entry says `receipts not cancelled: N` (a count only, never a receipt) and labels each person acknowledged, `stopped` (rung, then stopped) or `never rung`. **A cancel that failed.**
   - The run is stored finished with `CancelPendingPersonIds`; the timer (and any page look) retries that cancel, no faster than `PushoverLimits.MinPollSeconds`, until the receipt's own expiry (`TestAlarmMachine.RetryCancels`: sent time plus the run's lifetime), never past it.
   - When the retries end (all cancelled, or expiry reached) one more audit entry "outcome: Cancel retry finished" gives the counts cancelled on retry and not cancelled before expiry. A new test is refused (Busy) while a cancel is still pending.
   - Runs that were not aborted keep the old behaviour: a cancel that fails at the normal end is only shown as a problem. `KeyVaultSecretStore` turns a failed sign-in of the identity into a failure result, not a throw.
7. The informational email goes to everyone with an alert email, **after** the phones. A person with only an email can never acknowledge and never decides the result; a failed email is shown, never hidden.
   - A listed person with an alert email and no Pushover key is named as **"Email only, not rung"** (`TestAlarmRun.EmailOnlyNames`, `emailOnly` in the answer, a line on the card, and the words "Email only, not rung: Lars." after the outcome); this is not a Failed entry and does not enter the state machine, so the outcome stays AllAcknowledged when everyone who was rung acknowledged.
   - If only email-only people are listed, nobody can be rung, so the call is refused (400) before anything is sent or emailed. A record stored before the field existed reads as none.

Following it (`GetAsync`, also `AdvanceAsync` for the timer): read each Sent person's receipt (at most every 5 s), apply the answers, apply the timeout, cancel the receipts still open, store, and when the test is finished write the "test alarm result" audit entry **once** (a failed audit write is retried by the next look).

A receipt that cannot be read, or a receipt that cannot be cancelled, or a dead key that cannot be cleared, is shown to the Owner as a problem.

**Who advances a running test.** Not a Durable workflow. The Owner's page asks `GET /api/alerts/test` about every 6 s while a test runs, and each ask advances it; NashaFn also has a timer (`TestAlarmTimer`, once a minute) so a test still ends, is cancelled and is audited with no page open.

Timers run only in NashaFn: locally NashaWeb has no timer, so a local test advances only while the page is open (`NashaApp job run` does not exist yet).

### 10.3 The send loop and the abort

```mermaid
flowchart TD
    begin(["TestAlarmService.StartAsync"]) --> gate["One test at a time (a gate); a running test finishes first if its time has passed"]
    gate --> busy{"Still running?"}
    busy -- "yes" --> r409["409 Busy: A test alarm is already running"]
    busy -- "no" --> pend{"An aborted run with a cancel still pending (CancelPendingPersonIds)?"}
    pend -- "yes" --> r409
    pend -- "no" --> cool{"Inside TestAlarmLimits.CooldownSeconds of the last finish?"}
    cool -- "yes" --> r429["429 RateLimited"]
    cool -- "no" --> valid["Validate every key with Pushover; nothing is sent. A dead key is cleared and named; its person is a Failed entry"]
    valid --> validok{"Pushover could check the keys?"}
    validok -- "no: bad token or outage" --> r412a["412 Conflict: not sent. Nothing rang"]
    validok -- "yes" --> anyone{"Anyone with a working key?"}
    anyone -- "no" --> r400["400 Validation: nobody to ring. Nothing sent, nothing stored"]
    anyone -- "yes" --> save1["Store the record (running)"]
    save1 --> aud{"Audit alert.test.sent written?"}
    aud -- "no" --> close["Close the record (AlarmCancel) and throw: the call fails. Nothing rang"]
    aud -- "yes" --> send["Send to the next person at emergency priority (SendOneAsync)"]
    send --> sent{"Send outcome"}
    sent -- "threw, or the token could not be used (TokenMissing)" --> abort
    sent -- "AlarmSendFailed: a dead key" --> clearkey["ClearPushoverKeyAsync; the person is Failed"]
    sent -- "AlarmSendFailed: any other" --> failed["The person is Failed, with Pushover's text"]
    sent -- "AlarmSent with a receipt" --> apply["TestAlarmMachine.Apply"]
    clearkey --> apply
    failed --> apply
    apply --> save2["SaveWithRetryAsync: save; if it fails or is Busy, read again and apply the outcome on top of what is stored now"]
    save2 --> save2ok{"Saved?"}
    save2ok -- "no, even after the one retry" --> abort
    save2ok -- "yes" --> more{"Anyone left to ring?"}
    more -- "yes" --> send
    more -- "no" --> mail["Information email to everyone with an alert email, after the phones"]
    mail --> fin["Save; FinishIfDoneAsync. Polls and the timer carry on from here"]
    gone["Client disconnect (cancellation) mid-run"] --> abort
    abort["AbortAsync: AlarmCancel, cancel every receipt rung in this run (CancelReceiptAction), then cancel the in-flight person's own tag if a send was in flight; a cancel that fails or throws is noted, not skipped"] --> abclose["Close the record if it can be (CloseRecordAsync, two tries, never over a different run), storing CancelPendingPersonIds"]
    abclose --> abaud["Audit alert.test.result: outcome Aborted, always (after the receipts are cancelled)"]
    abaud --> r412b["412 Conflict: The test alarm was stopped because ... Every phone that had rung was told to stop, or how many could not be cancelled and are tried again"]
    r412b --> retry["Timer or page look: RetryCancelsAsync, no faster than the poll limit, until each receipt's own expiry"]
    retry --> retryaud["One more audit entry: outcome Cancel retry finished, with counts"]
```

### 10.4 The stored record

One document `test-alarm:{vessel}` in the `logbook` container (Cosmos; local SQLite through the same document seam; memory in tests), written with an ETag so two hosts cannot both advance it: the running or last test (state, who started it by object id, names cleared, emails sent, problems) and the last `TestAlarmLimits.HistoryKept` finished ones. It holds names, outcomes and times; it holds **receipts** (only the application token can use them), and **no key, no email, no `acknowledged_by`**.

### 10.5 The audit

`alert.test.sent` (fields `rang: <name>`, `emailed: <name>`, `key cleared: <name>`) and `alert.test.result` (`outcome: <outcome>`, `acknowledged: <name>`, `not acknowledged: <name>`, `failed: <name>`, `email failed: <name>`). Names of people only (cut to `TestAlarmLimits.MaxAuditName`), never a key, an email, a receipt or a time of a phone.

## 11. Emergency timing and escalation

`EmergencyTiming.For(escalateAfter)`: `expire` = the escalation time (`Nasha:Alerts:EscalateMinutes`, see the [settings reference](../../guides/settings-reference.md#nasha-alerts-escalateminutes)) and never above 3 hours; `retry` = 60 s, raised just enough that `expire / retry` stays within the 50 repeats Pushover allows (60 minutes gives 72 s), so an alarm is never cut short unseen. The test alarm uses the same timing.

`EscalationMachine` (the real-alarm path): send to person 1; when the receipt time plus `EscalateMinutes` passes with no acknowledgement (or Pushover says the receipt expired, or the send failed), cancel that receipt and send to the next; when the list is exhausted the result is **DeliveryFailed**, which is itself an alarm: the machine emits `RaiseDeliveryFailureAction` (vessel, people tried) once. The three rules (an acknowledgement from anyone on the list stops the run, the deadline runs from the send's start when the "sent" event is lost, a send of unknown outcome escalates at once and is retried once) are stated once in [alarms, section 3](alarms.md#3-escalation-built-as-a-machine-not-wired). The unknown outcome is the `AlarmSendUnknown` event, answered with `CancelByTagAction`, the next person's `SendAction` and one retry `SendAction` (attempt 2). For the **last** person an unknown outcome is an in-place retry (`CancelByTagAction`, then `SendAction` attempt 2), not a next person's send. **The driver runs a step's actions in order, never in parallel**, so the cancel by tag cannot silence the retry; the other driver rules are in [alarms, section 3](alarms.md#3-escalation-built-as-a-machine-not-wired).

A repeat of the same receipt is ignored, and only a different receipt (a late send, the wrong person or attempt) is cancelled; a timeout a millisecond early does nothing and one exactly on it escalates. **It is not wired to any alarm source**, and the mail fallback for DeliveryFailed is not built: the alarm sources and a driver that acts on `RaiseDeliveryFailureAction` do not exist. The test alarm is unchanged. Tests: `EscalationMachineFacts.cs`.

## 12. Routes

All answers are `no-store`. The role check runs before any body is read, on both hosts, and a body over the route's limit is a 413 (the limits are in the [constants table](../../guides/settings-reference.md#constants-not-settings)).

The five calls with no body (subscribe, unsubscribe, check-subscribers and the two `DELETE`s) refuse a request the browser labels cross-site before anything else ([security section 6](../common/security.md#6-the-cross-site-check)).

Static Web Apps gates `/api/alerts/pushover/*` to the four roles and the rest of `/api/alerts*` to the Owner (`public/staticwebapp.config.json`, `swa-config.test.ts`); the server checks again. "Self" means the signed-in person's own record only. Error kinds go on the wire through `ApiProblems.StatusCodeFor`: Validation 400, Conflict 412, Busy 409, RateLimited 429.

| Method | Route (under `/api/`) | Role | Does |
|---|---|---|---|
| GET | `alerts/pushover/me` | Crew, Lookout, Editor, Owner (self) | `{ subscribed, since }`; never the key |
| POST | `alerts/pushover/subscribe` | self | Starts an attempt; answers `{ url }` ([7.1](#71-the-address-pushover-is-sent)) |
| POST | `alerts/pushover/unsubscribe` | self | The same for leaving; only when subscribed |
| POST | `alerts/pushover/return` | self | Body `{ rand, pushoverUserKey, unsubscribed, declined }`; answers `{ outcome }` ([7.3](#73-what-a-return-may-change)) |
| GET | `alerts/people` | Owner | The people who may be alerted and have a channel or are on the list: `personId`, `name`, `roles`, `pushover { subscribed, since }`, the **masked** email (`s•••@example.com`) or null, `onList`, `position`, `eligible`. Never the key or an unmasked email. |
| PUT | `alerts/people/{personId}/email` | Owner | Body `{ email }`; checked, lower-cased, stored; answers the person's row |
| DELETE | `alerts/people/{personId}/email` | Owner | Clears it |
| DELETE | `alerts/people/{personId}/pushover` | Owner | Clears the stored key. The answer says it does not unsubscribe them at Pushover. |
| POST | `alerts/check-subscribers` | Owner | Asks Pushover about every stored key (sends nothing), clears the dead ones, answers `ok`, `cleared` or `error` per person with Pushover's own text |
| GET | `alerts/pushover-token` | Owner | `{ set, updatedAt }` only |
| PUT | `alerts/pushover-token` | Owner | Write-only; checked with Pushover, audited, then stored ([9.2](#92-the-pushover-application-token)). Invalid token: 400. Pushover unwilling or unreachable: 412, nothing changed. |
| POST | `alerts/test` | Owner | Body `{confirm: true}` (at most `TestAlarmRoutes.MaxRequestBytes`); starts a test and answers the current record. No confirm: 400 on `confirm`. A test running: 409. Within the cool-down: 429. Nobody to ring: 400; an outage while checking keys, or an abort: 412, with the text. |
| GET | `alerts/test` | Owner | The running test, or the last finished one, and the older results (`TestAlarmResponse`); advances a running test |

The logic is `Libs/NashaApi/Alerts/AlertsApi.cs` (over `PushoverSubscriptions` and `AlertPeopleAdmin`) and `TestAlarmApi.cs` (over `TestAlarmService`); the hosts are `NashaWeb` `AlertsEndpoints` and `NashaFn` `AlertsFunctions` and `TestAlarmFunctions`.

The test alarm answers carry first names, states, times and plain-words messages only. A test (`TestAlarmHostFacts.cs`) searches every answer for the fake keys, emails, receipt text and `acknowledged_by`.

## 13. Settings

Each entry names what reads it; values, patterns and limits are in the [settings reference](../../guides/settings-reference.md).

| Setting or option | Read by | What it does here |
|---|---|---|
| [`Nasha:Alerts:PushoverSubscriptionUrl`](../../guides/settings-reference.md#nasha-alerts-pushoversubscriptionurl) | `PushoverSubscriptions` | The address people subscribe through. Owner only, the alarm confirmation on every change. Empty by default; nobody can subscribe until it is set. |
| [`Nasha:Alerts:Recipients`](../../guides/settings-reference.md#nasha-alerts-recipients) | `AlertRecipients`, `AlertRecipientsCheck` | The alert list: person ids in escalation order. At least one entry once set, at most the catalog's limit, the alarm confirmation on every change. Who may be added is in [6.2](#62-who-is-alerted). |
| [`Nasha:Alerts:EscalateMinutes`](../../guides/settings-reference.md#nasha-alerts-escalateminutes) | `TestAlarmService` | Sets the emergency timing ([section 11](#11-emergency-timing-and-escalation)). |
| [`Nasha:Alerts:WeeklyTest`](../../guides/settings-reference.md#nasha-alerts-weeklytest) | nothing yet | Stays "Coming soon" ([section 18](#18-not-built)). |
| `Nasha:Site:PublicUrl` (`SiteOptions.PublicUrl`) | `PushoverSubscriptions.ReturnAddress` | The base of the return links. Default `https://www.svnasha.com/`, validated at start: https, no path. |
| `Nasha:Pushover:BaseAddress` (`PushoverOptions`) | `PushoverClient` | Default `https://api.pushover.net/`, https and no path, validated at startup. |
| `Nasha:SecretStore:VaultName` (app setting `Nasha__SecretStore__VaultName`, set by `Infra/modules/functionApp.bicep`) | `KeyVaultSecretStore` | Validated at startup in Test and Prod, so a missing one stops the app. |
| `Nasha:AlertMail:AcsEndpoint`, `Nasha:AlertMail:Sender` | `AlertMailers` | The information email ([section 18](#18-not-built)). |

## 14. The cards

### 14.1 Who is alerted

On the Owner's settings page, the **Alarm recipients** row in "Alerts and devices" > "Who is alerted" is drawn by `AlertPeopleCard.tsx` (the "Pushover subscription address" row sits just below as an ordinary text row). It shows:

- the people **on the alert list in order**, each with their channels (Pushover since when; the masked email), Move up, Move down, Remove from list, Remove subscriber (with a confirmation that says it does not unsubscribe them at Pushover), and add or remove an email;
- **Add to the alert list**: anyone who has subscribed and is not on the list;
- the Owner's own Subscribe or Unsubscribe;
- **Check subscribers** with a plain line per person;
- the write-only **Pushover application token** field (a password field, never prefilled, cleared after saving, shows only "Set on <date>" or "Not set").

A change to the list is saved as the setting (`model.save`), so it gets the same alarm confirmation dialog and the same audit entry as every alarm setting. The people come from `GET /api/alerts/people` and are read again after each change.

### 14.2 Test alarm

The **Test alarm** row of Alerts and devices (`TestAlarmCtl.tsx`): a button with a confirmation that says it will ring the phones of everyone on the list; while a test runs, who has acknowledged (with the time in the boat's time zone) and who has not; the last results; and the server's own words for every error.

Light and dark themes, keyboard use, and a status region that announces changes. The weekly test row stays "Coming soon".

### 14.3 The Account section

`PushoverSection.tsx` on `/account/`: a "Pushover alarms" section for the four working roles only (it asks `/api/me` and draws nothing for anyone else). It shows "Not subscribed" or "Subscribed since <date>", a Subscribe or Unsubscribe button that calls the route and sends the browser to the address it answers (only ever to `https://pushover.net/subscribe/...`), and three plain sentences: Pushover will ask them to sign in and confirm; alarms ring every phone on their Pushover account; they can leave any time.

`PushoverControls.tsx` is shared with the Who is alerted card.

## 15. Failures and edge cases

| Situation | What happens | Audited |
|---|---|---|
| The application token is unset or the secret store cannot be read | `TokenMissing`: a loud failure, never a skipped send. A test alarm part-way through aborts. | An abort is audited ([10.5](#105-the-audit)) |
| Pushover says the token is invalid | `InvalidToken` (Conflict). Before a test: nothing is sent. Saving a new token: 400, nothing changed. | Not for a refused save |
| Pushover is down, or answers 5xx | Other calls are retried by the resilience handler (5xx, timeout, network only); then `Unavailable`. A subscribe return stores nothing. A test alarm stops before sending, or aborts. A **send** is never retried: see the next row. | Abort only |
| A send ends with an unknown outcome (`Unavailable`: timeout, network error, 5xx, an unreadable answer) | The run cancels by that person's tag at once and words the person "May have rung" (never "Not rung"; the outcome still cannot be AllAcknowledged). If the cancel by tag fails too: "May be ringing; cancel failed", the original failure text is kept, and a problem is added. A known refusal (4xx, 429, dead key) does not cancel and keeps "Not rung". | Result entry: `may have rung: <name>` or `may be ringing, cancel failed: <name>` |
| HTTP 429 (monthly limit used) | `LimitReached`; never retried. | No |
| A key Pushover calls dead | A subscribe return refuses it and stores nothing. A test alarm and Check subscribers clear it from the person and say they need to subscribe again. | `alerts.pushover.key.cleared`; test: `key cleared: <name>` |
| A forged, replayed, expired or wrong-kind return link | One plain refusal, no change. | No (nothing changed) |
| Two returns at once | The clear of the attempt is re-checked inside the write; one applies, the other is refused. | One entry |
| The clock goes back | An attempt older than the lifetime plus the skew allowance is not live; a test's finish time in the future does not block the next test; a poll in the future counts as due; events are applied at `max(now, last event)`. | n/a |
| A save of the test record fails or is Busy | Read again, the outcome applied on top of what is stored, one more try. Still failing: abort. | Abort entry |
| A send throws part-way, or the client cancels mid-send | Abort: every receipt rung is cancelled, **and the tag of that one person is cancelled too when a send was in flight** (it has no receipt), the record is closed, 412. A store that throws (Cosmos on a 429 or 503) aborts the same way; a client disconnect aborts and then lets the cancellation go on. | `alert.test.result`, outcome Aborted (always written; if the audit itself fails that reaches the caller loudly) |
| A receipt cannot be cancelled | During an abort: noted on the run with how many phones may keep ringing until their time runs out, stored as `CancelPendingPersonIds`, and retried by the timer until each receipt's own expiry; a new test is refused (409) meanwhile. At a normal end: shown as a problem. | `receipts not cancelled: N` in the abort entry, then "Cancel retry finished". A failed cancel by tag is not retried by the timer (no receipt to retry): the abort entry says `a send was in flight: cancel by tag failed`, the answer says a phone may be ringing with no receipt |
| The "test alarm sent" audit entry cannot be written | The record is closed and the call fails; nothing rang. | The failure itself is the signal |
| A test is already running, or one just finished | 409 or 429 with the wait. | No |
| Nobody on the list has a working key (including only email-only people) | 400, nothing sent, nothing stored, nothing emailed. | No |
| A listed person left, lost their role or has no channel | Not rung; named as "Not rung" with the reason; the outcome can never be AllAcknowledged. | In the result entry (`failed: <name>`) |
| An alert email fails | Shown on the card, never hidden; it never changes the outcome. | `email failed: <name>` |
| The Owner removes a stored key | The key is cleared here only; they stay subscribed at Pushover until they leave themselves. | `alerts.pushover.key.cleared` |
| The token is saved but its date cannot be written | A second audit entry and a 412 saying to save it again. | `alerts.pushover.token.change-failed` |
| A telemetry dependency record carries the token in a query | Cut to `?redacted` before it is sent (NashaFn). | n/a |

## 16. Things that must stay

- **The key, the application token, an email, a receipt, `acknowledged_by` and the `rand` are never in a response, a log line, an exception text or an audit entry.** Tests serialise every answer and the audit and look for them.
- **A subscription is the person's own act:** the return route reads only the signed-in person's record, never one named in the request.
- **Nothing is stored from a half-finished or unchecked attempt:** every check passes, and Pushover accepts the key, before it is saved. A token is checked with Pushover before it is saved.
- **The role check runs before any body is read**, on both hosts, on every alert route; the Owner-only routes are gated by Static Web Apps and by the server.
- **Fail loudly:** an unset token, a dead key, a bad token, an outage, a 429, a failed email and an abort are each a visible failure with Pushover's own text, token and key removed. A test with nobody to ring is a failure, never "all acknowledged". A test whose audit entry cannot be written is not sent.
- **A phone is never left ringing with no record:** a failed save is retried on top of what is stored, and then the run aborts and cancels every receipt it rang. A receipt that could not be cancelled is retried until it expires.
- **Everyone listed who was not rung stays in the run as Failed**, so a result cannot read as all acknowledged while someone was missed. An email never decides an alarm.
- **State machines stay pure:** `(state, event, time) -> (next state, actions)`, no I/O, an injected clock, time never going backwards, a final result that a late event cannot change, and a timeout exactly on the expiry counting.
- **The secret store can only be written with the set-secret role** and read with Key Vault Secrets User; a secret name works the same in every store.
- **Never change who is alerted, or weaken an alarm, as a side effect:** the list changes only through the confirmed setting.

## 17. Tests

| Where | Covers |
|---|---|
| `Tests/NashaLib.Tests/Notify/TestAlarmMachineFacts.cs`, `EscalationMachineFacts.cs` | The two state machines |
| `Tests/NashaLib.Tests/Notify/PushoverClientFacts.cs` | The Pushover client, with a fake `HttpMessageHandler` |
| `Tests/NashaLib.Tests/Notify/SecretStoreFacts.cs` | One contract over all three stores |
| `Tests/NashaLib.Tests/Notify/TestAlarmServiceFacts.cs`, `TestAlarmStoreFacts.cs` | The test alarm service and its record |
| `Tests/NashaLib.Tests/Notify/TestAlarmHostFacts.cs` | The test alarm routes on both hosts, and no secret in any answer |
| `Tests/NashaLib.Tests/Diagnostics/QueryRedactingTelemetryProcessorFacts.cs` | The telemetry query redaction |
| `Tests/NashaLib.Tests/People/PeopleAlertFieldsFacts.cs` | A sign-in keeps the alert fields (in-memory and document store), the write rule, the stored document |
| `Tests/NashaLib.Tests/Notify/PushoverAttemptsFacts.cs` | The `rand`: size, hash only, matching, expiry edges, a clock that jumps, the key shape, the fixed-time compare |
| `Tests/NashaLib.Tests/Notify/PushoverSubscriptionsFacts.cs` | The address and its encoding, every refusal (forged, someone else's, replayed, expired, wrong kind, blank or malformed key, a key Pushover rejects, Pushover down, two returns at once), decline, leave, audit |
| `Tests/NashaLib.Tests/Notify/AlertRecipientsFacts.cs` | The list order and who is eligible, clearing a key, who may be added |
| `Tests/NashaLib.Tests/Notify/AlertPeopleAdminFacts.cs` | The people list and masking, email set and clear, remove subscriber, check subscribers, the write-only token, no secret in any answer, audit or error |
| `Tests/NashaLib.Tests/Notify/AlertsIntegrationFacts.cs`, `Tests/NashaLib.Tests/Logbook/DisabledPersonFacts.cs` | The real recipients list feeding the test alarm service in the setting's order, with a dead key cleared from the people store; a disabled person skipped and listed as no longer on the team |
| `Tests/NashaLib.Tests/Notify/AlertsApiFacts.cs` | The role matrix, self only, no body |
| `Tests/NashaLib.Tests/Hosts/AlertsHostFacts.cs` | Both hosts: roles, no-store, role before body, the body limits |
| `Tests/NashaSite.Tests/unit/lib/swa-config.test.ts` | The `/alerts/*` and `/api/alerts*` rules |
| `Webs/NashaSite/src/components/alerts/*.test.*`, `.../admin/settings/alert-people.test.ts`, `test-alarm-model.test.ts`, `TestAlarmCtl.test.tsx` | The return query, the words, the card's list rules, the test alarm card |
| `Tests/NashaSite.Tests/e2e/account-pushover.spec.ts`, `alert-people.spec.ts`, `test-alarm.spec.ts` | The Account section, the return page's every outcome (light and dark, axe), the Who is alerted card, the Test alarm card |

The Who is alerted card's stateful behaviour is covered by `e2e/alert-people.spec.ts`; there is no jsdom test library, so there is no component unit test for it.

## 18. Not built

- Real alarm sources (wind, heel, bilge, battery, fridge, link, anchor watch) and anything that starts `EscalationMachine`.
- The **delivery-failed email fallback** (TODO): when an alarm cannot be delivered by Pushover, mail the people on the list.
- The **configurable weekly test timer** (`Nasha:Alerts:WeeklyTest` stays "Coming soon") and the separate alert when nobody acknowledges a weekly test.
- Quiet hours and the other alarm settings.
- ACS email in Azure needs two app settings, the ACS endpoint and the sender address (`Nasha__AlertMail__AcsEndpoint`, `Nasha__AlertMail__Sender`). The function app's identity already has the custom "SV Nasha email sender" role (`Infra/modules/email.bicep`), and Bicep sets both settings (`Infra/modules/functionApp.bicep`), so a deploy keeps them; the information email reports "not set up" only when the email module is not deployed.
- Entering the real subscription address and the application token is the Owner's step on the settings page once this is deployed.
