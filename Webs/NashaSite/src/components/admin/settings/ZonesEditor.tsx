/*
 * Module Name
 *
 *      ZonesEditor.tsx
 *
 * Reference
 *
 *      docs/architecture/tracking/gps-fix-privacy.md section 6
 *
 * Abstract
 *
 *      The privacy-zone list editor: add, change or remove a zone. Add and Edit
 *      open a dialog with a map (ZoneDialog).
 *
 * Author
 *
 *      Navin Pai
 *
 */
// The server asks for confirmation when a change can make positions public; its
// answer shows under the row, with the zones concerned named here (names only,
// never coordinates in a log).
import { useState } from 'react';
import type { CtlProps } from './controls';
import { Icon } from './icons';
import {
  asZones,
  isEditable,
  ZONE_DEFAULT_RADIUS_NM,
  zoneRisk,
  type Json,
  type Zone,
} from './model';
import { button, idOf } from './ui';
import { draftOf, EMPTY_DRAFT } from './zone-draft';
import { ZoneDialog } from './ZoneDialog';

export function ZonesEditor({ setting, model }: CtlProps) {
  const zones = asZones(setting.value);
  const editable = isEditable(setting);
  // null: closed; -1: adding; otherwise the index being changed.
  const [editing, setEditing] = useState<number | null>(null);
  const status = model.status[setting.key];
  const pending =
    status?.state === 'confirm' && status.pending && 'value' in status.pending
      ? asZones(status.pending.value)
      : null;
  const risk = pending ? zoneRisk(zones, pending) : null;

  const open = (index: number) => {
    setEditing(index);
  };

  const save = (zone: Zone) => {
    const next =
      editing === -1
        ? [...zones, zone]
        : zones.map((existing, index) => (index === editing ? zone : existing));
    setEditing(null);
    model.save(setting, next as unknown as Json);
  };

  return (
    <div className="w-full">
      {zones.length === 0 ? (
        <p className="text-sm text-ink-muted">No privacy zones yet.</p>
      ) : null}
      <ul
        aria-labelledby={idOf(setting.key, 'label')}
        className="divide-y divide-line rounded-md border border-line"
      >
        {zones.map((zone, index) => (
          <li
            key={zone.name}
            className="flex flex-wrap items-center justify-between gap-2 px-3 py-2 text-sm"
          >
            <span>
              <span className="font-semibold" translate="no">
                {zone.name}
              </span>
              <span className="ml-2 text-ink-muted">
                {zone.lat}, {zone.lon} · {zone.radiusNm} nm
              </span>
            </span>
            <span className="flex gap-2">
              <button
                type="button"
                className={button}
                disabled={!editable}
                onClick={() => {
                  open(index);
                }}
              >
                Edit<span className="sr-only"> {zone.name}</span>
              </button>
              <button
                type="button"
                className={button}
                disabled={!editable}
                onClick={() => {
                  model.save(
                    setting,
                    zones.filter(
                      (_, other) => other !== index,
                    ) as unknown as Json,
                  );
                }}
              >
                Remove<span className="sr-only"> {zone.name}</span>
              </button>
            </span>
          </li>
        ))}
      </ul>
      {risk && (risk.removed.length > 0 || risk.shrunk.length > 0) ? (
        <p className="mt-2 text-sm text-amber-950 dark:text-amber-100">
          {risk.removed.length > 0
            ? `Removed: ${risk.removed.join(', ')}. `
            : ''}
          {risk.shrunk.length > 0
            ? `Moved or smaller: ${risk.shrunk.join(', ')}.`
            : ''}
        </p>
      ) : null}
      <button
        type="button"
        className={`${button} mt-3`}
        disabled={!editable || zones.length >= Number(setting.maxItems)}
        onClick={() => {
          open(-1);
        }}
      >
        <Icon name="plus" size={16} /> Add zone
      </button>
      {editing === null ? null : (
        <ZoneDialog
          title={editing === -1 ? 'Add privacy zone' : 'Edit privacy zone'}
          initial={
            editing === -1
              ? EMPTY_DRAFT
              : draftOf(
                  zones[editing] ?? {
                    name: '',
                    lat: 0,
                    lon: 0,
                    radiusNm: ZONE_DEFAULT_RADIUS_NM,
                  },
                )
          }
          startNearBrowser={editing === -1}
          others={zones.filter((_, index) => index !== editing)}
          onSave={save}
          onCancel={() => {
            setEditing(null);
          }}
        />
      )}
    </div>
  );
}
