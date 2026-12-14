# Code layout: one folder per feature

> Status: **DRAFT** (2026-12-10). Why: [decision #85](../decisions/README.md). Checked by `Tests/NashaLib.Tests/Common/DomainPurityFacts.cs`.

Code is organised by **feature**, not by technical layer.
Everything about the logbook is under `Logbook/`, everything about position tracking under `Tracking/`.
The same feature names are used in every project, test folder and doc, so nobody has to ask which folder holds what.

## The rule (`Libs/NashaLib`)

One folder per feature: `Logbook/`, `Tracking/`, `People/`, `Boat/`, and `Common/` for what more than one feature uses.
Inside a feature the sub-folders come from a small fixed vocabulary:

| Folder | What goes in it | Example |
| --- | --- | --- |
| `Domain/` | Pure rules and records. No I/O, no clock, no storage. Safety-critical logic lives here. | `Logbook/Domain/ProjectViews.cs`, `Tracking/Domain/GpsFix.cs` |
| `Storage/` | The store interface and its implementations, in sub-folders `Cosmos/`, `Sqlite/`, `InMemory/`, `Blob/`, `Local/` only when the feature has one. | `Logbook/Storage/ILogbookStore.cs`, `Logbook/Storage/Cosmos/CosmosLogbookStore.cs` |
| `Sources/<Name>/` | Adapters for an outside system, one folder per system. | `Tracking/Sources/Garmin/GarminKmlParser.cs`, `People/Sources/Entra/GraphEntraDirectory.cs` |
| `Commands/` | The NashaApp verbs of the feature. | `Logbook/Commands/VerifyCommand.cs`, `People/Commands/UsersWindowCommands.cs` |
| other, only if needed | Named for what they hold. | `Tracking/Ingest/` (the ingest core), `Logbook/Media/` (photo and PDF stores), `People/Admin/`, `People/Mail/` |
| `Common/` | Shared by more than one feature (what it holds is listed below the table). | `Common/Result.cs`, `Common/Audit/IAuditLog.cs` |

What `Common/` holds:

- `Result`, options, environment, identity, DI wiring.
- The shared storage plumbing (`Common/Storage/`).
- The audit log (`Common/Audit/`).
- The CLI plumbing (`Common/Cli/`: `NashaCli`, `GuardedVerbAction`, `ProductionGuard`, the `version` verb).
- Pure shared rules (`Common/Domain/`: roles, areas, visibility).

`Boat/` (device identity) stays as it is. `Notify/` holds the alarm channels: `Notify/Alerts/` has who can be alerted and how a person subscribes ([alarm delivery](../architecture/alarm-delivery.md)), and the Pushover client and the sender sit beside it.

## Where does this go?

| I am adding... | Put it in |
| --- | --- |
| A rule about which project views exist | `Logbook/Domain/` |
| A new alarm's state machine | `<Feature>/Domain/` (a new `Alarms/` feature folder when it is built) |
| A Cosmos query for GPS fixes | `Tracking/Storage/Cosmos/` |
| A parser for another tracker's file | `Tracking/Sources/<Tracker>/` |
| A CLI verb for people | `People/Commands/` |
| A CLI verb for one feature | `<Feature>/Commands/`, registered in `NashaCli` |
| Something two features need (a clock seam, a JSON helper) | `Common/` |
| A third-party mail or HTTP client | `<Feature>/Sources/<System>/` |
| A new feature (cameras, blog, maintenance) | A new feature folder with the same vocabulary |

## Other projects use the same feature names

- `Libs/NashaApi`: `Logbook/`, `People/`, `Alerts/`, `Boat/`, `Diagnostics/` for the API operations, and `Common/` (`Auth/`, `Diagnostics/`, `Http/`) for what they share.
- `Webs/NashaFn/Apis/Http`: `Logbook/` (with `Projects/`, `Tasks/`, `Notes/`, `Attachments/`), `People/`, `Boat/`, `Diagnostics/`.
  A function's name and route come from its `[Function]` and `HttpTrigger` attributes, never from its folder.
- `Apps/NashaWeb/Apis`: `Logbook/` for the logbook and local-media routes.
- `Apps/NashaWeb/Local`: the local-only splitter analyzer (routes under `/local/splitter`, Development on Local data, loopback only); never referenced by NashaFn or NashaApi ([guide](splitter-analyzer.md)).
- `Tests/NashaLib.Tests`: `Logbook/` (including `Media/`, `Storage/`, `Commands/`), `Tracking/`, `People/`, `Boat/`, `Diagnostics/`, `Common/` (including `Cli/`, `Audit/`, `Storage/`, `Auth/`), `Hosts/` for tests that start NashaWeb or the Functions triggers, `Support/` for shared fakes.
- `docs/`: a feature's doc is named for the feature (`position-data.md`, `runbooks/users.md`).
- `Webs/NashaSite/src/components/logbook/` already splits by area.

## Namespaces

One namespace per feature folder: `NashaLib.Logbook`, `NashaLib.Tracking`, `NashaLib.People`, `NashaLib.Boat` and `NashaLib.Common`.
A sub-namespace exists only for an outside system's adapter: `NashaLib.Tracking.Sources.Garmin`, `NashaLib.People.Sources.Entra`, `NashaLib.People.Sources.AzureEmail`.
NashaApi, NashaFn, NashaWeb and the tests keep their existing namespaces (`NashaApi.Apis`, `NashaFn.Apis.Http`, `NashaLib.Tests`).

## Guard

`DomainPurityFacts` fails the build when a file in a `Domain/` folder uses:

- `System.IO`, `System.Net`, `Azure.*`, `Microsoft.Data.Sqlite` or `HttpClient`;
- `File.`/`Directory.`/`Path.` calls;
- `DateTime.Now` or `UtcNow` (and the `DateTimeOffset` forms);
- `Environment.GetEnvironmentVariable`;
- or a type declared in a `Storage/` or `Sources/` folder.

The test has a short allow-list, each entry with its reason; adding to it is a decision, not a GPS fix.
