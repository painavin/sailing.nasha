# NashaLib/Storage

Cosmos DB and Blob Storage access, behind interfaces so `Domain/` stays free of I/O. Async with a `CancellationToken` on every call. See [tech-stack §2](../../../docs/architecture/tech-stack.md#2-repository-layout), design rule 5.

## Logbook (decision #37)

- `ILogbookStore`: projects, tasks and project notes per vessel (decision #40), with optimistic concurrency. Every read returns `Versioned<T>` (the value and an opaque ETag); replace and delete take the ETag the caller read and return `Conflict` on a mismatch, `NotFound` when the record is gone. Notes list newest first (`RecordedAt`, then id, descending). Deleting a project deletes its tasks and notes, and no caller ever sees part of them left. Contract in [architecture §8](../../../docs/architecture/architecture.md#8-logbook-api-p1p3-decision-37).
- `InMemoryLogbookStore`: Local and tests.
- `CosmosLogbookStore`: Test and Prod, on the `logbook` container. The store logic talks to `ILogbookDocuments` (`CosmosLogbookDocuments.cs`), which `CosmosLogbookContainer` implements over the Cosmos SDK's stream API; tests use a fake with the same answers (`Tests/NashaLib.Tests/FakeLogbookDocuments.cs`). Document shape in `CosmosDocumentMapping` and [architecture §3.1](../../../docs/architecture/architecture.md#31-cosmos-db-svnasha-cosmos-database-nasha-1000-rus-shared-free-tier); the project-delete design in §8.
- Both stores pass the same facts, `Tests/NashaLib.Tests/LogbookStoreContract.cs` (`InMemoryLogbookStoreFacts`, `CosmosLogbookStoreContractFacts` over the fake, and `LiveCosmosLogbookStoreContractFacts` against a real container when `NASHA_COSMOS_TEST_ENDPOINT` is set, [dev-setup §4](../../../docs/guides/dev-setup.md#4-tests-and-checks)). `LogbookStoreErrors` keeps their messages alike.
- `StorageJson`: the System.Text.Json settings for what the stores write (camelCase, string enums, dates as fixed-width UTC).

## Audit (X4, decision #38)

- `IAuditLog` and `AuditEntry`: append only, field names never values. An append that fails throws, and the request fails with it.
- `InMemoryAuditLog`: Local. `BlobAuditLog`: Test and Prod, on the write-once `audit` container, one append blob per vessel and UTC day (`nasha/2026/12/08.jsonl`), one JSON line per entry with its own `entryId`; the day's blob is created on first use and rolls over to `08.1.jsonl` when full. Both logs refuse unknown vessels and entries over `AuditLimits`. Retention, locking and the limits: [architecture §3.2](../../../docs/architecture/architecture.md#32-blob-storage-svnashastorage-keys-disabled-entra-only).

## Registration

`NashaStorageServices.AddNashaStorage`, called by `AddNashaApi` (the API hosts; the CLI has no stores yet): Local gets the in-memory stores and no Azure client. Test and Prod get the Cosmos and blob ones, one `CosmosClient` and one `BlobServiceClient` signed in with `DefaultAzureCredential` (the managed identity in Azure), with endpoints from `StorageOptions` (`Nasha:Storage`), validated at startup. There is never a silent fallback to memory.
