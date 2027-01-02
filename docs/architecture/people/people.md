# People

> Feature: [People administration](../../features.md#people-administration), [Roles and area access](../../features.md#roles-and-area-access), [Sign-in and account](../../features.md#sign-in-and-account).
> Last updated: 2027-01-02 (a sign-in never clears the disabled mark, only `users enable` does; never forget anyone: an account is disabled and never deleted, `users disable` and `users enable` replace `users remove`). Earlier: 2027-01-02 (`reassign-people`).

## 1. The people list and person keys

Code: `Libs/NashaLib/People/` (records in `Domain/`, stores in `Storage/`, the Entra side in `Sources/Entra/`, one class per CLI verb in `Commands/`), `Libs/NashaApi/People/` (`RolesApi`, `MeApi`).

- **People:** who can be assigned tasks, and everyone's name, come from **sign-ins**, through `IPeopleDirectory` (`Libs/NashaLib/People/`), never from configuration or Entra.
  - `RolesApi` (the roles function) is where a sign-in is recorded, because the name and email claims reach only it (the `x-ms-client-principal` header the API sees carries just the object id, `userId`, the provider and `userRoles`).
  - After it has checked that the request names one account, it calls `IPeopleRecorder.RecordAsync`.
  - Anonymous, unaccepted or inconsistent sign-ins record nobody, and a recording failure logs a warning (the exception's type, and for Cosmos its status and sub-status codes, never its message) and still returns the roles.
  - Every sign-in also logs one `Signed in: <name> <email> <oid> roles=… recorded=true|false|updated` line.
  - Each person is one document `person:{objectId}` in the `logbook` container's `nasha` partition (`CosmosPeopleStore`, `InMemoryPeopleStore` for Local and tests), with these fields:
    - `displayName`
    - `roles` (app role values, sorted)
    - `email` (lower case, trimmed, or null)
    - `lastSeen` (UTC)
    - `disabledAt` (UTC, optional): set while the person's Entra account is disabled (see "Disabled people" below)
    - the alarm channels, which a sign-in never changes: `pushoverKey`, `pushoverSubscribedAt`, `alertEmail` and the open `pendingPushover` attempt (personal data, never in a response; [alarm delivery](../notify/alarm-delivery.md))
  - A sign-in **writes only if** the name, email or roles changed or `lastSeen` is more than `PersonRecord.RefreshAfter` (1 day) old, to save RUs.
  - The display name is the name claim, else the part of the email before the `@`, else the highest role's name (`PersonNames.Derive`); a claim of "unknown" or an address counts as no name.
  - Anyone holding one of `Nasha:Logbook:AssignableRoles` (default `owner`, `editor`, `crew`; validated at startup) is assignable, and the settings response lists them as `{ key, name }`, sorted by name.
  - **Roles are as fresh as the person's last sign-in**: someone whose role was removed stays assignable until they next sign in, and someone who has never signed in isn't listed.
  - `LogbookPeople` reads the directory **once per call**, after the role check, and only for calls that name people (settings, the project list and detail, the notes list, and task and note writes; the dashboard and deletes don't).
  - If the store throws, the call fails with a 5xx: the site never gets an empty or made-up list.
  - **Privacy:** names and the email are personal data.
    - The email is stored so the Owner can see who has signed in, but **no API response, audit entry or public page carries it** (`StoredEmailStaysPrivateFacts` sweeps the responses).
    - Logs may name the person (values go through `UntrustedText.ForLog`), but never tokens, secrets, the raw body or the full claim set (`RecordingInRolesApiFacts`).
  - `GetRoles` is reachable only by Static Web Apps (see §4 Platform facts), which is what stops someone posting made-up sign-ins.
  - A sign-in **carries the stored alarm channels over** into what it writes, and a change to them alone never makes a sign-in rewrite the record; the alert routes (`/api/alerts/*`, who may call them, the Pushover subscribe flow and the Owner's alert list) are in [alarm delivery](../notify/alarm-delivery.md).
  - A person editing their own display name is a later feature, as is a view of who has signed in.
  - **Disabled people** (Navin, 2027-01-02: nobody is forgotten; an account is disabled, never deleted):
    - **Where "active" comes from:** the person document mirrors the Entra account. `PersonRecord.DisabledAt` (optional UTC; absent means enabled) is set by `NashaApp users disable` in the same run that disables the account, and cleared **only** by `users enable`. **A sign-in never clears it** (Navin, 2027-01-02): a disabled person's open browser session and issued tokens keep working until they expire, so a stale session can still call the API after a disable, and that call records their name, roles and last seen but must not put them back in the picker or the alert recipients. A sign-in carries the stored `DisabledAt` over, like the alarm channels. `PortalPerson.DisabledAt` carries it to `LogbookPeople`, which keeps their name for every lookup but leaves them out of `Assignable`, and `PersonRecord.CanBeAlerted` is false for them, so alert recipients skip them ([alarm delivery](../notify/alarm-delivery.md)).
    - **Why a mirror and not a Graph read:** the picker and the alert path run on every request and every alarm; a Graph call there would add a dependency, a permission and a failure mode to the safety path, and the only writer of `accountEnabled` we own is the verb. **Trade-off:** disabling in the Entra admin center alone does not reach the logbook, so the person would still be offered and alerted; use `users disable`, and `users list` shows Entra's own state (`Account` column) so a difference is visible.
    - **Names stay:** a disabled person is shown like anyone else on their tasks, projects and notes; nothing extra is shown and no response carries a flag for it.
    - Nothing deletes a person document or an Entra account, and the role assignments stay too: a disabled account cannot start a new sign-in, so they do nothing until `users enable`.
- **Person keys:** a task stores its assignee's **object id** in `assignedTo`, but object ids never leave the server (§4), so every response carries an opaque **person key** instead and every request sends one.
  - `PersonKeys.For` derives it: base64url of the first 12 bytes of SHA-256 over `svnasha.person-key.v1:` plus the lower-case object id, so 16 characters.
  - It's stable (the same person always has the same key, so the site can cache it and filter by it), one-way (the key can't be turned back into the object id) and needs no secret, so there is nothing to rotate.
  - Someone who already knows an object id can confirm it against a key; that's acceptable because the key only stands in for an id the site never sees, and grants nothing.
  - The `v1` prefix lets a later derivation change without colliding.
  - A request's key is mapped back only to someone **assignable now**; anything else (an unknown key, a name, an email, a raw object id, someone without an assignable role) is a 400 with an `assignedTo` field error.
  - The one exception is the task's current assignee, which an edit may keep even after they've lost their role.
  - A disabled person's key is not assignable, so a request naming it is the same 400 on `assignedTo`; keeping them as the current assignee is still allowed, and they keep their name in `assignedToName`.
  - Responses carry `assignedTo` (the key) and `assignedToName`: their recorded name if the people list still has them (even without an assignable role), else **"Unknown member"**, never an error.
  - **Projects work the same way:**
    - `Project.AssignedTo` is an optional object id (an init property, so documents written before it existed read as nobody, with no migration).
    - `ProjectRequest.assignedTo` is a key or empty, and a key that isn't assignable now is a 400 on `assignedTo` unless it is the project's current owner.
    - `ProjectResponse` carries `assignedTo` and `assignedToName`.
    - An update that changes it lists `assignedTo` in the audit entry's fields.
    - The dashboard reads no people list, so its projects carry the key and no name.
  - `LogbookSettingsResponse.currentAssignee` is the caller's own `{ key, name }` (derived with `PersonKeys.For`, never an object id), or null when they aren't assignable.
- **Two sign-ins, one human:** people are keyed by object id, so a second account is a second person.
  - `NashaApp logbook reassign-person` moves `assignedTo` (and, with `--include-authors`, the stamps' `createdBy`/`updatedBy`) to the new id and can delete the old `person:{oid}` document (`--retire-from` or `--merge`); nothing merges on sign-in.
  - `--retire-from` deletes the old record and audits `person.retire`; `--merge` removes the old record for one human's two sign-ins and audits `person.merge` ([logbook maintenance guide](../../guides/logbook-maintenance.md#moving-one-persons-work-to-another-sign-in-logbook-reassign-person)).

## 2. Administering people: `NashaApp users`

- **Where:** verbs in NashaApp (`Libs/NashaLib/People/Commands/Users*.cs`, logic in `Libs/NashaLib/People/`): testable against a fake `IEntraDirectory`, the same dry-run, `--apply` and guard pattern as `logbook migrate-statuses`, and the roles themselves stay in Entra (NashaApp stores no roles).
- **Credential:** the Owner's own sign-in through `Azure.Identity`'s `AzureCliCredential`, in a separate profile folder (`~/.azure-svnasha`, `AZURE_CONFIG_DIR`, set only while the token is fetched, under a lock, by `ProfileCredential`) so the svnasha tenant login never disturbs the `sub-free` login.
  - Never an app secret, key or certificate, and no app permission is granted to any application; the token's `tid` must equal the tenant named by `--tenant` or `NASHA_ENTRA_TENANT_ID` (never committed), and Graph's own organization id is checked too.
  - The verbs have no `--env`; they only ever act on the real tenant, show its name and the signed-in admin's name, and `users disable` and `users enable` need the person's exact email typed. There is no second confirmation: `--apply` alone confirms.
- **Graph client:** a thin typed `HttpClient` client (`GraphEntraDirectory`) behind `IEntraDirectory`, not the Microsoft Graph SDK: about a dozen calls are needed, sign-up toggling lives only on the beta `authenticationEventsFlows` endpoint, and a plain client keeps the retry rule (429 and 503, four tries, `Retry-After`), paging (`@odata.nextLink`) and JSON in view and testable with a fake `HttpMessageHandler`.
  - Users are listed in full and filtered in our code (a small tenant).
- **Adding a person:** sign-up on `svnasha-signin` is off and is opened only to add someone.
  - `users open-window --apply` turns it on and reads it back; the person signs up at the site (the Owner tells them the link; nothing is emailed); `users assign` (or `users set-role`) gives the role; `users close-window --apply` turns it off and reads it back.
  - Nothing closes the window automatically, so forgetting is the risk and `users status` is the guard: it warns loudly while sign-up is on, and `open-window` reminds the Owner to close it.
  - The window is the only proven way to make a code account; `users create` is experimental and unproven.
- **Guest in the CLI:** `list` shows `guest`, `status` counts them, `roles` lists Guest as implicit, and `assign`, `set-role` and `create` refuse `guest`; `lookout` is accepted and the old `shorecontact` gets a "renamed to lookout" error.
  - An identity with issuer `login.live.com` is a `microsoft` account; the tenant administrator (issuer exactly `MicrosoftAccount`) shows `admin (tenant)` on its own line, not as a Guest.
- **Output:** the CLI prints a person's whole email and display name (it runs on the Owner's own terminal on their own tenant, so masking only hides which person is meant); object ids show only as short prefixes. Emails are never in an API response, an audit entry or a public page (`StoredEmailStaysPrivateFacts`, `NoAuditEntryCarriesAnEmail`).

## 3. Leaving, returning, merging and the import

- **Never forgotten (Navin, 2027-01-02):** everyone who has ever signed in keeps their Entra account and their `person:{objectId}` document for good. Leaving means the account is **disabled**, never deleted, and a person who returns is **enabled** again with their roles as they were.
- **Disable and enable:** `NashaApp users disable --email a@b.co [--apply]` and `users enable` change the Entra account and then mirror it on the person document (`DisabledAt`, [section 1](#1-the-people-list-and-person-keys)); each writes one audit entry (`person.disable` or `person.enable`, the field name only) for the logbook mark. Details in [Disabling and enabling people](#disabling-and-enabling-people).
- **When a disabled person comes back:** use `users enable`, never the sign-up window. The window makes a new account, and a second account for an email that has a disabled one is a second person with a second key; only `users enable` brings the history back. If the disabled account was made by the import or by `users create`, its sign-in is the unproven shape of [the trial below](#trial-disabled-accounts-with-no-invitation), so after `users enable` check that they can sign in.
- **Merge:** one human with two sign-in identities is merged by `NashaApp logbook reassign-person`, never automatically.
- **The import makes the accounts:** before any write, `NashaApp import` creates a **disabled** account with no invitation for every person in the archive that has none in the target tenant, matched by stored email ([SQLite archive section 7.2](../export/sqlite-archive.md#72-the-people-map-built-by-the-import)). The Owner then enables and gives roles to whoever should sign in. A person with no stored email stops the import.
- **After an import:** `NashaApp logbook reassign-people <map-file>` moves people's work to new ids in bulk (a corrected map, or a person whose account changed) and keeps every old record ([logbook maintenance guide](../../guides/logbook-maintenance.md#moving-work-to-new-person-ids-logbook-reassign-people)).
  - Assignments always move; authorship moves only with `--include-authors`; the old person document is deleted with `--retire-from` (refused while anything still points at the old id) or `--merge`.
  - It is a dry run unless `--apply`, counts only in its report, and one audit entry per changed document names the fields only. `logbook verify` check 3 flags an assignee with no person document.
- Every writing verb is idempotent and goes through the production guard; `logbook people` is the read-only list.
- **After sign-in:** a Guest lands on `/` (the header island calls `location.replace("/")` once `/api/me` confirms a Guest and the load is the return from sign-in: the URL `/account/?from=signin` or a 15-minute `sessionStorage` marker the Sign in link sets).
  - the sign-up link target is `post_login_redirect_uri=/account/%3Ffrom%3Dsignin` (`UserRules.SignUpUrl`); a deep link to a private page gives the 403 response override, a 302 to `/`; only `/account*` admits every signed-in person.

## 4. Operations: the Owner's step-by-step

Code: `Libs/NashaLib/People/Commands/Users*.cs` (the verbs) and `Libs/NashaLib/People/` (Graph client, rules). Sign-up has run live; `create` does not work (see `users create` below).

`NashaApp users <verb>` adds, lists, re-roles, disables and enables the people of the website in the Microsoft Entra External ID tenant `svnasha`.
Roles are the Entra app roles on `svnasha-web` ([people, security model](../people/people.md#5-sign-in-and-how-roles-reach-the-api)).
The verbs use **your own** Azure CLI sign-in; there is no app secret and no key.

### Why sign-up has to be opened to add someone

A person created in the admin center or through Graph is an **email-with-password** account and keeps asking for a password. A person who **signs up with an email and a code** becomes a *code account*, which is what we want (found when the first account was made, 2026-12-08).

Code accounts are made only by the sign-up page, which exists only while sign-up is **on** in the user flow `svnasha-signin`. So adding a person is four steps:

1. `users open-window --apply`: sign-up is ON.
2. The person signs up at the site with their email and the emailed code (they then see "no access yet", which is expected).
3. `users assign --email <their email> --role <role> --apply` (or `users set-role`) gives them the role.
4. `users close-window --apply`: sign-up is OFF again.

There is no invite verb and no invitation email: you tell the person yourself (the sign-up link is `https://www.svnasha.com/.auth/login/entra?post_login_redirect_uri=/account/%3Ffrom%3Dsignin`, the account page with an arrival marker, so a no-role sign-up lands on the home page). Nothing closes sign-up for you: `users status` warns loudly while it is ON.

**Live finding (2026-12-09):** an account made by `users create` is *not found* by the sign-in flow ("We couldn't find an account with this email address"), so the window really is the only way. While it is open a stranger could create an account, but cannot get in: `svnasha-web` requires an assignment.

### One-time setup

#### The Azure CLI login

The verbs use one login, in its own profile folder so it never mixes with your normal `az login`:

| Used for | Login | Profile folder |
|---|---|---|
| Entra (Graph): people, roles, sign-up | the svnasha tenant, no subscriptions | `~/.azure-svnasha` (override: `--config-dir` or `NASHA_ENTRA_CONFIG_DIR`) |

`NashaApp` sets `AZURE_CONFIG_DIR` only while it fetches each token (a lock; the old value is put back), so you don't export it yourself.

```bash
# Entra login, once (in the svnasha tenant's own profile folder)
AZURE_CONFIG_DIR=~/.azure-svnasha az login --allow-no-subscriptions --tenant <svnasha tenant id>
```

```powershell
$env:AZURE_CONFIG_DIR = "$HOME/.azure-svnasha"; az login --allow-no-subscriptions --tenant <svnasha tenant id>; Remove-Item Env:AZURE_CONFIG_DIR
```

The Entra account needs the **Global Administrator** (or User Administrator plus Application Administrator) role in the svnasha tenant.
The tenant id is **never committed**: pass `--tenant <id>` or set `NASHA_ENTRA_TENANT_ID`.
NashaApp refuses to continue if the token's tenant is not the one named.

#### Settings (environment variables, nothing committed)

| Variable | Meaning |
|---|---|
| `NASHA_ENTRA_TENANT_ID` | the svnasha tenant id (or `--tenant`) |
| `NASHA_ENTRA_CONFIG_DIR` | the Entra profile folder, default `~/.azure-svnasha` (or `--config-dir`) |

### The verbs

Every writing verb is a **dry run unless you add `--apply`**.
The rules for all verbs:

- These verbs have no `--env`: they always act on the real tenant, and naming `--env` is an error.
- Before anything is written the tenant's name and **your own name and address, in full** (it is your own sign-in on your own terminal) are shown, and for `disable` and `enable` you type the exact email; the other verbs change on `--apply` alone.
- Every email the verbs print is shown **in full** (`shannon.sample@outlook.com`), as is every display name: it is your own terminal.
- Object ids are still shown as short prefixes only.
- Add `--tenant` / `--config-dir` to any verb instead of the variables.

```bash
export NASHA_ENTRA_TENANT_ID=<svnasha tenant id>
dotnet run --project Apps/NashaApp -- users status
```

```powershell
$env:NASHA_ENTRA_TENANT_ID = "<svnasha tenant id>"
dotnet run --project Apps/NashaApp -- users status
```

| Verb | What it does |
|---|---|
| `users status` | Checks the tenant, says whether sign-up is ON or OFF, counts people per role (details in the notes below the table). |
| `users list` | Name, full email, created date (UTC), user type, how they sign in, roles (details in the notes below the table). |
| `users roles` | The four assignable roles and what each means, then `guest` as implicit (never assigned, no one can be given it). Needs no sign-in. |
| `users open-window [--apply]` | Turns sign-up ON in `svnasha-signin`, reads it back and reports what the tenant now says. Step 1 of adding a person (see "Why sign-up has to be opened"). |
| `users close-window [--apply]` | Turns sign-up OFF, reads it back. Never asks. The last step of adding a person. |
| `users assign --email a@b.co --role editor [--apply]` | Adds a role, keeping the others. |
| `users unassign --email a@b.co --role crew [--apply]` | Removes one role. |
| `users set-role --email a@b.co --role crew [--apply]` | Replaces all of a person's roles with one. |
| `users disable --email a@b.co [--no-mirror] [--apply]` | Disables the account (never deleted; roles kept), then marks the person disabled in the logbook (see Disabling and enabling people). |
| `users enable --email a@b.co [--no-mirror] [--apply]` | Enables the account again and marks the person enabled in the logbook. |
| `users create ... --experimental` | **Experimental**, see `users create` below. |

Notes on `users status`:

- It gives a loud warning if sign-up is ON, naming `users close-window --apply`.
- It counts people per role, with the people holding none counted as `guest`.
- The tenant administrator is the exception, counted on its own `admin` line.

Notes on `users list`:

- **Email:** a code or password account's sign-in address, otherwise the account's `mail` property, else `(no email)`; never Google's numeric id.
- **How they sign in:** `code`, `microsoft`, `google` or `password`.
- **Roles:** `guest` for anyone without one.
  - `login.live.com` sign-ins are `microsoft` and a normal site account.
  - The tenant administrator, the built-in `MicrosoftAccount` identity whose sign-in name has `#EXT#`, shows `admin (tenant)` instead of `guest`, because it is not a site visitor.

A person is found by their sign-in email; none or several matches is an error.
**The last Owner can't be unassigned or demoted**, and a changed role takes effect when the person signs in again (a current session keeps the old roles).

```bash
dotnet run --project Apps/NashaApp -- users list
dotnet run --project Apps/NashaApp -- users set-role --email pat@example.org --role editor --apply
```

```powershell
dotnet run --project Apps/NashaApp -- users list
dotnet run --project Apps/NashaApp -- users set-role --email pat@example.org --role editor --apply
```

#### Adding someone

```bash
dotnet run --project Apps/NashaApp -- users open-window --apply
# the person signs up at the sign-up link (above) and sees "no access yet"
dotnet run --project Apps/NashaApp -- users assign --email pat@example.org --role crew --apply
dotnet run --project Apps/NashaApp -- users close-window --apply
dotnet run --project Apps/NashaApp -- users status       # sign-up should say OFF
```

```powershell
dotnet run --project Apps/NashaApp -- users open-window --apply
dotnet run --project Apps/NashaApp -- users assign --email pat@example.org --role crew --apply
dotnet run --project Apps/NashaApp -- users close-window --apply
```

- `open-window` and `close-window` read the setting back and print what the tenant now says; a close that cannot be confirmed is an error, so check `users status`.
- `assign` finds the person by their sign-in email, so run it after they have signed up; "No one in the tenant has that email" means they have not finished sign-up.
- Tell them to sign in again at `https://www.svnasha.com/account/`: a changed role takes effect at the next sign-in.
- Several people in a row: leave the window open, assign each, then close once.
- Closing is your job: while sign-up is ON a stranger could create an account (without a role they still get nothing).

#### Roles: Lookout and Guest

The assignable roles are `owner`, `editor`, `lookout` and `crew`, in the order Public, Crew, Lookout, Editor, Owner, each including the ones before it ([security](../common/security.md#1-roles-and-visibility-by-area-and-role)); `lookout` is the person ashore keeping an eye out for the boat; it was called `shorecontact`, and that name now gives a "renamed to lookout" error.
**`guest` is not a role you give**: it is what a person with no role is, with exactly the public's rights.

`assign`, `set-role` and `create` refuse it.
`list` shows them as `guest` in the Roles column.
They are still recorded in the people list when they sign in.

**The order (Navin does these; the two scripts change Entra):**

1. **Deploy the code first** (the roles function that answers `guest`, the site, `NashaApp`).
   Until it is live, turning "assignment required" off would let a role-less person sign in with no Guest handling.
2. `pwsh Infra/entra/Set-AssignmentRequired.ps1` (dry run: prints "assignment required, before: True, wanted: False"), then again with `-Apply` and type `yes`.
   - It reads the setting back ("after: False"). The profile is `~/.azure-svnasha` and the tenant comes from the public OpenID Connect metadata; nothing is committed or printed that is secret.
   - From then on someone who signs up without a role is no longer stopped by Entra's AADSTS50105 page.
   - They land on the **home page**.
   - The account page is still one click away in the menu, where it reads "Thanks for signing up. You don't have access yet; Navin will give you a role. You can sign out below."
   - Give them a role with `users assign` (or `users set-role`) and they get it at their next sign-in.
   - `-Required` turns the setting back on.
3. `pwsh Infra/entra/Rename-ShoreContactRole.ps1` (dry run, then `-Apply`) renames the app role's value to `lookout` and its display name to `Lookout` through `az ad app update --app-roles`, keeping its id and every other field; it refuses if anyone holds the role (nobody does today).
   - Run it after the code is deployed, since the old code doesn't know `lookout`. Its description still says "shore"; it prints that so you can fix the wording in the admin center if you like.

Neither script is run by the build; both are dry runs unless you pass `-Apply`.

### `users create` (experimental)

`users create --email a@b.co --display-name "Pat" --role crew --experimental [--apply]` tries to make a person **without** opening sign-up.
It mimics the shape read from a real code account: user type Member, enabled, **no password profile**, identities `federated/mail` (the email) and `userPrincipalName` (the tenant's default domain).
It then gives the role.

**What was learned (2026-12-09):** in this tenant a real code account's `userPrincipalName` is an **opaque random GUID** at the default domain (`<guid>@svnasha.onmicrosoft.com`), not derived from the email.
So the sign-in name is a **fresh random GUID** (never the template's); the older email-derived shapes (`{email}`, `{local}_{domain}`, `{local}`) are still understood.
Only a code account (federated issuer `mail`) is used as the template: a Microsoft-account admin (`name_outlook.com#EXT#@...`) never is.

The command prints the pattern source (its full email) and the **shape** of the sign-in name it would create (letters shown as `a`, digits as `9`), never the name itself.
If no code account exists it says so; if one exists with a shape it can't copy it shows that shape only.
A dry run (no `--apply`) writes nothing.

**Live result (2026-12-09): it does not work.** An account made this way is not found by the sign-in flow ("We couldn't find an account with this email address"), so use the sign-up window ("Why sign-up has to be opened").
If you try it again: it is **unproven and may produce a password account**.

- **To test:** run with `--apply` for a spare address you can read, then in a private browser window, with sign-up OFF, open `https://www.svnasha.com/account/` and sign in with that email.
- **Pass:** it emails a code.
- **Fail:** a password prompt or "account doesn't exist".
- **Clean up** either way with `NashaApp users disable --email <that address> --apply` (an account is never deleted); after a failure, use the sign-up window ("Why sign-up has to be opened").

If it passes, record it as a dated note on the [people administration](../../features.md#people-administration) feature.

### Disabling and enabling people

`users disable --email a@b.co --apply` shows the person (name, full email, sign-in kind, roles, whether the account is enabled), asks you to **type their exact email**, and switches the account off (`accountEnabled` false). **Nothing is deleted and their role assignments are kept**, so `users enable` restores them exactly. It refuses the **last enabled Owner** and **the account you are signed in with**.
`users enable --email a@b.co --apply` asks for the same typed email and switches the account on again. **It is the only thing that clears the logbook mark**; the alert recipients list is never edited by either verb, so a recipient who was skipped while disabled is alerted again on enabling only if they are still listed and hold a working role.

**Both also mirror the logbook.** The person's name stays on their tasks, projects and notes whatever happens; the mirror (`DisabledAt`) keeps them out of the assignee picker and the alert recipients while the account is disabled.

In one run the verb looks up the person's object id and email, changes the Entra account, and **only once that has worked** runs the same code against **production**: the usual `This acts on PRODUCTION data. Type 'prod'` prompt and the check of your Azure sign-in against `NASHA_OWNER_OBJECT_ID`, exactly like `--env prod`; set that variable first. The verb itself still has no `--env`.

- **Guests are skipped:** only people holding an app role (owner, editor, crew or lookout) can be assigned work or alerted. For a Guest it prints `Guest: no logbook person to mark.`, with no `prod` prompt and no logbook access.
- **Dry run (no `--apply`):** shows the account change, asks for the `prod` confirmation and previews the logbook mark, then writes nothing.
- **No person record** (they never signed in to the site): it says so plainly and succeeds.
- **`--no-mirror`:** changes Entra only, never touches the logbook, and prints the command to run later.
- **If the logbook mark fails or you decline the `prod` prompt:** the Entra account **has already changed**, so the run prints `WARNING: The Entra account IS disabled but <email> is NOT marked ...` with the exact command and exits with an error. Run it again; it is safe to repeat.

```bash
NashaApp users disable --email a@b.co --apply
NashaApp logbook people --env prod                                   # who is enabled or disabled, and what points at them
NashaApp users enable --email a@b.co --apply                         # they return
```

If the old account was the **same person** (two sign-ins, for example a code account and a Google one), do not disable them: run `NashaApp logbook reassign-person --from <old> --to <keeper> --merge --apply --env prod` to move everything and remove the old record, after signing out of the old account in every browser ([logbook maintenance guide](../../guides/logbook-maintenance.md#merging-two-sign-ins-of-one-person---merge)).

**Someone disabled in the Entra admin center instead** is still offered and alerted until `users disable` runs for them; `users list` shows the `Account` column straight from Entra, so the difference is visible.

#### Trial: disabled accounts with no invitation

The import and `users create` build an account the same way: user type Member, **disabled**, no password profile, identities `federated/mail` and `userPrincipalName` ([`users create`](#users-create-experimental) describes the shape and that a code account made this way was not found by the sign-in flow on 2026-12-09). The real Graph call is written and unproven. **Trial, on a test tenant, not the real one:**

1. Create a disabled account the import way (for a spare address you can read). Pass: Graph answers 201 and the account shows `accountEnabled: false` with no invitation email.
2. `users enable` it, then in a private browser window open `https://www.svnasha.com/account/` and sign in with that email. Pass: it emails a code. Fail: "We couldn't find an account with this email address".
3. Disable it again and try to sign in: it must be refused.
4. With it still disabled, sign up through the window with the same email. Record what happens (a clash, or a second account).

Record the result as a dated note on the [people administration](../../features.md#people-administration) feature.

### Safety rules

- Dry run first; `--apply` is the only thing that writes (and counts as writing for the production guard).
- Output shows people's full emails and display names (your own terminal), never full object ids or sign-in names (shapes only); tokens are never printed.
  Emails still never appear in an API response or an audit entry.
- `--show-email` is still accepted and does nothing (full is the default), so old scripts keep working.
- The tenant is checked against the token's tenant id before any call; a mismatch refuses.
- Graph calls retry on 429 and 503 (up to 4 tries, honouring `Retry-After`).
- The Owner role is never lost by accident (last-Owner guard), and sign-up is never left open silently: `open-window` reminds you to close it and `status` warns while it is ON.
- Sign-up is the only thing that makes code accounts; do not create people in the admin center or by script.

### Troubleshooting

| Message | Meaning |
|---|---|
| "profile folder ... does not exist" | log in as in "The Azure CLI login", or give `--config-dir` |
| "different tenant than the one asked for" | the Entra profile is signed in to another tenant: log in again with `--tenant` |
| "Microsoft Graph answered 403" | the signed-in account lacks an admin role in the svnasha tenant |
| "No one in the tenant has that email" (from `assign`) | they have not completed sign-up yet; wait, or `close-window --apply` to give up |
| "Sign-up is still ON after asking for OFF" (or the reverse) | the read-back disagrees: run `users close-window --apply` again, then `users status` |

### Rebuilding the sign-in tenant

How the Entra External ID tenant `svnasha` was set up (2026-12-08), for rebuilding it or checking it. Why it is shaped this way: [people, security model](../people/people.md#5-sign-in-and-how-roles-reach-the-api). The role `lookout` was first created as `shorecontact` with the id below and renamed by `Infra/entra/Rename-ShoreContactRole.ps1`, so a rebuild creates `lookout` directly.

Run by the main session after Navin approves each change; nothing here is in Bicep (the Graph Bicep extension can't create client secrets and has no `what-if`, so we use `az rest`). `*.ciamlogin.com` is not on the Claude Code allowlist, but the sign-in happens in Navin's browser, so that doesn't matter.

**What exists** (created or changed):

| # | Where | What |
|---|---|---|
| 1 | `svnasha` tenant | app registration **`svnasha-web`** with four app roles (`owner`, `editor`, `crew`, `lookout`, users only): web redirects: the login callback `/.auth/login/entra/callback` and the logout callback `/.auth/logout/entra/callback` of `www.svnasha.com`, `svnasha.com`, `www.sailingnasha.com` and `sailingnasha.com`, and the front-channel logout URL `https://www.svnasha.com/.auth/logout/entra/callback`, ID tokens on, Graph `openid profile email` with admin consent, optional ID-token claim `email`; its service principal (**Assignment required** was on until the Guest role was built) |
| 2 | `svnasha` tenant | one **client secret** on `svnasha-web`, 180 days (ends 2027-06-05) |
| 3 | `svnasha` tenant | user flow **`svnasha-signin`**: email one-time code, **sign-up turned off**, collects email and display name; `svnasha-web` linked to it |
| 4 | `svnasha-swa` | application settings **`ENTRA_CLIENT_ID`** and **`ENTRA_CLIENT_SECRET`** |
| 5 | Navin's calendar | reminder on 2027-05-06 to rotate the secret |
| 6 | `svnasha` tenant | Navin's account, made through a sign-up window (see above), assigned **Owner** on `svnasha-web` |

**Commands:**

1. **Sign in to the external tenant in a separate CLI profile**, so its session never mixes with `sub-free`.
   Graph calls need Application Administrator and External ID User Flow Administrator (or Global Administrator).
   If the Azure CLI's token lacks a Graph scope (403 on the user flow), do that step in the Entra admin center; the portal path is given.
   ```sh
   export AZURE_CONFIG_DIR="$HOME/.azure-svnasha"
   az login --tenant <svnasha tenant id> --allow-no-subscriptions
   ```
2. **App registration** `svnasha-web` with its app roles (row 1). The three scope ids are Graph's public `openid`, `profile` and `email` permissions. The app role ids are fixed here so the doc and the tenant agree; they aren't secrets.
   ```sh
   app=$(az rest --method POST --url https://graph.microsoft.com/v1.0/applications --body '{
     "displayName": "svnasha-web", "signInAudience": "AzureADMyOrg",
     "web": { "redirectUris": [
                "https://www.svnasha.com/.auth/login/entra/callback",
                "https://svnasha.com/.auth/login/entra/callback",
                "https://www.sailingnasha.com/.auth/login/entra/callback",
                "https://sailingnasha.com/.auth/login/entra/callback",
                "https://www.svnasha.com/.auth/logout/entra/callback",
                "https://svnasha.com/.auth/logout/entra/callback",
                "https://www.sailingnasha.com/.auth/logout/entra/callback",
                "https://sailingnasha.com/.auth/logout/entra/callback"],
              "logoutUrl": "https://www.svnasha.com/.auth/logout/entra/callback",
              "implicitGrantSettings": { "enableIdTokenIssuance": true } },
     "appRoles": [
       { "id": "a346b43d-0c57-41db-9ee0-91efa8323c5b", "value": "owner", "displayName": "Owner", "description": "Manages users, roles and boat devices.", "allowedMemberTypes": ["User"], "isEnabled": true },
       { "id": "3cfa324c-4237-441c-9f7c-1235702d4788", "value": "editor", "displayName": "Editor", "description": "Creates and edits content and sends boat commands.", "allowedMemberTypes": ["User"], "isEnabled": true },
       { "id": "06dd8bfa-84e1-4cfc-b80c-3904a3848c0c", "value": "crew", "displayName": "Crew", "description": "Sees the exact live location and Crew content.", "allowedMemberTypes": ["User"], "isEnabled": true },
       { "id": "48f9434a-adb7-402c-933d-0ff7e3d2d33c", "value": "lookout", "displayName": "Lookout", "description": "Sees the position during passages.", "allowedMemberTypes": ["User"], "isEnabled": true } ],
     "requiredResourceAccess": [{ "resourceAppId": "00000003-0000-0000-c000-000000000000", "resourceAccess": [
         { "id": "37f7f235-527c-4136-accd-4a02d197296e", "type": "Scope" },
         { "id": "14dad69e-099b-42c9-810b-d002981feec1", "type": "Scope" },
         { "id": "64a6cdd6-aab1-4aaf-94b8-3cc8405e90d0", "type": "Scope" } ] }],
     "optionalClaims": { "idToken": [{ "name": "email", "essential": false }] } }')
   appObjectId=$(jq -r .id <<<"$app"); appId=$(jq -r .appId <<<"$app")
   # Assignment required: only people assigned a role can sign in.
   sp=$(az rest --method POST --url https://graph.microsoft.com/v1.0/servicePrincipals \
     --body "{\"appId\":\"$appId\",\"appRoleAssignmentRequired\":true}" --query id -o tsv)
   graphSp=$(az rest --url "https://graph.microsoft.com/v1.0/servicePrincipals(appId='00000003-0000-0000-c000-000000000000')" --query id -o tsv)
   # Admin consent, so nobody sees a consent prompt (required when assignment is required).
   az rest --method POST --url https://graph.microsoft.com/v1.0/oauth2PermissionGrants --body "{
     \"clientId\":\"$sp\",\"consentType\":\"AllPrincipals\",\"resourceId\":\"$graphSp\",\"scope\":\"openid profile email\"}"
   ```
3. **Client secret, straight into Static Web Apps, never printed or saved** (rows 2, 4, 5):
   ```sh
   secret=$(az rest --method POST --url "https://graph.microsoft.com/v1.0/applications/$appObjectId/addPassword" \
     --body '{"passwordCredential":{"displayName":"svnasha-swa","endDateTime":"2027-06-05T00:00:00Z"}}' --query secretText -o tsv)
   AZURE_CONFIG_DIR="$HOME/.azure" az staticwebapp appsettings set --name svnasha-swa --resource-group svnasha-rg \
     --subscription sub-free --setting-names "ENTRA_CLIENT_ID=$appId" "ENTRA_CLIENT_SECRET=$secret" --output none
   unset secret
   ```
   *Later (recommended):*
   - Keep the secret in `svnasha-kv` with `--expires`.
   - Give `svnasha-swa` a system identity with Key Vault Secrets User.
   - Set the app setting to `@Microsoft.KeyVault(VaultName=svnasha-kv;SecretName=entra-client-secret)`, so Key Vault's near-expiry event can warn through `svnasha-alerts` (like the boat device credentials).

   That is an Azure change for a later what-if.
4. **User flow** `svnasha-signin`, sign-up off, and the app link (row 3).
5. **The first Owner:** do not use *Users › New user* (see "Why sign-up has to be opened"). Turn sign-up on in `svnasha-signin`, sign up at `/account/` with the email and the code, turn sign-up off, then *Enterprise apps › svnasha-web › Users and groups › Add user/group*: the person, role **Owner**.
6. **Push the code.** CI publishes the site (auth, routes and `rolesSource` in `staticwebapp.config.json`) and the API (`/api/GetRoles`, `/api/me`).
7. **Sign in** at `https://www.svnasha.com/account/`; it should show Owner in both rows. Then `scripts/check.sh live` must pass ([deploy runbook](../../guides/deploy.md#4-routine-infrastructure-deploy)).

Admin-created users signing in with an email code is documented for external users but was never tried here; if it fails, switch sign-up on for one sign-in (the PATCH in step 4), then off again.
A Global Administrator skips any assignment check, so test with a separate account, never with an admin one.

## 5. Sign-in and how roles reach the API

> Moved here from the architecture overview. The roles and the area table are in [security §1](../common/security.md#1-roles-and-visibility-by-area-and-role).

### Sign-in and who may sign in

- **Sign-in:** Entra External ID (tenant `svnasha`) with an **email one-time code only, for everyone**: one Static Web Apps custom OpenID Connect provider, **`entra`**, and one app registration, `svnasha-web`.
  - There is no second factor and no second sign-in; what someone may do depends only on their roles, checked on the server. The platform facts behind this are in "Platform facts" below; how the tenant is set up is in the [people, rebuilding the sign-in tenant](people.md#rebuilding-the-sign-in-tenant).
- **Who may sign in:** self-service sign-up is turned off in the user flow except while the Owner has it open to add a person, so only people the Owner has let sign up can sign in.
  - **Assignment required** on `svnasha-web` was ON until someone without an assignment saw Entra's error page (AADSTS50105) and never got a session.
  - It is turned OFF with `Infra/entra/Set-AssignmentRequired.ps1`, **after the Guest code is deployed**, so a signed-in person with no role reaches the site as a **Guest** (the effective role) and the account page tells them so.
  - Global Administrators skip any assignment check, so never test with one.

### Managing roles

- **Managing roles:** the Owner assigns, changes and removes roles in the Entra admin center (Enterprise apps → `svnasha-web` → Users and groups).
  - To add someone (`users open-window`, `users assign`, `users close-window`):
    1. The Owner briefly turns sign-up on.
    2. The person signs up with their email and the code.
    3. Then the Owner assigns their role and turns sign-up off again (creating people in the admin center makes email-with-password accounts; [people, why sign-up has to be opened](people.md#why-sign-up-has-to-be-opened-to-add-someone)).
  - Entra's audit log records every assignment change (see the audit log).
  - The logbook doesn't read the assignments (Graph app-only access needs a premium add-on): it lists the people who have **signed in**, with the roles their token carried ([logbook](../logbook/logbook.md)).
  - Changing assignments from the portal would need a permission to write app role assignments and its own decision.
  - **Update:** `NashaApp users` now changes assignments and opens and closes sign-up, using the Owner's own Azure CLI sign-in (no app permission, no secret) ([people, operations](people.md#4-operations-the-owners-step-by-step)).
  - **Crew dates are not automatic:** the Owner removes the assignment when the trip ends.

### How roles reach the API

- **How roles reach the API:** at each sign-in Static Web Apps calls our roles function (`POST /api/GetRoles`, `Libs/NashaApi/People/RolesApi.cs`) with the sign-in's claims.
  - It passes on the `roles` claim, keeping only the four known names, exactly and case-sensitively, or `guest` when none is left (so a retired or unknown value such as `shorecontact` never counts).
  - It reads no store, changes nothing, and records the person in the people list with their real roles only.
  - Static Web Apps then puts those roles in `x-ms-client-principal` on every request, and NashaApi **checks them on the server for every call** (`Libs/NashaApi/Common/Auth/RoleGuard.cs`).
  - A malformed, duplicated or unknown header is anonymous, and unknown role names don't count (`NashaPrincipal.cs`).
  - A signed-in principal with no app role holds `Guest` alone, derived there, never read from the header.
  - Static Web Apps documents that a `rolesSource` function can't be called from outside, and NashaWeb maps it only in Local.
- **When changes take effect:** roles are fixed for the session, so an assignment or removal in Entra applies at the person's **next sign-in**.
  - Static Web Apps doesn't document its session length; App Service authentication, which it follows, keeps a session for 8 hours. The real length has not been measured (README, "Still open").
  - Blocking someone's account in Entra stops new sign-ins, but a session already open lasts until it ends.
  - **Never gate sensitive data on route rules alone**; the API is the access control.

### Platform facts

- **Platform facts (found while building the sign-in, Microsoft Learn 2026-12-07; the claim shape was seen live 2026-12-08):**
  - A Static Web Apps custom OpenID Connect provider needs the Standard plan, **disables every preconfigured provider**, and takes the client id and secret as application-setting **names** (`ENTRA_CLIENT_ID`, `ENTRA_CLIENT_SECRET` on `svnasha-swa`).
    The callback is `/.auth/login/entra/callback` on whichever host the visitor used (`www.svnasha.com` first; each host's callback is a redirect URI of `svnasha-web`); the metadata URL is `https://svnasha.ciamlogin.com/e467d860-84b4-4c5f-8319-1ca3e6f20db2/v2.0/.well-known/openid-configuration` (the tenant id is public).
  - The **roles function** (`auth.rolesSource: "/api/GetRoles"`, a preview feature) is POSTed `{identityProvider, userId, userDetails, claims[{typ,val}], accessToken}` after each sign-in and must answer `200 {"roles":[...]}`.
    - Once configured it can't be called from outside (`www` answers 404, the function app 401), and invitation roles are ignored. Limits: 25 roles by invitation, unlimited this way; the config file allows 50 distinct roles and 20 KB.
  - **The claims reach only the roles function and `/.auth/me`:** the `x-ms-client-principal` header sent to the API carries `identityProvider`, `userId`, `userDetails` and `userRoles`, so NashaApi can't read `amr` or any other claim per request.
    `userId` is Static Web Apps' own id (different per app, new if a person is removed and re-added), so it is never our key.
  - **Claim shape seen live** (the log of the roles function names claims, never values): the object id as `http://schemas.microsoft.com/identity/claims/objectidentifier`, the email as `http://schemas.xmlsoap.org/ws/2005/05/identity/claims/emailaddress`, `name`, `preferred_username`, and the app roles as short `roles` claims, one per role.
    - **One roles call per sign-in is the healthy signature**; many in a row is a sign-in loop (the cause and the remedy are in [site plumbing §3](../site/site-plumbing.md)).
  - **No email binding:** the roles function's body can't be verified on our side, so no email in it ever decides anything; only the app roles Entra issued for that sign-in count.
  - **Route rules are fixed at sign-in:** `/admin*` (Owner) and `/account*` keep the roles from sign-in until sign-out, so pages behind them hold no private data.
  - **If the roles function breaks,** sign-in still works but nobody has roles, in the route rules or the API.
  - **Linked backend:** linking `svnasha-fn` adds the identity provider *Azure Static Web Apps (Linked)*, so direct calls are refused; see the [deploy runbook](../../guides/deploy.md#4-routine-infrastructure-deploy), step 3.
  - **Client secret:** `svnasha-web` has one 180-day secret (ends 2027-06-05; reminder 2027-05-06) in the `svnasha-swa` application setting `ENTRA_CLIENT_SECRET`.
    A Key Vault reference (`@Microsoft.KeyVault(VaultName=svnasha-kv;SecretName=entra-client-secret)`) also works (Standard plan, the site's system identity, production only) and would let Key Vault's near-expiry event warn through `svnasha-alerts`; not done.
  - **MFA limits:** in an external tenant the email code can't also be the second factor, and Conditional Access targets apps, not groups, so a role can't select a policy.
  - **Later options:** Microsoft personal accounts can be added to the user flow without changing our code.
    Email codes only means whoever controls an Owner's mailbox controls the Owner role; server-side role checks and Entra's audit log are the protection.

### Identity key and the portal

- **Identity key:** `login.nameClaimType: "http://schemas.microsoft.com/identity/claims/objectidentifier"` (App Service authentication maps `oid` to this long name, so the short name isn't found; confirmed by the live sign-in, which also showed the app roles arrive as short `roles` claims, one per role) makes `userDetails` the External ID object id.
  - **Object ids are the only key** (`Libs/NashaLib/Common/Domain/IdentityKey.cs`): an email-shaped identity is anonymous.
  - `/account` shows a person's **account id** (from `/api/me`), which the Owner can look up in the admin center.
  - Per-user answers (`/api/me`, `/api/GetRoles`, and everything under `/api/*` through `staticwebapp.config.json`) send `Cache-Control: no-store`.
- **The website is the management portal:** the Owner manages alarm recipients and, later, boat commands there, each change written to the audit log (the immutable `audit` blob container).
