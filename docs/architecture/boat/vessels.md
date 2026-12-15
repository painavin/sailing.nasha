# Vessels

> Feature: [Vessels and sale](../../features.md#vessels-and-sale).
> Last updated: 2026-12-15. Every record belongs to a vessel; there are two today. The Signal K replay simulator is planned, not built.

Code: `Libs/NashaLib/Common/Domain/Vessels.cs`.

## 1. Vessel ids

- `nasha` is the real boat; `sim` is the simulated vessel. `Vessels.IsKnown` guards every route (an unknown `vesselId` is a 404), and `Vessels.ReadRole` is the least role that may see a vessel's records at all, before the area's own rule: `sim` needs Editor, so Crew never mistake simulator data for the real boat.
  - The simulator reports as a separate, always-Private vessel and its alarms are marked [SIM].
- Every record carries `vesselId` (the partition key in the logbook and people containers; a Cosmos-level boundary: [storage, data model](../common/storage.md)). A future boat, or friends' boats, can be added without a redesign; only one boat exists at launch.

## 2. Boat and personal content

Containers group records by owner on a sale: boat records (maintenance, equipment, documents, logs) go with the boat, personal content (blog, journal, recipes, crew, photos of the cats) stays with Navin and Shannon. The audit log goes over only as an export that replaces every person's object id with an alias or role; its original blobs are never handed over ([storage, blob storage](../common/storage.md#2-blob-storage-svnashastorage-keys-disabled-entra-only)). See the sale package in [export-and-backups](../common/export-and-backups.md).

## 3. Environments

Production only for now: every push to `main` that passes CI deploys; Bicep changes deploy only after Navin approves. Nothing blocks a test environment later: the Bicep derives every name from an `environment` parameter. Local development uses a local store and never production data ([security, environments](../common/security.md#4-environments-and-data-separation)). Simulator traffic uses the `sim` vessel.

## 4. The simulator (planned)

A simulator that replays recorded Signal K data into the `sim` vessel so alarms, passage building, commands and cameras can be tested without the boat. Not built.
