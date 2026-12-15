# Export and backups

> Feature: [Export and backups](../../features.md#export-and-backups).
> Last updated: 2026-12-15. Built: the settings export and import and the Cosmos backup policy. Planned: the data export, printable documents and the off-Azure copy.

Code: `Libs/NashaLib/Settings/SettingsTransfer.cs` (settings), `Infra/modules/cosmos.bicep` (backup), `Infra/modules/storage.bicep` (the audit container's immutability).

## 1. Backups

- **Cosmos DB** uses the 7-day continuous backup tier (`backupPolicy` in `cosmos.bicep`): no backup-storage charge and self-service point-in-time restore. It cannot be reverted to periodic. A restore must be tested, not assumed.
- **Blob Storage** holds the media, the raw GPS fix payloads (write-once by code), the basemap files and the audit log. The audit container has a time-based immutability policy with protected append writes, left unlocked while the code is young (a locked policy cannot be shortened; locking it and its retention are Navin's call).
- **Planned: a regular automatic export to storage the Owner controls outside Azure**, so the boat's history never depends on one cloud account. Who receives it and where it is stored is an open question ([features, open questions](../../features.md#open-questions)).

## 2. Export everything (planned)

Data and files in open formats: JSON, CSV, **GPX for tracks** and the original files. The settings export below is the part built so far. A GPX writer for the stored Legs does not exist yet.

## 3. Printable documents (planned)

A **season logbook** (PDF) and a **history package for a sale** (a PDF summary plus attachments) for a buyer or surveyor. On a sale only the boat's records go (see [vessels, boat and personal content](../boat/vessels.md#2-boat-and-personal-content)); the audit log goes only as an export with person ids replaced by aliases or roles.

## 4. Settings export and import (built)

`NashaApp settings export` and `import` move the Owner's settings through a JSON file; the file format, the dry run with a diff, the refusal of the whole file on one error and the rule that import writes only the keys in the file are in [settings, export and import](../settings/settings.md#11-export-and-import). The file holds personal data (privacy zones) and must not be committed.
