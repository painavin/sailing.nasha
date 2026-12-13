# NashaLib/Common/Storage

Cosmos DB and Blob Storage access, behind interfaces so `Domain/` stays free of I/O. Async with a `CancellationToken` on every call. See [tech-stack §2](../../../docs/architecture/tech-stack.md#2-repository-layout), design rule 5.

## Layout

Storage follows the feature folders (one folder per feature, see [code-layout](../../../../docs/guides/code-layout.md)); the shared plumbing is here in `Common/`. Namespaces are unchanged by the folder move.

| Folder (under `Libs/NashaLib/`) | Holds |
| --- | --- |
| `Common/Storage/` | `StorageOptions`, `StorageJson`, `StoredInstant`, `StorageFailure`, `IStorageWarmUp`, `NashaStorageServices` (provider registration) |
| `Common/Storage/Cosmos/`, `Common/Storage/Sqlite/` | `CosmosClientSettings`, `CosmosWarmUp`, `SqliteDatabase` |
| `Common/Audit/` | `IAuditLog` and its `Blob/`, `Sqlite/` and `InMemory/` implementations (cross-feature) |
| `Logbook/Storage/` | `ILogbookStore`, `ILogbookDocuments` and its records (`LogbookDocuments.cs`), `LogbookStoreErrors`; `Cosmos/` (`CosmosLogbookContainer` over the Cosmos SDK, `CosmosLogbookStore` and `CosmosDocumentMapping`, generic over `ILogbookDocuments`, so the SQLite provider reuses them unchanged), `Sqlite/` (`SqliteLogbookDocuments`), `InMemory/` (`InMemoryLogbookStore`) |
| `Logbook/Media/` | `IMediaStore` and `ILocalMediaEndpoint` (`IMediaStore.cs`), `MediaOptions`; `Blob/` (`BlobMediaStore`, user-delegation SAS), `Local/` (`LocalMediaStoreBase`, signed local links, Local only; `LocalMediaStore`, files under `.nasha-data/localdb/media`), `InMemory/` |
| `People/Storage/` | `IPeopleDirectory`; `Cosmos/` (`CosmosPeopleStore`), `InMemory/` (`InMemoryPeopleStore`) |
| `Tracking/Storage/` | `IGpsFixStore`, `GpsFixDocument`; `Cosmos/`, `Sqlite/`, `InMemory/` GPS fix stores; `Raw/` (the raw payload store: `IRawPayloadStore`, `RawPayloadName`, base, and the InMemory, Local and Blob stores) |
## Logbook (decision #37)

- `ILogbookStore`: projects, tasks and project notes per vessel (decision #40), with optimistic concurrency. Every read returns `Versioned<T>` (the value and an opaque ETag); replace and delete take the ETag the caller read and return `Conflict` on a mismatch, `NotFound` when the record is gone. Notes list newest first (`RecordedAt`, then id, descending). Deleting a project deletes its tasks and notes, and no caller ever sees part of them left. Contract in [architecture §8](../../../docs/architecture/architecture.md#8-logbook-api-p1p3-decision-37).
- `InMemoryLogbookStore`: Local (the default) and tests.
- `SqliteLogbookDocuments` and `SqliteDatabase` (decision #48): Local only, `CosmosLogbookStore` and `CosmosPeopleStore` over a SQLite file when `Nasha:Storage:Provider` is `Sqlite`. Facts: `LogbookDocumentsContract` (run against the fake and SQLite) and `SqliteLogbookStoreContractFacts`.
- `CosmosLogbookStore`: Test and Prod, on the `logbook` container. The store logic talks to `ILogbookDocuments` (`Logbook/LogbookDocuments.cs`), which `CosmosLogbookContainer` implements over the Cosmos SDK's stream API; tests use a fake with the same answers (`Tests/NashaLib.Tests/Support/FakeLogbookDocuments.cs`). Document shape in `CosmosDocumentMapping` and [architecture §3.1](../../../docs/architecture/architecture.md#31-cosmos-db-svnasha-cosmos-database-nasha-1000-rus-shared-free-tier); the project-delete design in §8.
- Both stores pass the same facts, `Tests/NashaLib.Tests/Logbook/Storage/LogbookStoreContract.cs` (`InMemoryLogbookStoreFacts`, `CosmosLogbookStoreContractFacts` over the fake, and `LiveCosmosLogbookStoreContractFacts` against a real container when `NASHA_COSMOS_TEST_ENDPOINT` is set, [dev-setup §4](../../../docs/guides/dev-setup.md#4-tests-and-checks)). `LogbookStoreErrors` keeps their messages alike.
- `StorageJson`: the System.Text.Json settings for what the stores write (camelCase, string enums, dates as fixed-width UTC).

## Media (decision #58)

- `IMediaStore`: the private blobs behind note photos and PDFs. It issues write-only upload links and read-only read links for ONE server-named blob (`NoteMedia.BlobName`), reports a blob's size and first bytes (the `complete` check), and deletes a blob or a note's prefix. `BlobMediaStore` (Test and Prod, `media` container, user-delegation SAS, no account key) and the Local stores (`InMemoryMediaStore`, `LocalMediaStore`, which also implement `ILocalMediaEndpoint` for NashaWeb's Local-only signed `/api/local-media` route) pass the same facts, `Tests/NashaLib.Tests/Logbook/Media/MediaStoreContract.cs`; `BlobMediaStoreFacts` signs links offline with a fake key. The settings (`Nasha:Media`) and what the links allow are owned by [architecture §3.2](../../../docs/architecture/architecture.md#32-blob-storage-svnashastorage-keys-disabled-entra-only).

## Audit (X4, decision #38)

- `IAuditLog` and `AuditEntry`: append only, field names never values. An append that fails throws, and the request fails with it.
- `InMemoryAuditLog`: Local. `SqliteAuditLog`: Local with SQLite, one row per entry. `BlobAuditLog`: Test and Prod, on the write-once `audit` container, one append blob per vessel and UTC day (`nasha/2026/12/08.jsonl`), one JSON line per entry with its own `entryId`; the day's blob is created on first use and rolls over to `08.1.jsonl` when full. Both logs refuse unknown vessels and entries over `AuditLimits`. Retention, locking and the limits: [architecture §3.2](../../../docs/architecture/architecture.md#32-blob-storage-svnashastorage-keys-disabled-entra-only).

## Registration

`NashaStorageServices.AddNashaStorage`, called by `AddNashaApi` (the API hosts and NashaApp): Local gets the in-memory stores (or the SQLite ones when the provider is `Sqlite`, never in Test or Prod) and no Azure client. Test and Prod get the Cosmos and blob ones, one `CosmosClient` and one `BlobServiceClient` signed in with `DefaultAzureCredential` (the managed identity in Azure), with endpoints from `StorageOptions` (`Nasha:Storage`), validated at startup. There is never a silent fallback to memory.
