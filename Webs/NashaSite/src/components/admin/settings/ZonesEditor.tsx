// The privacy-zone list editor (S4): add, change or remove a zone. The server asks for confirmation when a change can make
// positions public; its answer shows under the row, with the zones concerned named here (names only, never coordinates in a log).
import { useState } from 'react';
import type { CtlProps } from './controls';
import { Icon } from './icons';
import { asZones, isEditable, zoneProblem, zoneRisk, type Json, type Zone } from './model';
import { button, field, idOf } from './ui';

interface Draft {
  name: string;
  lat: string;
  lon: string;
  radius: string;
}

const EMPTY: Draft = { name: '', lat: '', lon: '', radius: '25' };

function draftOf(zone: Zone): Draft {
  return {
    name: zone.name,
    lat: String(zone.lat),
    lon: String(zone.lon),
    radius: String(zone.radiusNm),
  };
}

function zoneOf(draft: Draft): Zone {
  const number = (text: string) => (text.trim() === '' ? Number.NaN : Number(text));
  return {
    name: draft.name.trim(),
    lat: number(draft.lat),
    lon: number(draft.lon),
    radiusNm: number(draft.radius),
  };
}

export function ZonesEditor({ setting, model }: CtlProps) {
  const zones = asZones(setting.value);
  const editable = isEditable(setting);
  // null: closed; -1: adding; otherwise the index being changed.
  const [editing, setEditing] = useState<number | null>(null);
  const [draft, setDraft] = useState<Draft>(EMPTY);
  const [problem, setProblem] = useState<string | null>(null);
  const status = model.status[setting.key];
  const pending =
    status?.state === 'confirm' && status.pending && 'value' in status.pending
      ? asZones(status.pending.value)
      : null;
  const risk = pending ? zoneRisk(zones, pending) : null;

  const open = (index: number) => {
    setEditing(index);
    setDraft(
      index === -1 ? EMPTY : draftOf(zones[index] ?? { name: '', lat: 0, lon: 0, radiusNm: 25 }),
    );
    setProblem(null);
  };

  const submit = () => {
    const zone = zoneOf(draft);
    const others = zones.filter((_, index) => index !== editing);
    const found = zoneProblem(zone, others);
    if (found !== null) {
      setProblem(found);
      return;
    }
    const next =
      editing === -1
        ? [...zones, zone]
        : zones.map((existing, index) => (index === editing ? zone : existing));
    setEditing(null);
    model.save(setting, next as unknown as Json);
  };

  const set = (part: keyof Draft) => (event: { target: { value: string } }) => {
    setDraft({ ...draft, [part]: event.target.value });
  };
  const inputId = (part: string) => idOf(setting.key, `zone-${part}`);

  return (
    <div className="w-full">
      {zones.length === 0 ? <p className="text-sm text-ink-muted">No privacy zones yet.</p> : null}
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
                    zones.filter((_, other) => other !== index) as unknown as Json,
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
          {risk.removed.length > 0 ? `Removed: ${risk.removed.join(', ')}. ` : ''}
          {risk.shrunk.length > 0 ? `Moved or smaller: ${risk.shrunk.join(', ')}.` : ''}
        </p>
      ) : null}
      {editing === null ? (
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
      ) : (
        <form
          className="mt-3 grid gap-3 rounded-md border border-line p-3 sm:grid-cols-2"
          onSubmit={(event) => {
            event.preventDefault();
            submit();
          }}
        >
          <div className="flex flex-col gap-1">
            <label htmlFor={inputId('name')} className="text-sm font-semibold">
              Name
            </label>
            <input
              id={inputId('name')}
              type="text"
              value={draft.name}
              onChange={set('name')}
              maxLength={60}
              className={field}
            />
          </div>
          <div className="flex flex-col gap-1">
            <label htmlFor={inputId('radius')} className="text-sm font-semibold">
              Radius (nautical miles)
            </label>
            <input
              id={inputId('radius')}
              type="text"
              inputMode="decimal"
              value={draft.radius}
              onChange={set('radius')}
              className={field}
            />
          </div>
          <div className="flex flex-col gap-1">
            <label htmlFor={inputId('lat')} className="text-sm font-semibold">
              Latitude (-90 to 90)
            </label>
            <input
              id={inputId('lat')}
              type="text"
              inputMode="decimal"
              value={draft.lat}
              onChange={set('lat')}
              className={field}
              autoComplete="off"
            />
          </div>
          <div className="flex flex-col gap-1">
            <label htmlFor={inputId('lon')} className="text-sm font-semibold">
              Longitude (-180 to 180)
            </label>
            <input
              id={inputId('lon')}
              type="text"
              inputMode="decimal"
              value={draft.lon}
              onChange={set('lon')}
              className={field}
              autoComplete="off"
            />
          </div>
          {problem ? (
            <p role="alert" className="font-semibold text-red-800 sm:col-span-2 dark:text-red-300">
              {problem}
            </p>
          ) : null}
          <div className="flex gap-2 sm:col-span-2">
            <button type="submit" className={button}>
              Save zone
            </button>
            <button
              type="button"
              className={button}
              onClick={() => {
                setEditing(null);
                setProblem(null);
              }}
            >
              Cancel
            </button>
          </div>
        </form>
      )}
    </div>
  );
}
