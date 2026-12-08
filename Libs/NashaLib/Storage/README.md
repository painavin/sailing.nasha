# NashaLib/Storage

Cosmos DB and Blob Storage access, behind interfaces so `Domain/` stays free of I/O. Async with a `CancellationToken` on every call. See [tech-stack §2](../../../docs/architecture/tech-stack.md#2-repository-layout), design rule 5.

## Logbook (decision #37)

- `ILogbookStore`: projects, tasks and project notes per vessel (decision #40), with optimistic concurrency. Every read returns `Versioned<T>` (the value and an opaque ETag); replace and delete take the ETag the caller read and return `Conflict` on a mismatch, `NotFound` when the record is gone. Notes list newest first (`RecordedAt`, then id, descending). Deleting a project deletes its tasks and notes, and no caller ever sees part of them left (Cosmos batches hold at most 100 operations, so stream B can't use one batch; architecture §8). Contract in [architecture §8](../../../docs/architecture/architecture.md#8-logbook-api-p1p3-decision-37).
- `InMemoryLogbookStore`: Local and tests; same semantics, proven by `Tests/NashaLib.Tests/InMemoryLogbookStoreFacts.cs`. The Cosmos store (stream B) must pass the same facts.
- `IAuditLog` and `AuditEntry` (X4, decision #38): append only, field names never values. `InMemoryAuditLog` for Local; the write-once `audit` blob container in Azure (stream B). An append that fails throws.
- `NashaStorageServices.AddNashaStorage`: in-memory for Local; outside Local, placeholders that throw on first use until stream B registers the Azure ones (never a silent fallback to memory).

