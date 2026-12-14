# Runbook: managing the people of the website (`NashaApp users`)

> Status: **DRAFT** (2026-12-14: §8 rebuilding the sign-in tenant; earlier: 2026-12-09, emails unmasked by [decision #64](../decisions/README.md), Guest and Lookout by [decision #61](../decisions/README.md), where a Guest lands by [decision #65](../decisions/README.md); invite detached by [decision #59](../decisions/README.md)). Code: `Libs/NashaLib/People/Commands/Users*.cs` (the verbs) and `Libs/NashaLib/People/` (Graph client, rules, invitation email). Why it is built this way: [decision #55](../decisions/README.md) and #59. Sign-up and the invitation email have run live; `create` does not work (§4).

`NashaApp users <verb>` adds, lists, re-roles and removes the people of the website in the Microsoft Entra External ID tenant `svnasha`.
Roles are the Entra app roles on `svnasha-web` ([architecture §4](../architecture/architecture.md#4-security-model), decision #35).
The verbs use **your own** Azure CLI sign-in; there is no app secret and no key.

## 1. Why sign-up has to be opened to add someone

A person created in the admin center or through Graph is an **email-with-password** account and keeps asking for a password.
A person who **signs up with an email and a code** becomes a *code account*, which is what we want (found when the first account was made, 2026-12-08).
Code accounts are made only by the sign-up page, which exists only while sign-up is **on** in the user flow `svnasha-signin`.
So an invitation is:

1. Open sign-up briefly.
2. The person signs up.
3. The Owner gives them a role.
4. Close sign-up.

`users invite` opens it and emails the person and **returns at once**; `users finish` gives the role and closes it (§3).
**Live finding (2026-12-09):** an account made by `users create` is *not found* by the sign-in flow ("We couldn't find an account with this email address"), so the window really is the only way.
While it is open a stranger could create an account, but cannot get in: `svnasha-web` requires an assignment.

## 2. One-time setup

### 2.1 The two Azure CLI logins

Two logins are used and they never share a profile folder:

| Used for | Login | Profile folder |
|---|---|---|
| Entra (Graph): people, roles, sign-up | the svnasha tenant, no subscriptions | `~/.azure-svnasha` (override: `--config-dir` or `NASHA_ENTRA_CONFIG_DIR`) |
| Sending the invitation email (Azure Communication Services) | your normal login, subscription `sub-free` | the default `~/.azure` |

`NashaApp` sets `AZURE_CONFIG_DIR` only while it fetches each token (a lock; the old value is put back), so you don't export it yourself.
If you have `AZURE_CONFIG_DIR` exported in your shell, the email's login ignores it and uses the default profile.

```bash
# Entra login, once (in the svnasha tenant's own profile folder)
AZURE_CONFIG_DIR=~/.azure-svnasha az login --allow-no-subscriptions --tenant <svnasha tenant id>

# Your normal login (for the email), if not already
az login
```

```powershell
$env:AZURE_CONFIG_DIR = "$HOME/.azure-svnasha"; az login --allow-no-subscriptions --tenant <svnasha tenant id>; Remove-Item Env:AZURE_CONFIG_DIR
az login
```

The Entra account needs the **Global Administrator** (or User Administrator plus Application Administrator) role in the svnasha tenant.
The tenant id is **never committed**: pass `--tenant <id>` or set `NASHA_ENTRA_TENANT_ID`.
NashaApp refuses to continue if the token's tenant is not the one named.

### 2.2 Settings (environment variables, nothing committed)

| Variable | Meaning |
|---|---|
| `NASHA_ENTRA_TENANT_ID` | the svnasha tenant id (or `--tenant`) |
| `NASHA_ENTRA_CONFIG_DIR` | the Entra profile folder, default `~/.azure-svnasha` (or `--config-dir`) |
| `NASHA_ACS_ENDPOINT` | the Communication Services endpoint, only for sending the invitation |
| `NASHA_EMAIL_SENDER` | the sender address, `donotreply@sailingnasha.com` (the `senderAddress` output of `Infra/modules/email.bicep`) |

Look the endpoint up read-only: `az communication show -n svnasha-acs -g svnasha-rg --subscription sub-free --query hostName -o tsv`, then put `https://` in front.

### 2.3 The email sender role (one time, needs Navin's approval)

The email is sent with your Entra token, not a key, so your user needs a data-plane role on `svnasha-acs`.
`Infra/modules/email.bicep` already defines the narrow custom role **`SV Nasha email sender (svnasha-rg)`** (Microsoft's documented minimum for sending with Entra: `Microsoft.Communication/CommunicationServices/Read`, `.../Write` and `Microsoft.Communication/EmailServices/write`; the built-in *Communication and Email Service Owner* also works but is broader).
It is assigned to `svnasha-fn`; to assign it to yourself, **review, then run once**:

```bash
az role assignment create --assignee-object-id "$NASHA_OWNER_OBJECT_ID" --assignee-principal-type User \
  --role "SV Nasha email sender (svnasha-rg)" \
  --scope "$(az communication show -n svnasha-acs -g svnasha-rg --subscription sub-free --query id -o tsv)" --subscription sub-free
```

```powershell
az role assignment create --assignee-object-id $env:NASHA_OWNER_OBJECT_ID --assignee-principal-type User `
  --role "SV Nasha email sender (svnasha-rg)" `
  --scope (az communication show -n svnasha-acs -g svnasha-rg --subscription sub-free --query id -o tsv) --subscription sub-free
```

Role assignments can take a few minutes to take effect.
Without it the send fails with a 401 or 403 and the invitation falls back to sharing the link by hand (§3, `invite`).
Nothing creates this assignment for you.

## 3. The verbs

Every writing verb is a **dry run unless you add `--apply`**.
The rules for all verbs:

- These verbs have no `--env`: they always act on the real tenant, and naming `--env` is an error.
- Before anything is written the tenant's name and **your own name and address, in full** (it is your own sign-in on your own terminal) are shown, and for `remove` you type the exact email; the other verbs change on `--apply` alone (decision #123).
- Every email the verbs print is shown **in full** (`shannon.sample@outlook.com`), as is every display name: it is your own terminal ([decision #64](../decisions/README.md)).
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
| `users open-window [--apply]` | Turns sign-up ON in `svnasha-signin`, reads it back and reports what the tenant now says. |
| `users close-window [--apply]` | Turns sign-up OFF, reads it back. Never asks. |
| `users invite --email a@b.co --role crew [--window-minutes 30] [--no-email] [--wait] [--apply]` | Opens sign-up, emails the link, returns. Below. |
| `users finish --email a@b.co --role crew [--keep-open] [--apply]` | Gives the role and closes sign-up. Below. |
| `users assign --email a@b.co --role editor [--apply]` | Adds a role, keeping the others. |
| `users unassign --email a@b.co --role crew [--apply]` | Removes one role. |
| `users set-role --email a@b.co --role crew [--apply]` | Replaces all of a person's roles with one. |
| `users remove --email a@b.co [--no-purge] [--no-retire] [--apply]` | Deletes the person, then marks them former in the logbook (see §5). |
| `users create ... --experimental` | **Experimental**, §4. |

Notes on `users status`:

- It gives a loud warning if sign-up is ON, naming `users finish` and `users close-window --apply`.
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

### Inviting someone

```bash
dotnet run --project Apps/NashaApp -- users invite --email pat@example.org --role crew            # dry run: the plan and the email text
dotnet run --project Apps/NashaApp -- users invite --email pat@example.org --role crew --apply    # does it
```

```powershell
dotnet run --project Apps/NashaApp -- users invite --email pat@example.org --role crew
dotnet run --project Apps/NashaApp -- users invite --email pat@example.org --role crew --apply
```

With `--apply` it:

1. Checks the email settings (§2.2) and that the person has no account yet.
   If a setting is missing it stops **before** opening anything.
   `--no-email` skips this and the send.
2. Opens sign-up on `svnasha-signin` and reads it back.
   The window is `--window-minutes` long (default 30, 1 to 60); that only sets the deadline in the email and the time printed for you.
3. Sends **one** email from `donotreply@sailingnasha.com` with the sign-up link `https://www.sailingnasha.com/.auth/login/entra?post_login_redirect_uri=/account/%3Ffrom%3Dsignin` (the account page with an arrival marker, so a no-role sign-up lands on the home page, decision #65), the steps, and an honest deadline in the boat's time.
   If it can't be sent it says so loudly, **keeps the window open** and prints the link to share yourself.
   `--no-email` prints the link instead.
4. **Returns.** It prints the time sign-up should be closed by (boat time) and the command to run once they have signed up.
   **Sign-up stays ON until you run `users finish` or `users close-window --apply`; nothing closes it for you** (decision #59).
   Check with `users status`.

The person signs up with that email and the emailed code, then sees AADSTS50105 ("no access yet"): expected.
Then:

```bash
dotnet run --project Apps/NashaApp -- users finish --email pat@example.org --role crew            # dry run
dotnet run --project Apps/NashaApp -- users finish --email pat@example.org --role crew --apply
```

```powershell
dotnet run --project Apps/NashaApp -- users finish --email pat@example.org --role crew
dotnet run --project Apps/NashaApp -- users finish --email pat@example.org --role crew --apply
```

`users finish` finds the person by email.
In detail:

- If they exist it gives the role (if they already hold it, it says so and gives nothing), **closes sign-up and reads it back**, and tells you to ask them to sign in again at `https://www.sailingnasha.com/account/`.
- `--keep-open` gives the role but leaves sign-up ON, for inviting several people in a row.
- If they have **not signed up yet** it changes nothing, says "not signed up yet", and lists the two choices: run `finish` again later, or `users close-window --apply` to give up.
- Its last output line is always the sign-up state (ON or OFF).
- If a close can't be confirmed it says **SIGN-UP MAY STILL BE ON**; run `NashaApp users close-window --apply` and check with `users status`.
- If giving the role fails, sign-up is left as it was and the last line says so.

**`invite --wait`** keeps the earlier behaviour: it stays in the terminal polling every 10 seconds, gives the role when the person appears, then closes sign-up.
It closes the window whatever happens: success, timeout (`--window-minutes`), an error, or Ctrl+C (the close uses its own 60-second limit; NashaApp waits up to 90 seconds after Ctrl+C for it).

The email, with placeholders (plain text; an HTML twin has the same words, no images, no tracking, no scripts):

```
Subject: You're invited to SV Nasha

Hello,

<inviter's name> has invited you to SV Nasha, the boat's website and logbook, as <role in words>.

Sign-up link:
https://www.sailingnasha.com/.auth/login/entra?post_login_redirect_uri=/account/%3Ffrom%3Dsignin

This link works until about HH:mm boat time (America/New_York, UTC-05:00). After that, ask Navin to invite you again.

What to do:
1. Open the link above.
2. Choose to sign up, and use THIS email address (the one this message was sent to).
3. Enter the code that is emailed to you.
4. You will then see a message that you have no access yet. That is expected.
5. Wait for the confirmation from Navin, then sign in again.

If you weren't expecting this, you can ignore it.

SV Nasha
```

**If the mail doesn't arrive:**

- Ask them to check spam.
- Run `users status` to see the window is still open.
- Or invite with `--no-email` and send the printed link yourself.

The email's display name comes from the sender in Communication Services, not from NashaApp.

### Roles: Lookout and Guest (decision #61)

The assignable roles are `owner`, `editor`, `crew` and `lookout` (the person ashore keeping an eye out for the boat; it was called `shorecontact`, and that name now gives a "renamed to lookout" error).
**`guest` is not a role you give**: it is what a person with no role is, with exactly the public's rights.

`assign`, `set-role`, `invite`, `finish` and `create` refuse it.
`list` shows them as `guest` in the Roles column.
They are still recorded in the people list when they sign in (decision #43).

**The order (Navin does these; the two scripts change Entra):**

1. **Deploy the code first** (the roles function that answers `guest`, the site, `NashaApp`).
   Until it is live, turning "assignment required" off would let a role-less person sign in with no Guest handling.
2. `pwsh Infra/entra/Set-AssignmentRequired.ps1` (dry run: prints "assignment required, before: True, wanted: False"), then again with `-Apply` and type `yes`.
   It reads the setting back ("after: False").
   The profile is `~/.azure-svnasha` and the tenant comes from the public OpenID Connect metadata; nothing is committed or printed that is secret.
   From then on someone who signs up without a role is no longer stopped by Entra's AADSTS50105 page.
   - They land on the **home page** (decision #65).
   - The account page is still one click away in the menu, where it reads "Thanks for signing up. You don't have access yet; Navin will give you a role. You can sign out below."
   - Give them a role with `users assign` (or `users finish`) and they get it at their next sign-in.
   - `-Required` turns the setting back on.
3. `pwsh Infra/entra/Rename-ShoreContactRole.ps1` (dry run, then `-Apply`) renames the app role's value to `lookout` and its display name to `Lookout` through `az ad app update --app-roles`, keeping its id and every other field; it refuses if anyone holds the role (nobody does today).
   Run it after the code is deployed, since the old code doesn't know `lookout`.
   Its description still says "shore"; it prints that so you can fix the wording in the admin center if you like.

Neither script is run by the build; both are dry runs unless you pass `-Apply`.

## 4. `users create` (experimental)

`users create --email a@b.co --display-name "Pat" --role crew --experimental [--apply]` tries to make a person **without** opening sign-up.
It mimics the shape read from a real code account: user type Member, enabled, **no password profile**, identities `federated/mail` (the email) and `userPrincipalName` (the tenant's default domain).
It then gives the role.

**What was learned (2026-12-09):** in this tenant a real code account's `userPrincipalName` is an **opaque random GUID** at the default domain (`<guid>@svnasha.onmicrosoft.com`), not derived from the email.
So the sign-in name is a **fresh random GUID** (never the template's); the older email-derived shapes (`{email}`, `{local}_{domain}`, `{local}`) are still understood.
Only a code account (federated issuer `mail`) is used as the template: a Microsoft-account admin (`name_outlook.com#EXT#@...`) never is.

The command prints the pattern source (its full email) and the **shape** of the sign-in name it would create (letters shown as `a`, digits as `9`), never the name itself.
If no code account exists it says so; if one exists with a shape it can't copy it shows that shape only.
A dry run (no `--apply`) writes nothing.

**Live result (2026-12-09): it does not work.** An account made this way is not found by the sign-in flow ("We couldn't find an account with this email address"), so use `users invite` and `users finish`.
If you try it again: it is **unproven and may produce a password account**.

- **To test:** run with `--apply` for a spare address you can read, then in a private browser window, with sign-up OFF, open `https://www.sailingnasha.com/account/` and sign in with that email.
- **Pass:** it emails a code.
- **Fail:** a password prompt or "account doesn't exist".
- **Clean up** either way with `NashaApp users remove --email <that address> --apply`; after a failure, use `users invite`.

If it passes, record that in the decision log.

## 5. Removing people

`users remove --email a@b.co --apply` shows the person (name, full email, sign-in kind, roles), asks you to **type their exact email**, removes their role assignments, deletes the user, and purges it from Entra's deleted items (`--no-purge` leaves it there, where it stays 30 days).
It refuses the **last Owner** and **the account you are signed in with**.

**Remove also retires (decision #66).** The person's name stays on their tasks, projects and notes, and they are marked former (kept out of the assignee picker, shown as "(former)", decision #63).
In one run, `users remove` looks up their object id and email first, deletes the Entra account, and **only once that has worked** runs the same code as `logbook retire-person` against **production**.
That step shows the usual `This acts on PRODUCTION data. Type 'prod'` prompt and checks your Azure sign-in against `NASHA_OWNER_OBJECT_ID`, exactly like `--env prod`; set that variable first.
`users remove` itself still has no `--env`.

- **Guests are skipped:** only people holding an app role (owner, editor, crew or lookout, read before the delete) can make entries or be assigned work.
  For a Guest (no role) it prints `Guest: nothing to retire.`, with no `prod` prompt and no logbook access.
- **Dry run (no `--apply`):** after the "Would remove" line it asks for the `prod` confirmation and previews what would be retired (the reference counts), then writes nothing.
- **No person record** (they never signed in to the site): it says so plainly and succeeds; there is nothing to retire.
- **`--no-retire`:** removes from Entra only, never touches the logbook, and prints the `retire-person` command to run later.
- **If retiring fails or you decline the `prod` prompt:** the Entra account **is already deleted**.
  The run prints `WARNING: The Entra account IS deleted but <email> is NOT retired ...` with the exact command, and exits with an error.
  Run it:

```
NashaApp logbook retire-person --person a@b.co --env prod --apply
NashaApp logbook people --env prod                                   # who is current or former, and what points at them
```

If the old account was the **same person** (two sign-ins, for example a code account and a Google one), do not retire them: run `NashaApp logbook reassign-person --from <old> --to <keeper> --merge --apply --env prod` to move everything and remove the old record, after signing out of the old account in every browser ([decision #76](../decisions/README.md); [import guide](../guides/import-projects.md#merging-two-sign-ins-of-one-person---merge-decision-76)).

Add `--erase` only if the person asks for their data to be removed: the name becomes "Former crew member" and the stored email is deleted, for good (ids, assignments and authorship stay).
It asks you to type `erase` and the first 8 characters of their id.
Details: [import guide](../guides/import-projects.md#retiring-a-person-logbook-retire-person-and-logbook-people).
If they sign in again, they are current again.

## 6. Safety rules

- Dry run first; `--apply` is the only thing that writes (and counts as writing for the production guard).
- Output shows people's full emails and display names (your own terminal, decision #64), never full object ids or sign-in names (shapes only); tokens are never printed.
  Emails still never appear in an API response, an audit entry or the invitation email's body.
- `--show-email` is still accepted and does nothing (full is the default), so old scripts keep working.
- The tenant is checked against the token's tenant id before any call; a mismatch refuses.
- Graph calls retry on 429 and 503 (up to 4 tries, honouring `Retry-After`).
- The Owner role is never lost by accident (last-Owner guard), and sign-up is never left open silently: `invite` says it is ON and what to run, `finish` ends with its state, and `status` warns while it is ON.
- Sign-up is the only thing that makes code accounts; do not create people in the admin center or by script.

## 7. Troubleshooting

| Message | Meaning |
|---|---|
| "profile folder ... does not exist" | log in as in §2.1, or give `--config-dir` |
| "different tenant than the one asked for" | the Entra profile is signed in to another tenant: log in again with `--tenant` |
| "Microsoft Graph answered 403" | the signed-in account lacks an admin role in the svnasha tenant |
| "Azure Communication Services refused the email (HTTP 401/403)" | the sender role (§2.3) isn't assigned yet or hasn't taken effect |
| "has not signed up yet" (from `finish`) | they have not completed sign-up; run `finish` again later, or `close-window --apply` to give up |
| "Could not confirm that sign-up is closed" | run `users close-window --apply`, then `users status` |

## 8. Rebuilding the sign-in tenant

How the Entra External ID tenant `svnasha` was set up (2026-12-08), for rebuilding it or checking it. Why it is shaped this way: [architecture §4](../architecture/architecture.md#4-security-model), decisions #34 and #35.
The role `lookout` was first created as `shorecontact` with the id below and renamed by `Infra/entra/Rename-ShoreContactRole.ps1` (decision #61), so a rebuild creates `lookout` directly.
Run by the main session after Navin approves each change; nothing here is in Bicep (the Graph Bicep extension can't create client secrets and has no `what-if`, so we use `az rest`).
`*.ciamlogin.com` is not on the Claude Code allowlist, but the sign-in happens in Navin's browser, so that doesn't matter.

**What exists** (created or changed):

| # | Where | What |
|---|---|---|
| 1 | `svnasha` tenant | app registration **`svnasha-web`** with four app roles (`owner`, `editor`, `crew`, `lookout`, users only): web redirect `https://www.sailingnasha.com/.auth/login/entra/callback`, logout `.../.auth/logout/entra/callback`, ID tokens on, Graph `openid profile email` with admin consent, optional ID-token claim `email`; its service principal (**Assignment required** was on until decision #61) |
| 2 | `svnasha` tenant | one **client secret** on `svnasha-web`, 180 days (ends 2027-06-05) |
| 3 | `svnasha` tenant | user flow **`svnasha-signin`**: email one-time code, **sign-up turned off**, collects email and display name; `svnasha-web` linked to it |
| 4 | `svnasha-swa` | application settings **`ENTRA_CLIENT_ID`** and **`ENTRA_CLIENT_SECRET`** |
| 5 | Navin's calendar | reminder on 2027-05-06 to rotate the secret |
| 6 | `svnasha` tenant | Navin's account, made through a sign-up window (§1), assigned **Owner** on `svnasha-web` |

**Commands:**

1. **Sign in to the external tenant in a separate CLI profile**, so its session never mixes with `sub-free`.
   Graph calls need Application Administrator and External ID User Flow Administrator (or Global Administrator).
   If the Azure CLI's token lacks a Graph scope (403 on the user flow), do that step in the Entra admin center; the portal path is given.
   ```sh
   export AZURE_CONFIG_DIR="$HOME/.azure-svnasha"
   az login --tenant e467d860-84b4-4c5f-8319-1ca3e6f20db2 --allow-no-subscriptions
   ```
2. **App registration** `svnasha-web` with its app roles (row 1). The three scope ids are Graph's public `openid`, `profile` and `email` permissions. The app role ids are fixed here so the doc and the tenant agree; they aren't secrets.
   ```sh
   app=$(az rest --method POST --url https://graph.microsoft.com/v1.0/applications --body '{
     "displayName": "svnasha-web", "signInAudience": "AzureADMyOrg",
     "web": { "redirectUris": ["https://www.sailingnasha.com/.auth/login/entra/callback"],
              "logoutUrl": "https://www.sailingnasha.com/.auth/logout/entra/callback",
              "implicitGrantSettings": { "enableIdTokenIssuance": true } },
     "appRoles": [
       { "id": "a346b43d-0c57-41db-9ee0-91efa8323c5b", "value": "owner", "displayName": "Owner", "description": "Manages users, roles and boat devices (A4).", "allowedMemberTypes": ["User"], "isEnabled": true },
       { "id": "3cfa324c-4237-441c-9f7c-1235702d4788", "value": "editor", "displayName": "Editor", "description": "Creates and edits content and sends boat commands (A3).", "allowedMemberTypes": ["User"], "isEnabled": true },
       { "id": "06dd8bfa-84e1-4cfc-b80c-3904a3848c0c", "value": "crew", "displayName": "Crew", "description": "Sees the exact live location and Crew content (A2).", "allowedMemberTypes": ["User"], "isEnabled": true },
       { "id": "48f9434a-adb7-402c-933d-0ff7e3d2d33c", "value": "lookout", "displayName": "Lookout", "description": "Sees the emergency page, float plans and the position during passages (A8).", "allowedMemberTypes": ["User"], "isEnabled": true } ],
     "requiredResourceAccess": [{ "resourceAppId": "00000003-0000-0000-c000-000000000000", "resourceAccess": [
         { "id": "37f7f235-527c-4136-accd-4a02d197296e", "type": "Scope" },
         { "id": "14dad69e-099b-42c9-810b-d002981feec1", "type": "Scope" },
         { "id": "64a6cdd6-aab1-4aaf-94b8-3cc8405e90d0", "type": "Scope" } ] }],
     "optionalClaims": { "idToken": [{ "name": "email", "essential": false }] } }')
   appObjectId=$(jq -r .id <<<"$app"); appId=$(jq -r .appId <<<"$app")
   # Assignment required: only people assigned a role can sign in (A2).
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
   - Set the app setting to `@Microsoft.KeyVault(VaultName=svnasha-kv;SecretName=entra-client-secret)`, so Key Vault's near-expiry event can warn through `svnasha-alerts` (T9-style).

   That is an Azure change for a later what-if.
4. **User flow** `svnasha-signin`, sign-up off, and the app link (row 3).
5. **The first Owner:** do not use *Users › New user* (§1). Turn sign-up on in `svnasha-signin`, sign up at `/account/` with the email and the code, turn sign-up off, then *Enterprise apps › svnasha-web › Users and groups › Add user/group*: the person, role **Owner**.
6. **Push the code.** CI publishes the site (auth, routes and `rolesSource` in `staticwebapp.config.json`) and the API (`/api/GetRoles`, `/api/me`).
7. **Sign in** at `https://www.sailingnasha.com/account/`; it should show Owner in both rows. Then `scripts/check.sh live` must pass ([deploy runbook](deploy.md#4-routine-infrastructure-deploy)).

Admin-created users signing in with an email code is documented for external users but was never tried here; if it fails, switch sign-up on for one sign-in (the PATCH in step 4), then off again.
A Global Administrator skips any assignment check, so test with a separate account, never with an admin one.
