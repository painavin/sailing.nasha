# Runbook: deploying and publishing SV Nasha

> Last updated: 2027-01-02 (§5.6 restoring the whole archive incl. the audit part). Earlier: 2027-01-01 (the Tests/Scripts helpers are grouped into four scripts with an action argument). Earlier: 2027-01-01 (the GitHub repository is renamed `svnasha`; earlier: 2026-12-31 (budget start date fixed) (§4.4 the audit search container and the first reindex; the Entra domain value is the svnasha tenant's, for sailingnasha.com; earlier: the email move is finished, so a deploy has no stages; §3 the alert email rule; the second domain's parameters are named `primary...`; the connector client id is recorded in §3; earlier: 2026-12-30 (Bicep sets the alarm email settings, so a deploy no longer wipes them; earlier: svnasha.com first; the code's own address is `www.svnasha.com`; the site's address is `www.svnasha.com`; the connector client id is printed by its script; earlier: 2026-12-29 (the connector settings in §3); earlier: 2026-12-25 (§3 the Owner's Reader role for the export; §5.6 the verbs are `export settings` and `import settings`; earlier: 2026-12-21 (§4 the deploy script `scripts/deploy-infra.ps1`; earlier: 2026-12-20 (the .nasha-data paths follow its folder layout; earlier 2026-12-19: linked-auth note; earlier: 2026-12-10; §4.2 the basemap container, role, egress alert and upload; 2026-12-09: §4 storage settings come before the API that needs them, §4.1 the media container and CORS, locking the audit log, and the outside health check, deferred).)
> How to operate the Azure infrastructure: routine Bicep deploys, rebuilding from nothing, rolling back and recovering.
> Day-to-day publishing of the site and the API (CI's `publish-site`, `publish-fn` and `verify-live`, `scripts/publish.sh`, the sandbox domains) is in [dev-setup §5a](dev-setup.md#5a-publishing-the-site-and-the-api) and isn't repeated here.
> Names come and [tech-stack §6](../architecture/tech-stack.md#6-azure-layout); CI/CD from [tech-stack §7](../architecture/tech-stack.md#7-cicd-and-code-quality).

## 1. Ground rules

- **Navin approves every infrastructure change.** Run `what-if`, show Navin the output, and run `create` only after he says yes ([CLAUDE.md](../../.claude/CLAUDE.md)).
  Nothing changes Azure except this Bicep, unless Navin explicitly asks; the Azure MCP server is read-only.
- **Deploys run as Navin** (`az login` with his own account).
  CI never deploys Bicep: its identity `svnasha-id-github` can only publish to `svnasha-swa` and `svnasha-fn` (§6).
- **There is only production**.
  `environment` stays `prod`; any other value would create a suffixed copy (`svnasha-fn-test` and so on), which isn't set up yet.
- **Deployments are incremental.** Taking a resource out of the Bicep, or turning its switch off, never deletes it.
  Deleting something is a separate, explicit step that Navin asks for.
- Read-only `az ... show` and `az ... list` are always fine.

## 2. Where everything is

| What | Where |
|---|---|
| Every SV Nasha resource | Subscription `sub-free`, resource group `svnasha-rg`, East US 2 |
| The `svnasha.com` and `sailingnasha.com` DNS zones | Subscription `sub-paid`, resource group `rg-sub-paid` |
| Entry point | [`Infra/main.bicep`](../../Infra/main.bicep) (subscription scope; it creates `svnasha-rg` itself) |
| Production parameters | [`Infra/main.prod.bicepparam`](../../Infra/main.prod.bicepparam) |
| Modules | [`Infra/modules/`](../../Infra/modules/), one per resource or record set |
| Deployment names (subscription scope) | `svnasha-site` (the normal deploy), `svnasha-site-apex-register` (the one-time apex stage, §5.4) |

> **The site's address is `www.svnasha.com`**, and the code's own address (the site's canonical URL, `SiteOptions.DefaultPublicUrl`, the sign-up and account links, the CI and publish checks) is that host. `sailingnasha.com` is a second name that serves the same site, so its DNS, CORS origins and sign-in redirects stay.

```bash
az resource list -g svnasha-rg --subscription sub-free --query "[].{name:name,type:type}" -o table
az deployment sub list --subscription sub-free --query "[].{name:name,state:properties.provisioningState,time:properties.timestamp}" -o table
```

## 3. Inputs that never go in git

The bicepparam file reads these from the shell.
None of them is committed.

| Variable | Feeds | If it's missing |
|---|---|---|
| `NASHA_DNS_SUBSCRIPTION_ID` | `dnsSubscriptionId` (the `sub-paid` ID, for the DNS modules) | The deployment fails. Required. |
| `NASHA_ALERT_EMAIL` | `alertEmail` (`@secure`; personal data): the Azure alert receiver of the action group `svnasha-alerts`, so a real mailbox. `scripts/deploy-infra.ps1` refuses an address on `svnasha.com` or `sailingnasha.com` (or a subdomain), which have no mailbox, whether typed or exported | `svnasha-alerts` and `svnasha-budget` are skipped, and so is the health alert `svnasha-webtest-alert` if the deferred health check is ever switched on (§4). They aren't deleted (incremental), so an existing action group and budget stay as they are. |
| `NASHA_OWNER_OBJECT_ID` | `ownerPrincipalId` (the Owner's Entra object id; the same variable the CLI's production guard reads) | No Owner data roles are created (this includes Storage Blob Data Contributor on the `basemap` container, §4.2). Nothing is deleted (incremental), so assignments that already exist stay. With it set: see the notes on `NASHA_OWNER_OBJECT_ID` below the table. |
| `NASHA_DMARC_RUA` | `dmarcReportAddress` | The DMARC record is written without `rua`. **If one was set before, omitting it removes `rua`**, because the `_dmarc` record is rewritten on every deploy. |
| `NASHA_MCP_TENANT_ID`, `NASHA_MCP_AUDIENCE`, `NASHA_MCP_PUBLIC_BASE_URL`, `NASHA_MCP_INSTANCE`, `NASHA_MCP_AUTHORIZATION_INSTANCE`, `NASHA_MCP_ALLOWED_CLIENTS` | `mcpTenantId` (the svnasha tenant, `e467d860-84b4-4c5f-8319-1ca3e6f20db2`), `mcpAudience` (the `svnasha-web` client id, `ff6af954-3f5e-4a87-939c-fe91801f7de0`), `mcpPublicBaseUrl` (`https://www.svnasha.com`), `mcpInstance` (`https://e467d860-84b4-4c5f-8319-1ca3e6f20db2.ciamlogin.com/`: the issuer and signing keys), `mcpAuthorizationInstance` (`https://svnasha.ciamlogin.com/`: where clients sign in), `mcpAllowedClients` (comma separated client ids; the connector client `svnasha-mcp-client` is `082ed412-08a6-4a4d-a320-31bd376a08be`, also printed by `Tests/Scripts/entra.ps1 create-connector-client`; empty allows any); [AI assistant connector](../architecture/common/mcp-connector.md#3-configuration) | The `Nasha__Mcp__*` settings are not written, and **if set before, omitting them clears them**: every connector call is refused. `what-if` does not show app settings. |
| `NASHA_ENTRA_DOMAIN_TXT` | `entraDomainTxt`: the `MS=ms...` value the `svnasha` tenant gave to verify `sailingnasha.com`, written into the apex TXT of the `sailingnasha.com` zone (checked 2026-12-31 with `Tests/Scripts/entra.ps1 list-domains`: `sailingnasha.com` and `svnasha.com` are both verified in the `svnasha` tenant) (the connector's domain is described in [mcp-connector](../architecture/common/mcp-connector.md#4-sign-in-tokens-scopes-and-roles)). The value for `svnasha.com` goes in `primaryApexOtherTxtValues` instead ([5.4a](#54a-the-sites-domain-svnashacom)) | No record is added. **Keep it exported on every deploy**: the apex TXT is one record set, so omitting it removes the record and un-verifies the domain. |

With `NASHA_OWNER_OBJECT_ID` set:

- Bicep grants Cosmos DB Built-in Data Contributor on the `nasha` database (`/dbs/nasha`, not the account).
- Bicep also grants Storage Blob Data Contributor on the `audit` container (not the account), `principalType` User, so the `NashaApp logbook` verbs work with `--env prod`.
- Bicep also grants the Owner Storage Blob Data Reader on the storage account (`ownerExportReaderRole` in `Infra/modules/storage.bicep`), so `NashaApp export --env prod` can read `media`, `raw` and `site` and list the containers. Run the `what-if` and confirm before deploying ([export design section 13](../architecture/export/export-and-backups.md#13-azure-changes-to-confirm)).
- Bicep also grants the Owner Storage Blob Data Contributor on the `media` and `raw` containers (`ownerMediaRole`, `ownerRawRole`), so `NashaApp import --env prod --apply` can restore files; the import reads the Owner's permissions on those containers (ARM, no test blob) before it writes any document.
- This closes the gap where both were made by hand.
- The id differs per tenant.

```bash
export NASHA_DNS_SUBSCRIPTION_ID=$(az account show --subscription sub-paid --query id -o tsv)
read -rs NASHA_ALERT_EMAIL && export NASHA_ALERT_EMAIL     # typed, so it isn't in shell history
export NASHA_OWNER_OBJECT_ID=$(az ad signed-in-user show --query id -o tsv)   # the Owner's id in the tenant you are deploying to
```

### 3.1 Owner data roles: current subscription only

The two hand-made assignments (Cosmos at `/`, Blob on the account, each with its own GUID name) coexist with the Bicep ones, which have narrower scopes (`/dbs/nasha`, the `audit` container) and different names. Azure rejects a duplicate only for the same role, principal and scope, so there is no clash.

**Removing the broad ones is optional and Navin's call**; the import works either way. If you do, find the ids first (nothing here holds a real id):

```bash
OWNER=$(az ad signed-in-user show --query id -o tsv)
az cosmosdb sql role assignment list -a svnasha-cosmos -g svnasha-rg --subscription sub-free --query "[?principalId=='$OWNER' && scope=='/'].id" -o tsv
az cosmosdb sql role assignment delete -a svnasha-cosmos -g svnasha-rg --subscription sub-free --role-assignment-id <guid-from-the-list>
az role assignment list --assignee "$OWNER" --subscription sub-free --scope "$(az storage account show -n svnashastorage -g svnasha-rg --subscription sub-free --query id -o tsv)" --role "Storage Blob Data Contributor" --query "[].id" -o tsv
az role assignment delete --ids <id-from-the-list>   # only the account-scope one, never the audit-container one
```

```powershell
$owner = az ad signed-in-user show --query id -o tsv
az cosmosdb sql role assignment list -a svnasha-cosmos -g svnasha-rg --subscription sub-free --query "[?principalId=='$owner' && scope=='/'].id" -o tsv
az cosmosdb sql role assignment delete -a svnasha-cosmos -g svnasha-rg --subscription sub-free --role-assignment-id <guid-from-the-list>
$acct = az storage account show -n svnashastorage -g svnasha-rg --subscription sub-free --query id -o tsv
az role assignment list --assignee $owner --subscription sub-free --scope $acct --role "Storage Blob Data Contributor" --query "[].id" -o tsv
az role assignment delete --ids <id-from-the-list>   # only the account-scope one, never the audit-container one
```

The first deploy with the variable set should show exactly 2 Creates (the Cosmos `sqlRoleAssignments` and the `audit` container's `roleAssignments`) and no other change.

## 4. Routine infrastructure deploy

Every switch in `main.bicep` defaults to the state that's deployed now, so a plain deploy of an unchanged `main` should show **no real changes**.

In PowerShell, from the project root (it sets the §3 variables for that window, runs the `what-if` and saves it in `.nasha-data/tmp/whatif.txt`; Navin reads it and approves):

```powershell
az login                                     # Navin's account
scripts/deploy-infra.ps1                     # 1. preview only: changes nothing
scripts/deploy-infra.ps1 -Create             # 2. only after approval: asks for a typed "yes", then deploys
```

The same steps by hand (bash), for reference:

```bash
cd ~/projects/svnasha
az login
# §3: export the variables
az deployment sub what-if --subscription sub-free --location eastus2 --name svnasha-site \
  --template-file Infra/main.bicep --parameters Infra/main.prod.bicepparam
az deployment sub create --subscription sub-free --location eastus2 --name svnasha-site \
  --template-file Infra/main.bicep --parameters Infra/main.prod.bicepparam
```

After either, every time: production still refuses a forged identity (tests 7 and 8 of the sign-in, [people §5](../architecture/people/people.md#5-sign-in-and-how-roles-reach-the-api)).

```bash
scripts/check.sh live
```

**Infrastructure before code.** `svnasha-fn` refuses to start without the app settings that Bicep writes (`Nasha__Storage__CosmosEndpoint` and `Nasha__Storage__BlobEndpoint`, [storage §1](../architecture/common/storage.md#1-cosmos-db-svnasha-cosmos-database-nasha-1000-rus-shared-free-tier)), so when a change adds settings, deploy the Bicep first and publish the API after.
`what-if` doesn't show app settings; check them afterwards with `az functionapp config appsettings list -n svnasha-fn -g svnasha-rg --subscription sub-free --query "[].name" -o tsv` (names only).

**The outside health check** (`svnasha-webtest`, [architecture §9](../architecture/common/observability.md#6-the-outside-availability-test)) is **deferred: off by default, to be evaluated last.**
`deployAvailabilityTest` defaults to `false`, so a normal deploy creates no test and no alert.
The options are listed in §9:

- a standard test at 2 locations every 15 minutes, roughly $7 a month, price unverified;
- a free classic URL ping test, retired 30 Sep 2028;
- a scheduled GitHub Actions check; or
- nothing until server alarms are built.

Until one is chosen, nothing tells you if `svnasha-fn` stops after a deploy, and a stopped app can't alert about itself, so check `https://www.svnasha.com/api/health` by hand after every deploy (below).

**Step 3 is not optional.** `scripts/check.sh live` runs [`scripts/check-live-auth.sh`](../../scripts/check-live-auth.sh): a direct call to `svnasha-fn` with a forged `x-ms-client-principal` must get **401**, and the same header sent through `www` must not come back as Owner.

What keeps direct calls out is the *Azure Static Web Apps (Linked)* identity provider that linking added to the function app's authentication settings: the function app then accepts only proxied traffic.

Unlinking deliberately leaves that provider in place, and `az staticwebapp backends unlink --remove-backend-auth` removes it ([bring your own functions](https://learn.microsoft.com/azure/static-web-apps/functions-bring-your-own#unlink-an-azure-functions-app)); **never run the unlink with `--remove-backend-auth`.**

Microsoft doesn't document whether a Bicep redeploy of the `Microsoft.Web/sites` resource can reset it, so we don't declare `authsettingsV2` ourselves (it could fight the link) and check after every deploy instead. If the check fails, stop: re-link the backend (§5.2) and re-run it before anything else is deployed.

CI runs the same script after every API deploy.

**What-if noise** (reported as Modify or Create, but nothing actually changes):

| Shows up as | Why |
|---|---|
| `svnasha-swa`: `provider`, `repositoryUrl`, `stableInboundIP` removed | Read-only properties Azure fills in; the template doesn't set them. |
| A custom domain's `expiresOn` | The managed certificate's renewal date, set by Azure. |
| Role assignments with `principalId` unknown | The principal comes from another resource's output, which what-if can't resolve before deploying. The assignment's name is a stable `guid(...)`, so the deploy updates it in place. |
| `svnasha-cosmos/sqlDatabases/nasha`: `options.throughput` created (1000) | Azure doesn't return the database's shared throughput with the database; it's already 1000 (`az cosmosdb sql database throughput show -a svnasha-cosmos -g svnasha-rg --subscription sub-free -n nasha`). |
| `svnasha-alerts` or `svnasha-budget` as Create | Their condition and properties depend on the `@secure` `alertEmail`, which what-if doesn't evaluate like a normal value. Check they exist (`az monitor action-group show -n svnasha-alerts -g svnasha-rg --subscription sub-free`, `az consumption budget list --subscription sub-free`); the deploy updates them in place. |

Anything else, especially a **Delete**, a change to `apexValidationToken` or `primaryApexValidationToken`, `linkedDomains` or a DNS record, or a new resource, is real: stop and check with Navin.

**Locking the audit log** (Navin's call, one-way; [storage §2](../architecture/common/storage.md#2-blob-storage-svnashastorage-keys-disabled-entra-only)).
Azure then accepts only an *extend* of the policy, so a Bicep PUT of it fails.
From the lock on, every deploy must pass `--parameters auditPolicyLocked=true` (better: set it in `main.prod.bicepparam` in the same commit as the lock), and the period is changed only by extending it:

```bash
az storage container immutability-policy show --account-name svnashastorage -c audit -g svnasha-rg --subscription sub-free --query "{state:state,days:immutabilityPeriodSinceCreationInDays,etag:etag}"
az storage container immutability-policy lock --account-name svnashastorage -c audit -g svnasha-rg --subscription sub-free --if-match "<etag>"        # the lock itself
az storage container immutability-policy extend --account-name svnashastorage -c audit -g svnasha-rg --subscription sub-free --if-match "<etag>" --period <longer-days>
```

After the deploy:

```bash
curl -s https://www.svnasha.com/api/health            # through the site's /api proxy
az staticwebapp hostname list -n svnasha-swa -g svnasha-rg --subscription sub-free -o table   # both domains Ready
```

### 4.1 Photos and PDFs on notes: what to approve and deploy, in order

The media backend adds one container and one CORS rule to `svnashastorage`, and **no role and no setting**: `svnasha-fn` already holds Storage Blob Data Owner on the account, which includes the user-delegation key the upload and read links are signed with ([storage §2](../architecture/common/storage.md#2-blob-storage-svnashastorage-keys-disabled-entra-only)).
Navin approves each step; nothing else changes.

1. **Preview** (§4 step 1).
   The what-if must show exactly two changes, both under `svnashastorage`:
   - **Create** the container `media` (`publicAccess: None`).
   - **Modify** the blob service `default` with one CORS rule:
     - origins `https://www.svnasha.com`, `https://svnasha.com`, `https://www.sailingnasha.com` and `https://sailingnasha.com`;
     - methods PUT, GET, HEAD, OPTIONS;
     - the `x-ms-*`, `content-type`, `range` and conditional request headers.

   Anything else, especially a role assignment or a localhost origin, is not this change: stop.
   `allowLocalhostMediaCors` stays `false`.
2. **Deploy the infrastructure** (§4 step 2) **before** publishing the API, so the container exists when the first upload is asked for.
3. **Check it** (read-only):
   - `az storage container show -n media --account-name svnashastorage --auth-mode login --query "{name:name,access:properties.publicAccess}"` (access is null or none, never blob or container)
   - `az storage cors list --services b --account-name svnashastorage --auth-mode login`
4. **Publish the API** through the normal pipeline (§5.5 and CI).
   The new routes are under `/api/vessels/{vesselId}/projects/{projectId}/notes/{noteId}/attachments` ([architecture §8](../architecture/logbook/logbook.md)); they are Logbook-area routes behind the same Static Web Apps role rules as the notes, so no route rule changes.
5. **Not yet proven until the site has an upload page:** a real SAS upload from a browser (CORS, block upload, resume).
   - Until then the only proof is the offline tests and the Local flow ([dev-setup, photos and PDFs locally](dev-setup.md#photos-and-pdfs-locally)). The first browser upload in production is the real test; if it fails with a CORS error, compare `az storage cors list` with the rule above.
6. **Housekeeping, as needed:** `NashaApp logbook clean-pending --env prod` lists uploads that were asked for but never finished and are older than the stale age ([storage §2](../architecture/common/storage.md#2-blob-storage-svnashastorage-keys-disabled-entra-only)); add `--apply` to remove them.
   Nothing runs it on a timer.
   Files left with no note (a failed or interrupted delete) are removed by `logbook clean-orphans`: [photos and attachments, operations](../architecture/logbook/photos-and-attachments.md#6-operations).
7. **Left as it is:** the Event Grid topic `svnasha-evgt` on the storage account is no longer used for photos (the logbook photos no longer use a blob trigger); it costs nothing and is not removed here.
   Removing it, or the `media` container's contents, is a separate deliberate step.

### 4.2 The basemap: container, role, alert and upload

The map's tiles, fonts and sprites live in a private `basemap` container ([basemap guide](../architecture/mapping/basemap-and-places.md#in-azure-production)).
**Order matters: deploy the infrastructure, then push so CI ships the function, then upload.**
Navin approves each step.

1. **Preview** (§4 step 1).
   Expected changes:
   - **Create** the container `basemap` (`publicAccess: None`) and the `raw` container if it is not there yet (`publicAccess: None`, no immutability policy).
   - **Create** the role assignments `Storage Blob Delegator` for `svnasha-fn` on `svnashastorage` and `Storage Blob Data Contributor` for the Owner on the `basemap` container (needs `NASHA_OWNER_OBJECT_ID`, §3).
   - **Create** the metric alert `svnasha-egress-alert` on `svnashastorage` (needs `NASHA_ALERT_EMAIL`, which makes the action group; without it the alert is skipped).

   No change to the CORS rule: it already allows GET, HEAD and range reads from the site's origins.
   Anything else, especially public access or a localhost origin, is not this change: stop.
   Parameter `egressAlertGb` (default 20) sets the alert threshold; the guide owns its reason.
2. **Deploy the infrastructure** (§4 step 2).
3. **Publish the function** by pushing to `main` (CI's `publish-fn`), so `GET /api/public-files/token` exists.
   Until the files are uploaded the map shows its "could not load all of its pieces" note.
4. **Put the files in** with your own sign-in, from Azure Cloud Shell and not from a dev box: the tiles (the world build) and the fonts and sprites follow [the basemap operations](basemap-refresh.md) (Refresh the tiles, and Fonts and sprites).
   About 131 GiB of tiles plus about 1,000 small font and sprite files.
5. **Check it** (read-only):
   - `az storage container show -n basemap --account-name svnashastorage --auth-mode login --query "{name:name,access:properties.publicAccess}"` (null or none)
   - `az storage blob list -c basemap --account-name svnashastorage --auth-mode login --query "length(@)"`
   - Then open `/where-we-are` signed in as Crew and watch the network tab.
   - Requests go to `svnashastorage.blob.core.windows.net/basemap/...?sv=...` and return 200 or 206.
   - The same URL without the query returns 403.
6. **If the map is blank:**
   - `GET /api/public-files/token?container=basemap` returning 500 usually means `svnasha-fn` lacks the delegation role (check the assignment) or the container is missing.
   - A browser CORS error means the blob CORS rule differs from [§4.1](#41-photos-and-pdfs-on-notes-what-to-approve-and-deploy-in-order).
   - 403 on tiles means an expired token (reload) or the files are not uploaded.

### 4.3 Stays: reprocess the passage log after the publish

*Later releases need no reprocess for the public answer (nothing refuses a segment for how it was built); a splitter rule change shows in the stored segments after one Reprocess.

Run one Reprocess after the zones release anyway, to stamp a time zone on every stored segment (a segment without one is read with the zone derived from its position until then): `NashaApp tracking process --apply --reprocess --env prod`.

After a Garmin import or any ingest, read the late GPS fix line: "N GPS fix(es) are older than the newest segment" means Process positions will not take them in; run the reprocess. Do the steps below only for a deploy from before the Stay work.*

The Stay work changed the splitter rules ([gps-fix-processing §5.3](../architecture/tracking/gps-fix-processing.md#53-the-splitter-legstaysplitter)), so the stored segments are those of the old rules until a Reprocess.
**Until the reprocess runs, on a deploy from before the Stay work, the public answer and the stats are wrong, not refused** (there is no version guard).
Nothing else is lost: GPS fixes are untouched, and the reprocess carries over every hidden passage and every Owner-set kind.

1. **Publish** by pushing to `main` (CI's `publish-fn` and `publish-site`).
   **Setup for any production run of `NashaApp`:** the CLI reads three public production values and your Entra object id from the environment: `Nasha__Storage__CosmosEndpoint` (`https://svnasha-cosmos.documents.azure.com:443/`), `Nasha__Storage__BlobEndpoint` (`https://svnashastorage.blob.core.windows.net/`), `Nasha__SecretStore__VaultName` (`svnasha-kv`) and `NASHA_OWNER_OBJECT_ID` (`az ad signed-in-user show --query id -o tsv`, needed to write). `Tests/Scripts/prod-checks.ps1 reprocess-stays` sets them for one run and removes them afterwards.
2. **Dry run** with your own sign-in: `NashaApp tracking process --reprocess --env prod`. Read its "Hidden passages" and "Stays" lines; if some have no matching segment after the run, the dry run prints a WARNING, and `--apply` accepts it: those become visible again.
3. **Apply:** `NashaApp tracking process --apply --reprocess --env prod` (read the WARNING from step 2 first; `--apply` accepts it), then `NashaApp tracking stats --apply --env prod`.
4. **Check:** the public Where we are page shows the passages and Stays again, and the stats page shows the night counters.

### 4.4 The audit search index: the container and the first reindex

The audit search ([audit search](../architecture/common/audit-search.md)) reads a copy of the audit log in a new Cosmos container, `audit` (`Infra/modules/cosmos.bicep`). The only change to deployed infrastructure is that one container; nothing deployed is altered.

1. **Preview:** `scripts/deploy-infra.ps1` (the `what-if`); it should show exactly one Create, the Cosmos container `audit` under `svnasha-cosmos/nasha`, and nothing else. Read it, then approve and deploy as in §4.
2. **Publish** by pushing to `main`. Until the next step the index is empty: a search answers nothing, and every new entry is written to it from the first deploy on.
3. **Fill it from the blobs** with your own sign-in (the setup line of §4.3 applies): a dry run `scripts/nasha-prod.ps1 audit reindex` (it adds `--env prod` itself; counts the entries in the blobs, writes nothing), then `scripts/nasha-prod.ps1 audit reindex --apply`. It never writes or deletes a blob, can be run again at any time (an upsert by entry id), and takes a few minutes for 10,000 entries.
4. **After any error "the entry was recorded but its search copy was not written"** in the Functions log, run step 3 again: the record is safe, only the copy lacked that entry.

## 5. Rebuilding from nothing

Use this if `svnasha-rg` has to be recreated (or for a new `environment`).
Each pass is a normal what-if, approval and create (§4), with the overrides shown added after the bicepparam file (`--parameters Infra/main.prod.bicepparam --parameters name=value ...`).
The switches, and what each needs to exist first, are described in [`Infra/main.bicep`](../../Infra/main.bicep).

**Before you start:**
- **Key Vault:** if `svnasha-kv` was deleted, its name is still reserved (§8.3).
  Recover it rather than creating a new one.
- **Apex token:** the token committed in `main.prod.bicepparam` belongs to the current `svnasha-swa`.
  A new static web app gets a new token, so pass `apexValidationToken=''` until §5.4 gives you the new one.

### 5.1 First pass: everything that doesn't depend on itself

`grantFunctionApp` and `deployEventGrid` refer to `svnasha-fn` and `svnashastorage` as existing resources, so they can't run in the pass that creates them.
Email starts unverified.

```bash
... --parameters Infra/main.prod.bicepparam \
    --parameters grantFunctionApp=false deployEventGrid=false emailDomainVerified=false apexValidationToken=''
```

This creates:

- the resource group;
- `svnasha-swa` with `www.sailingnasha.com` and `www.svnasha.com` (each CNAME is written first, then the domain validates);
- storage, monitoring and Key Vault;
- `svnasha-plan` and `svnasha-fn` with their roles, and the backend link;
- `svnasha-id-github`;
- Cosmos;
- the email service and domain with their DNS records;
- the apex TXT (email values only);
- the alerts and budget, if `NASHA_ALERT_EMAIL` is set.

**Owner roles (a new subscription or tenant).**
Before this pass set `NASHA_OWNER_OBJECT_ID` to the Owner's object id **in the new tenant** (it differs per tenant); run this while logged into the new account: `export NASHA_OWNER_OBJECT_ID=$(az ad signed-in-user show --query id -o tsv)`.

The two assignments (Cosmos on `/dbs/nasha`, Blob on the `audit` container) are created in this same pass as Cosmos and the container, because they don't depend on `svnasha-fn`, so there is no ordering problem.
Without it the import can't reach the data.

### 5.2 Second pass: grants and the Event Grid topic

```bash
... --parameters Infra/main.prod.bicepparam \
    --parameters emailDomainVerified=false apexValidationToken=''
```

`grantFunctionApp` and `deployEventGrid` are back at their defaults: `svnasha-fn` gets Cosmos data access and the email sender role, and `svnasha-evgt` is created on `svnashastorage`.

### 5.3 Email domain verification

The first pass published the verification TXT and SPF (in the apex TXT of the `svnasha.com` zone, §7) and both DKIM CNAMEs.
Ask Azure to check each one:

```bash
for kind in Domain SPF DKIM DKIM2; do
  az communication email domain initiate-verification --domain-name svnasha.com \
    --email-service-name svnasha-email -g svnasha-rg --subscription sub-free --verification-type "$kind"
done

# Repeat until all four show Verified (DMARC isn't part of this and can stay NotStarted)
az communication email domain show --domain-name svnasha.com --email-service-name svnasha-email \
  -g svnasha-rg --subscription sub-free --query verificationStates
```

Then deploy with `emailDomainVerified` back at its default (`true`).
That creates the `alert` sender and links the domain to `svnasha-acs`.
**Keep it true from then on: deploying with `false` unlinks the domain.**

> Observed 2026-12-07: after the linking deploy, `verificationStates` read `NotStarted` for all four, although the domain stayed linked (`az communication show -n svnasha-acs -g svnasha-rg --subscription sub-free --query linkedDomains`) and the sender exists.
> It looks as if re-deploying the domain resets the displayed states.
> Not yet known whether sending is affected: test a send before relying on email, and if it fails, re-run the verification loop above.

### 5.3a Checking the email domain

`Tests/Scripts/email.ps1 check` is read-only: it prints the email domains' states, the linked domains, the two alarm email settings (`Nasha__AlertMail__Sender` and `Nasha__AlertMail__AcsEndpoint`, which Bicep owns: a deploy sets both, so none is set by hand) and the DNS records of both zones.
The deploy builds the settings in `main.bicep` from the same names as the email module, so compare them with the `emailSenderAddress` and `emailEndpoint` outputs after a deploy. Without the email module (`deployPhase2` false) neither is set.

The apex TXT of `svnasha.com` is one record set that the deploy rewrites: it holds the site's validation token and the email domain's verification value and SPF; any other value (for example an `MS=ms...` Entra value) goes in `primaryApexOtherTxtValues` in `Infra/main.prod.bicepparam`, or the next deploy removes it.

### 5.4 The bare name `sailingnasha.com`

The apex is validated by a TXT token (an apex can't have a CNAME), and the domain's PUT waits until validation succeeds.
The token only exists once that PUT has started, so it takes two deployments ([`staticSiteApexDomain.bicep`](../../Infra/modules/staticSiteApexDomain.bicep), the apex block in `main.bicep`).

1. **Register** the domain as its own deployment, without waiting for it:
   ```bash
   az deployment sub create --subscription sub-free --location eastus2 --name svnasha-site-apex-register \
     --template-file Infra/main.bicep --parameters Infra/main.prod.bicepparam \
     --parameters registerApex=true apexValidationToken='' --no-wait
   ```
2. **Read the token** (it's only returned while the domain is validating; once it's Ready the field is empty):
   ```bash
   az staticwebapp hostname show -n svnasha-swa -g svnasha-rg --subscription sub-free \
     --hostname sailingnasha.com --query validationToken -o tsv
   ```
3. **Commit the token**: put it in `apexValidationToken` in [`main.prod.bicepparam`](../../Infra/main.prod.bicepparam), and replace the old value in the apex-token allowlist entry in [`.gitleaks.toml`](../../.gitleaks.toml).
   The token is public by design (it's published in DNS); keeping it in the file means every deploy rewrites the apex TXT with it.
4. **Deploy normally** (§4, no overrides).
   This writes the token into the apex TXT and adds the apex A record as an alias of `svnasha-swa`; the stage-1 deployment then completes.
5. **Wait for Ready**:
   ```bash
   az staticwebapp hostname list -n svnasha-swa -g svnasha-rg --subscription sub-free -o table
   ```
6. **Leave the default domain unset** (§5.4a step 7): while a default is set, Static Web Apps redirects every other name to it.

### 5.4a The site's domain (`svnasha.com`)

`svnasha.com` and `www.svnasha.com` serve the site from `svnasha-swa`, with no redirect, alongside `sailingnasha.com` (§5.4). `primaryDomainName` defaults to `svnasha.com`; stages 1 to 7 are how the domain was brought up, and a normal deploy repeats their result.

The zone `svnasha.com` is in `rg-sub-paid` of `sub-paid`, beside the `sailingnasha.com` one; the modules are the ones of §5.4 and §7 (`main.bicep`, the "Primary domain" block).

**Each domain has its own validation token** (`az staticwebapp hostname show --hostname svnasha.com` returns the token of that domain, generated when it is registered): the `sailingnasha.com` token (`apexValidationToken`) does not validate it, and the second token goes in the separate parameter `primaryApexValidationToken`.

1. **Stage 1, `www` and the CORS origins.** Every command takes the same what-if first, and Navin approves each.
   ```bash
   az deployment sub what-if --subscription sub-free --location eastus2 --name svnasha-site \
     --template-file Infra/main.bicep --parameters Infra/main.prod.bicepparam --parameters emailDomainExists=false emailDomainVerified=false
   ```
   Expected, and nothing else: **Create** the `www` CNAME in zone `svnasha.com`; **Create** the custom domain `www.svnasha.com` on `svnasha-swa`; **Modify** the blob service `default` of `svnashastorage`, whose CORS origins gain `https://www.svnasha.com` and `https://svnasha.com`. Then run the same command as `create`.
2. **Stage 2, register the apex without waiting:**
   ```bash
   az deployment sub create --subscription sub-free --location eastus2 --name svnasha-site-extra-apex-register \
     --template-file Infra/main.bicep --parameters Infra/main.prod.bicepparam \
     --parameters registerPrimaryApex=true emailDomainExists=false emailDomainVerified=false --no-wait
   ```
3. **Read its token** (only returned while the domain is validating):
   ```bash
   az staticwebapp hostname show -n svnasha-swa -g svnasha-rg --subscription sub-free \
     --hostname svnasha.com --query validationToken -o tsv
   ```
4. **Commit the token**: in `main.prod.bicepparam` set `param primaryApexValidationToken = '<token>'`, and add the token to [`.gitleaks.toml`](../../.gitleaks.toml) as another allowlisted public value (as the first apex token is).
5. **Deploy normally** (§4). The what-if shows **Create** the `@` TXT (the token) and the `@` A alias in `svnasha.com`; the stage-2 deployment then completes.
6. **Wait for Ready** on both new domains (`az staticwebapp hostname list ...`, §5.4 step 5).
7. **Unset the default domain** (portal, `svnasha-swa` → **Custom domains** → the default host → **Unset default**; not in Bicep): while a default is set, Static Web Apps redirects every other domain to it ([Microsoft Learn](https://learn.microsoft.com/azure/static-web-apps/custom-domain-default)). Check:
   ```bash
   for h in www.svnasha.com svnasha.com www.sailingnasha.com sailingnasha.com; do curl -s -o /dev/null -w "$h %{http_code} %{redirect_url}\n" https://$h/; done   # four 200s, no redirect
   curl -s https://svnasha.com/ | grep -o '<link rel="canonical"[^>]*>'                                                                                       # https://www.svnasha.com/
   ```

What the site needs on the new host:

- **Needs nothing:** the Content-Security-Policy and `staticwebapp.config.json` (`'self'` follows the request host; the blob origin is the storage account's, not the site's), the Functions app (no CORS: the API is reached through the site's own `/api` proxy), canonical links and the sitemap (the fixed `SITE_URL`), the Pushover return links and sign-up links (fixed `PublicUrl`), the health check (`www.svnasha.com` stays the one outside address).
- **Changed:** the blob CORS origins for direct uploads (stage 1).
- **Sign-in on a host needs its redirect URIs** in the `svnasha-web` app registration in the external tenant, added by hand (no script or Bicep registers them, [people, operations](../architecture/people/people.md#4-operations-the-owners-step-by-step)): the login callback `/.auth/login/entra/callback` and the logout callback `/.auth/logout/entra/callback` of `www.svnasha.com`, `svnasha.com`, `www.sailingnasha.com` and `sailingnasha.com`, and the logout URL `https://www.svnasha.com/.auth/logout/entra/callback`. Compare the registration's Authentication page with that list, add what is missing and remove nothing. Public pages work without it.

### 5.5 GitHub, then the first publish

1. Set the three repo variables (they aren't secrets; GitHub stores no Azure secret at all):
   ```bash
   gh variable set AZURE_CLIENT_ID --body "$(az deployment sub show --subscription sub-free --name svnasha-site --query properties.outputs.githubClientId.value -o tsv)"
   gh variable set AZURE_TENANT_ID --body "$(az account show --subscription sub-free --query tenantId -o tsv)"
   gh variable set AZURE_SUBSCRIPTION_ID --body "$(az account show --subscription sub-free --query id -o tsv)"
   ```
2. Publish the API and the site: push to `main`, or run `scripts/publish.sh` ([dev-setup §5a](dev-setup.md#5a-publishing-the-site-and-the-api)).
3. Check: `https://www.svnasha.com/` answers 200 and `https://www.svnasha.com/api/health` returns `"status":"ok"`.

### 5.6 Configure the site for first use, or restore the settings

Uses `NashaApp export settings` and `import settings` ([admin settings §11](../architecture/settings/settings.md#11-export-and-import), [export and backups §11](../architecture/export/export-and-backups.md#11-settings-export-and-import-built-refactored-into-the-archive)). **Nothing is applied without `--apply`.** The file holds personal data (privacy zones, emails): keep it in `.nasha-data/` at the repository root (git-ignored), and never commit or share it (any `--out` path is accepted).

1. **Get a file to edit.** For a new site, a template of the defaults; to restore or tidy, the current values:
   ```bash
   dotnet run --project Apps/NashaApp -- export settings --template --out .nasha-data/settings/settings-template.json
   dotnet run --project Apps/NashaApp -- export settings --env prod --out .nasha-data/settings/settings-prod.json   # type prod; your Azure sign-in is checked too
   ```
2. **Edit it.** Change only the `value` of the settings you want; delete the entries you don't care about, or keep them (an unchanged value writes nothing).
3. **Dry run on prod** (type `prod`; your Azure sign-in is checked; prints a diff, writes nothing, marks the lines that loosen an alarm or privacy setting). If the file came from another environment (`exportedFrom`), it warns:
   ```bash
   dotnet run --project Apps/NashaApp -- import settings .nasha-data/settings/settings-prod.json --env prod
   ```
4. **Read the diff.** Correct any "invalid" line first: one invalid entry refuses the whole file. An import writes only the keys the file names; there is no reset-everything option.
5. **Apply** (type `prod`; your Azure sign-in is checked):
   ```bash
   dotnet run --project Apps/NashaApp -- import settings .nasha-data/settings/settings-prod.json --env prod --apply
   ```
6. **Check**: run the dry run again; it should say `0 changed`.

To restore the whole archive (documents, files, settings and audit) into a fresh site, use `NashaApp verify <file>` and then `NashaApp import <file> --env prod` (dry run first, then `--apply` with the typed `yes`); the steps and what the import cannot carry are in [the SQLite archive, sections 5 to 9](../architecture/export/sqlite-archive.md). The audit part writes to the `audit` container, so the Owner needs write on it (Storage Blob Data Contributor); what is imported there cannot be removed for the retention period, and the audit is imported last.

## 6. CI's Azure identity (`svnasha-id-github`)

Created by [`githubIdentity.bicep`](../../Infra/modules/githubIdentity.bicep).
CI signs in with OIDC; the publish jobs are described in [dev-setup §5a](dev-setup.md#5a-publishing-the-site-and-the-api).

- **Federated credential** `github-main`, subject `repo:painavin@18041711/svnasha@1495111412:ref:refs/heads/main`. GitHub now puts the owner and repo IDs in the subject, so a renamed or recreated repo can't inherit the trust.
  - The older `repo:painavin/<name>:...` form fails with `AADSTS700213`. The name is part of the subject, so **renaming the repo (GitHub, 2027-01-01: `sailing.nasha` to `svnasha`) breaks CI's Azure sign-in until `githubRepository` is updated and `scripts/deploy-infra.ps1` is applied**; do that before the next push. The value comes from the `githubRepository` parameter; if the repo is ever recreated, get the new form with:
  ```bash
  gh api repos/painavin/svnasha --jq '.owner.login + "@" + (.owner.id|tostring) + "/" + .name + "@" + (.id|tostring)'
  ```
- **Only pushes to `main`** are trusted.
  Pull-request and `workflow_dispatch` runs never publish (the publish jobs also check for a push to `main`).
- **Roles:** Contributor on `svnasha-swa` (to read the upload key) and Website Contributor on `svnasha-fn` (Flex one deploy).
  Nothing else, and nothing in `sub-paid`.
  ```bash
  az identity federated-credential list --identity-name svnasha-id-github -g svnasha-rg --subscription sub-free -o table
  az role assignment list --assignee "<principalId from: az identity show -n svnasha-id-github -g svnasha-rg --subscription sub-free --query principalId -o tsv>" --all -o table
  ```

## 7. DNS

The records are in the `svnasha.com` and `sailingnasha.com` zones in `sub-paid` / `rg-sub-paid`, written by modules scoped there.

| Record | Zone | Owner module | Holds |
|---|---|---|---|
| `www` CNAME | both | [`dnsCname.bicep`](../../Infra/modules/dnsCname.bicep) | `svnasha-swa`'s default hostname |
| `@` A (alias) | both | [`dnsApexAlias.bicep`](../../Infra/modules/dnsApexAlias.bicep) | `svnasha-swa`, only once that zone's apex token is set |
| `@` TXT | `svnasha.com` | [`dnsApexTxt.bicep`](../../Infra/modules/dnsApexTxt.bicep) (`primaryApexTxt`) | **Every** apex TXT value of this zone: the static web app's token (`primaryApexValidationToken`), the email domain's `ms-domain-verification` and SPF, and `primaryApexOtherTxtValues` |
| `@` TXT | `sailingnasha.com` | [`dnsApexTxt.bicep`](../../Infra/modules/dnsApexTxt.bicep) (`apexTxt`) | **Every** apex TXT value of this zone: the static web app's token, the Entra value (`entraDomainTxt`) |
| `selector1-azurecomm-prod-net._domainkey`, `selector2-...` CNAMEs | `svnasha.com` | [`emailDns.bicep`](../../Infra/modules/emailDns.bicep) | ACS DKIM and DKIM2 |
| `_dmarc` TXT | `svnasha.com` | [`emailDns.bicep`](../../Infra/modules/emailDns.bicep) | The DMARC policy (`dmarcPolicy`, `dmarcReportAddress`) |

**The `@` TXT record set of a zone has exactly one owner.** A second module writing `@` TXT would overwrite the first, and the site or email verification would silently break.
New apex TXT values join the list built in `main.bicep` (`primaryApexTxtValues` for `svnasha.com`, `apexTxtValues` for `sailingnasha.com`).
A future mailbox adds its `include:` to the **same SPF value** rather than adding a second SPF record, which would make SPF fail.

```bash
az network dns record-set txt show -z svnasha.com -g rg-sub-paid -n @ --subscription sub-paid --query "TXTRecords[].value"
az network dns record-set list -z svnasha.com -g rg-sub-paid --subscription sub-paid -o table
```

`Tests/Scripts/email.ps1 check` prints these for both zones.

## 8. Rolling back and recovering

### 8.1 The site or the API

Publishing replaces what's live, so rolling back means publishing an older commit.

- **Preferred:** `git revert <bad-commit>` and push to `main`.
  CI checks it and both publish jobs run.
- **Faster, within 30 days:** re-run the CI run of the last good commit.
  A re-run keeps that run's commit and its `push` event, so the publish jobs run again:
  ```bash
  gh run list --workflow ci.yml --branch main --event push      # find the good run
  gh run rerun <run-id>
  ```
  `gh workflow run ci.yml` doesn't work for this: it runs the branch's latest commit, and as a `workflow_dispatch` it never publishes.
- **By hand:** check out the good commit and run `scripts/publish.sh` (or `api` / `site`) from it ([dev-setup §5a](dev-setup.md#5a-publishing-the-site-and-the-api)).

### 8.2 Infrastructure

Run what-if (§4) with the previous commit's `Infra/` and deploy it after Navin approves, for example from a temporary checkout of that commit.
Because deployments are incremental:
- A resource the bad change **added** isn't removed by the rollback.
  Delete it by hand only if Navin asks.
- Rolling back across a **one-way switch** does harm: `emailDomainVerified=false` unlinks email, and a different `apexValidationToken` breaks the bare domain.
  Compare the what-if against §4's noise list before approving.

### 8.3 Key Vault (`svnasha-kv`)

Purge protection is on and **can never be turned off** ([`keyVault.bicep`](../../Infra/modules/keyVault.bicep), which also sets the soft-delete retention).
A deleted vault, or a deleted secret, can't be purged early: it stays recoverable until the retention period ends, and a deleted vault keeps the name `svnasha-kv` reserved for that long.
Recover rather than recreate:

```bash
az keyvault list-deleted --subscription sub-free -o table
az keyvault recover --name svnasha-kv --subscription sub-free            # the vault
az keyvault secret list-deleted --vault-name svnasha-kv -o table
az keyvault secret recover --vault-name svnasha-kv --name <secret>       # one secret
```

Then run §4 so the vault's settings and `svnasha-fn`'s role on it are back to the Bicep.
A recovery is a change to Azure: Navin approves it first.

### 8.4 Cosmos DB (`svnasha-cosmos`)

The account uses **continuous backup** at the tier set in [`cosmos.bicep`](../../Infra/modules/cosmos.bicep).
It **can't be moved back to periodic**.
A restore always creates a **new account** from a point in time inside the backup window ([Microsoft: restore with continuous backup](https://learn.microsoft.com/azure/cosmos-db/restore-account-continuous-backup)).
Restoring creates a resource outside the Bicep, so Navin must explicitly ask for it.

1. **Pick the restore point** (UTC), just before the damage.
   Confirm the account and its databases can be restored at that time:
   ```bash
   az cosmosdb restorable-database-account list --account-name svnasha-cosmos --subscription sub-free -o table
   ```
2. **Restore** into a new account in the same group and region.
   The portal's **Point In Time Restore** page on `svnasha-cosmos` does the same.
   ```bash
   az cosmosdb restore --subscription sub-free --resource-group svnasha-rg --location eastus2 \
     --account-name svnasha-cosmos --target-database-account-name svnasha-cosmos-restore \
     --restore-timestamp 2026-12-07T18:00:00Z
   # add --databases-to-restore name=nasha collections=<container> ... to restore only part of it
   ```
   If `svnasha-cosmos` itself was deleted, restore the deleted account under its own name (`--target-database-account-name svnasha-cosmos`), then run §4 so its settings and `svnasha-fn`'s data role come back.
3. **Check the restored account's settings.** Ours has **key auth disabled** (Entra RBAC only), so there is no key or connection string to read it with.
   Confirm the restored account has it disabled too, and disable it if not:
   ```bash
   az cosmosdb show -n svnasha-cosmos-restore -g svnasha-rg --subscription sub-free --query "{localAuthDisabled:disableLocalAuth,backup:backupPolicy.type}"
   az resource update -g svnasha-rg --subscription sub-free -n svnasha-cosmos-restore \
     --resource-type Microsoft.DocumentDB/databaseAccounts --set properties.disableLocalAuth=true
   ```
4. **Grant yourself data access** to read it (data-plane roles aren't Azure RBAC roles, so Owner isn't enough):
   ```bash
   az cosmosdb sql role assignment create -a svnasha-cosmos-restore -g svnasha-rg --subscription sub-free \
     --role-definition-name "Cosmos DB Built-in Data Contributor" --scope "/" \
     --principal-id "$(az ad signed-in-user show --query id -o tsv)"
   ```
5. **Copy back** what's needed into `svnasha-cosmos` (the app only knows that account).
   There's no tool for this yet; Navin decides how, case by case.
6. **Delete the restored account** when done.
   It doesn't get the free tier (one per subscription, already used by `svnasha-cosmos`), so it's billed while it exists.

## 9. Troubleshooting

| Symptom | Cause and fix |
|---|---|
| `azure/login` fails with `AADSTS700213` (no matching federated identity record) | The federated subject doesn't match what GitHub sends. It must be the ID form (§6). Check with `az identity federated-credential list`, fix `githubRepository` in `main.bicep`, redeploy (§4). |
| Local site upload is blocked or hangs inside Claude Code | The SWA upload tool's domains aren't on the allowlist. They're listed in [dev-setup §5a](dev-setup.md#5a-publishing-the-site-and-the-api); Navin decides whether to add them, a session never changes the allowlist. |
| Site upload fails with "response ended prematurely" | A transient network error during the upload. Retry (`scripts/publish.sh site`, or re-run the failed job with `gh run rerun <run-id> --failed`). |
| gitleaks fails CI | Treat it as a real leak until proven otherwise ([dev-setup §5](dev-setup.md#5-continuous-integration)). A confirmed false positive (a public role-definition ID, the apex token) gets an allowlist entry in [`.gitleaks.toml`](../../.gitleaks.toml) for **that exact value**, with a comment saying why. Never allowlist a real secret, a pattern or a whole file. |
| `verify-live`'s API health check fails | The check goes through `https://www.svnasha.com/api/health`, so it fails if the deploy failed **or** the backend link is missing. Check the link (`az staticwebapp backends show -n svnasha-swa -g svnasha-rg --subscription sub-free`), then `svnasha-fn`'s logs in `svnasha-appi`. Calling `https://svnasha-fn.azurewebsites.net/...` directly returns **401**: that's expected, because the link only lets traffic through the site. |
| Budget creation fails | Cost Management budgets were uncertain on this Visual Studio subscription; `svnasha-budget` was created fine on 2026-12-07. If it ever fails, deploy with `deployBudget=false` and tell Navin; don't drop `NASHA_ALERT_EMAIL`, which also feeds the action group. |
| What-if shows `svnasha-alerts` or `svnasha-budget` as Create although they exist | Expected noise from the `@secure` `alertEmail` (§4). |
| Deploy fails with "Start date of budgets cannot be updated" | The budget's start date was taken from the clock and moved to a new month (UTC turns over before the evening in the US). It is now fixed at `budgetStartDate` in `Infra/main.bicep` (2026-12-01, the existing budget's start); change it only by deleting and re-creating the budget. Fixed 2026-12-31. |
| What-if shows a lot of changes, or Deletes, on a plain deploy | Something isn't at its default: check the overrides and the environment variables (§3), and that you're deploying `main`. Don't approve. |
| A first-pass deploy fails on `svnasha-fn` or `svnashastorage` "not found" | `grantFunctionApp` or `deployEventGrid` was on before those resources existed. Follow §5.1, then §5.2. |
| The apex stage-1 deployment stays running | It waits for validation. Do §5.4 steps 2–4; it completes once the token is published. |
| `validationToken` comes back empty | The domain is already Ready (the token is only shown while validating), or stage 1 hasn't started. Use the committed token. |
| Email stops working after a deploy | Check `emailDomainVerified` wasn't overridden to `false` (that unlinks the domain) and that the `@` TXT still has the verification value and SPF (§7). See the note in §5.3. |
