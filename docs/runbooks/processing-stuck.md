# Processing stuck or poisoned

> Status: **DRAFT** (2026-12-10). How processing works: [GPS fix processing §3](../architecture/gps-fix-processing.md#3-the-pipeline-end-to-end) (the Process button and its answers: [passage log §9](../guides/passage-log.md#9-processing-new-positions-d8)). Run the commands below with `--env prod` only after the production guard (owner sign-in, typed `prod`).

## 1. What "stuck" can mean

| Sign | Likely cause | What to do |
|---|---|---|
| New positions stored, the legs are old, nothing runs | The `requested` flag is set but its message is gone (a lost queue message), or the function app is not running | Section 3 |
| The Process button or a run says "already running" for more than the lease | A run crashed with the lock held | Wait for the lease (the run-lease setting, [GPS fix processing §9](../architecture/gps-fix-processing.md#9-settings)): the next run takes over and audits `tracking.process.takeover` |
| An alert "svnasha-process-poison-alert" | A request failed all its attempts and sits in `process-requests-poison` | Section 2 |
| The last summary says "Stopped after step N" | The time budget ran out | Run the rest by hand (section 4) |
| The last summary says "Skipped: no privacy zone is set" | No zone in the settings, so nothing is published | Add a zone in the settings; this is by design |
| The public page is empty | The public passages are computed at request time ([why](../architecture/gps-fix-processing.md#65-what-changes-the-answer-and-when)): no privacy zone is saved with the rules on, segments of another splitter version are stored (run `tracking process --apply --rebuild`), or the delay and the newest Leg hold everything back. Nothing is stored, so there is nothing to refresh | Check the zone setting, then the rebuild |

## 2. A poisoned request

1. Read the failure: Application Insights, `traces | where message has "ProcessRequestPoisoned"` (vessel and step, counts only), and the last summary in the run record (`tracking-run:nasha` in the `logbook` container, or the Process button's panel).
2. Fix the cause.
   If the data looks wrong near a stop or start (a live run may be a few minutes off, decision #118), or a run keeps failing, run `NashaApp tracking process --apply --rebuild --env prod` (a person, never the queue). If hidden passages (S5) have no matching Leg after the rebuild, the dry run (`--rebuild` without `--apply`) prints a WARNING with the count and `--apply` accepts it: run the dry run first to see the count; a Leg over the same time is hidden in its place; check the passages afterwards and hide again any you want hidden ([GPS fix processing §6.9](../architecture/gps-fix-processing.md#69-hiding-a-passage-s5)).
3. Run the steps by hand (section 4), or press the Process button, and then delete the poison messages (Azure portal, `svnashastorage`, Queues, `process-requests-poison`; or `az storage message clear --queue-name process-requests-poison --account-name svnashastorage --auth-mode login`).

## 3. The flag is set but nothing is queued

The flag blocks new requests, so a lost message would stop processing.
Clear it by running once by hand (section 4):

- A run clears `requested` when it takes the lock from the queue.
- A hand run through the CLI does not, so also clear it: the next new GPS fix finds the flag set and does nothing.

If that happens, set `requested` to false in the record (`tracking-run:nasha`), or press the Process button once and then write a GPS fix.
Check the queue depth first: `az storage queue list --account-name svnashastorage --auth-mode login`.

## 4. Run the steps by hand

```
NashaApp tracking process --apply --env prod          # step 1, the passage log (add --rebuild after a setting change)
NashaApp tracking stats --apply --env prod            # step 2, the lifetime stats
```

Each prints counts and a `Took` line, never a position.
Do them in this order.

## 5. After a deploy

`what-if` does not show app settings, so check them: `az functionapp config appsettings list -n svnasha-fn -g svnasha-rg --subscription sub-free --query "[?starts_with(name,'NashaQueue') || name=='Nasha__Storage__QueueEndpoint'].name" -o tsv`.
Deploy the Bicep before publishing the API, as in the [deploy runbook](deploy.md).
