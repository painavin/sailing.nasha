# Reprocess failure matrix: what each reader sees when a Reprocess fails

> Feature: [Passage log](../../features.md#passage-log), [Public passages and location privacy](../../features.md#public-passages-and-location-privacy).
> Last updated: 2026-12-20 (a Reprocess deletes a stored document with no readable start and end, and judges one with a single readable time by that time; the run lock is a renewed 60 second lease and the edits take it; a Reprocess deletes nothing outside the range it covered, except a document with no readable start and end). The fault matrix that proves a failed or killed Reprocess never publishes a hidden Leg or Stay or overwrites what the Owner set. The design changed on 2026-12-19: a Reprocess is now the chunked Process from the oldest GPS fix (section 3); sections 2 and 4 are the history of the purge-first code (review R-002).
> Siblings: [GPS fix processing](gps-fix-processing.md) (the Reprocess order, section 5.4) and [GPS fix privacy](gps-fix-privacy.md) (hiding a passage, section 9).

## 1. What the matrix covers

A vessel with several Legs and Stays, in which the Owner has hidden the first Leg and the second Stay and set the first Stay's kind to Mooring. A Reprocess is run with a fault at one store call, then the answers are read:

| Call that faults | Fault points |
|---|---|
| `ListVisibilityAsync` (the tolerant read of ids and flags) | before anything |
| `UpsertAsync` (the write of the new set) | after 0, 1, 3 and 4 segments written (one write); and, with 12-hour chunks, after 0 and 1 segments of the first, third and sixth chunk writes |
| `DeleteAsync` (the stale ids, once, at the end; before Step 1 the purge `DeleteAllAsync`) | before and after, with and without chunks |

After the fault two things follow, as the queue would run them: **a failure then the retry**, which is a plain Process (a failed Reprocess is aborted and never repeated as a Reprocess), and **a host death with the request still set**, which is the takeover Reprocess of the expired lease. A third path (the same host death with the run record left Running and `ReprocessRequested` set, taken over through `ProcessRequestHandler`) is tested on the new code only.

Two readers are checked after every step:
- **The anonymous public answer** (`PublicPassageSource`, with a delay, a privacy zone far from the track and a small hold-back so the answer is not trivially empty, and a control that shows it is not empty): it must never contain a passage over a hidden Leg or a Stay over a hidden Stay.
- **The Owner's answer** (`SegmentsApi`): every hidden item is hidden, and the Stay kind the Owner set is still Mooring with source Owner.

The run lock cases are in the same test class: hide and Stay kind answer Busy while a run holds the lock, and the answers stay as they were. Since 2026-12-19 the lock is a 60 second lease renewed after every operation and the edits take it (`RunLeaseFacts`): a run whose lease is taken stops at once at any store call (`ALostLeaseStopsTheRunAtOnceAtEveryStoreCallIndex`) and a failed Reprocess stays aborted; a hide that arrives while the lock is held is refused, not written.

Two more checks belong to the new design, in `ReprocessAsProcessFacts` (section 3): **a hide and a Stay kind written at every store call of a Reprocess survive it**, and **nothing is deleted before the end**.

Where it lives: `Tests/NashaLib.Tests/Tracking/ReprocessFaultMatrixFacts.cs` (the new code), with the fault wrapper in `RecordingSegmentStore` (`IncrementalPassageLogFacts.cs`). The old-code run below was made once, in a throwaway worktree, and is not kept as a test.

## 2. History: the result on the purge-first code before Step 1 (`10d1ca23`)

The same scenario on a self-contained test written for the old API (three-argument `UpsertAsync`, `DeleteAllAsync`, no options type), on the in-memory stores. "Leak" means the public answer held a passage over the hidden Leg and a Stay over the hidden Stay after that step.

| Fault | State right after the fault | After a failure then a plain Process | After a host death then the takeover Reprocess |
|---|---|---|---|
| list | old set intact | no leak | no leak |
| `DeleteAllAsync` before it deletes | old set intact | no leak | no leak |
| `DeleteAllAsync` done, then death | **store empty**, Owner's Stay kind gone | **LEAK**: hidden Leg and hidden Stay public, kind lost | **LEAK**: the takeover read an empty store, asked for no confirmation, wrote everything public |
| upsert after 0 | **store empty**, kind gone | **LEAK** | **LEAK** |
| upsert after 1 | one segment (the Stay with the kind) | **LEAK** (hidden Leg and Stay public; kind kept) | **LEAK** |
| upsert after 3 | three segments, including the hidden ones | no leak | no leak |
| upsert after 4 | four segments | no leak | no leak |
| delete after 0 (empty list) | old set intact | no leak | no leak |

What this confirms of review R-002, and what it does not:
- **Confirmed:** a Reprocess that fails or dies after the purge and before the new Legs are written leaves an empty or partial store, and the next run (the retry, or the takeover) builds the hidden Leg and Stay public. The takeover also asks for no confirmation, because it reads the already purged store and finds no hidden flag to lose.
- **Not a leak in every case:** a fault before the purge, and a fault after three or four segments were written, did not leak in this scenario. The partly written set already carried the hidden Leg and Stay, and the next Process restarts from the newest stored segment and keeps stored flags. That depends on which segments were written first (they are written oldest first), so a hidden item late in the log would have leaked in the same case.
- During the window after the fault, the public answer is empty (nothing stored), not wrong; the leak appears on the run that follows.

## 3. Result on the current code: the Reprocess is a Process from the oldest GPS fix

Since 2026-12-19 a Reprocess is the ordinary chunked Process started at the oldest GPS fix, writing with `SegmentUpsertOptions.RefreshDerived` ([GPS fix processing section 5.4](gps-fix-processing.md#54-running-it-and-the-segment-store)). The memory copy of the Owner's choices and the authoritative upsert of the first version are gone, which removes review finding C-001 at the root: no run can overwrite a hide, a Stay kind or a place the Owner set, whatever the timing, because the store never lets an incoming value replace one.

Every case above, with and without chunks, and the host death with the request set, passes: after the fault, after the retry and after the takeover, the public answer holds nothing over a hidden Leg or Stay, the Owner's answer shows them hidden, and the Stay kind is kept. The store is never empty: it holds the old set, or the new set with some stale segments, and a successful Reprocess removes the stale ones by id, once, at the end.

| Case | Test | What it proves |
|---|---|---|
| A fault at the listing, an upsert (any chunk) or the delete | `AFaultAtAnyStoreCallOfAReprocessKeepsEveryHiddenItemAndTheKind` | the answers and the Owner's choices after the fault, the retry (a Process) and the takeover (a Reprocess) |
| A hide and a Stay kind written before **every** store call of a Reprocess | `AHideAndAStayKindMadeAtAnyStoreCallOfAReprocessSurviveIt` | the Owner's writes survive the run whenever they arrive (the lock makes it impossible; this is the second line) |
| A moved start, a hidden Leg over several chunks | `AMovedStartHidesTheNewLegAcrossChunksAndTheStaleIdGoesOnlyAtTheEnd` | the new Leg is hidden in every chunk; one delete call, after the last upsert |
| A failure in a later chunk | `AFailureInALaterChunkLeavesTheStaleIdsInPlaceAndNothingIsDeleted` | nothing deleted before the end |
| A Reprocess run again after a death | `AReprocessRunTwiceAfterAHostDeathChangesNothingTheSecondTime` | safe to repeat: nothing was purged and no Owner field overwritten |
| An unreadable old-shape document | `AnUnreadableDocumentIsRemovedByIdAndOneWithTheIdOfANewSegmentIsReplaced`, the `RefreshDerived` contract tests | listed, replaced or removed, the flag fails closed |
| A loss | `ALossIsRefusedBeforeAnythingIsWrittenAndConfirmedItGoesAhead` | the confirmation is asked before any write |
| Segments older than the oldest GPS fix, one straddling it, one after the newest | `ASegmentOutsideTheRangeTheRunCoveredSurvivesWithWhatTheOwnerSet`, `TheLossCountAndTheRemovedCountLeaveOutWhatLiesOutsideTheRange` | they survive with their hide, kind and place; the in-range stale ids still go, once; the loss and `Removed` counts ignore them |
| A document with no readable start and end | `AVisibleDocumentWithNoReadableSpanIsDeletedWithoutAWarning`, `AHiddenDocumentWithNoReadableSpanIsCountedRefusedUnconfirmedAndDeletedConfirmed`, `ASpanlessDocumentWithAnOwnerChoiceOfAnyIdShapeIsCountedRefusedUnconfirmedAndDeletedConfirmed`, `AHiddenSpanlessDocumentSurvivesAFaultAtTheDeleteAndGoesOnTheRetryAndTheTakeoverWithTheSameAnswers`, `AfterAConfirmedReprocessTheReplacementLegIsPublicBesideNothingHidden`, `ASpanlessDocumentWithTheIdOfANewSegmentIsReplacedNotDuplicated`, `ADocumentWithNoReadableSpanIsKeptWhenThereIsNoGpsFixAtAll` | deleted with a range (Navin, 2026-12-20), counted in the loss warning if it carries an Owner choice, whatever its id; kept with no GPS fix; while it is stored the reads fail and show nothing |
| A document with one readable time | `ADocumentWithOneReadableBoundIsJudgedByThatBound`, `AReadableSpanOutsideTheRangeSurvivesWhileOneWithNoSpanGoes` | judged by that time: inside the range deleted, before the oldest GPS fix or after the pinned end kept |
| A hide or Stay kind during the final delete | `AHideIsRefusedBusyAtTheFinalDeleteOfAReprocess` | refused Busy while the run holds the lock, up to and including the delete |

One case stays open and is by design: a hide made while a Reprocess runs on a stored segment whose id the Reprocess then stops producing is removed with that segment at the end (the new segments over it were hidden only by the start-of-run listing). The run lock refuses the hide, so this needs the lock to fail.

## 4. History: how the old-code run was made

A throwaway git worktree of `10d1ca23` outside this repository, with one added test file (not kept, nothing committed from it). Differences from the new matrix, all forced by the old API:
- a small fault wrapper over `InMemorySegmentStore` that implements the old `ISegmentStore` (it also faults between `DeleteAllAsync` and the upsert);
- the processor, the public source and the Owner's answer are built directly, not through the shared rig;
- the scenario has no stale segments (the old purge removes everything anyway);
- the retry is a plain Process and the takeover is a Reprocess run straight after the fault with no confirmation, instead of going through the run record.
