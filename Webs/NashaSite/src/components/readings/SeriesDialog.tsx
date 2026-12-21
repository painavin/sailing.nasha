/*
 * Module Name
 *
 *      SeriesDialog.tsx
 *
 * Reference
 *
 *      docs/architecture/readings/readings.md section 7
 *
 * Abstract
 *
 *      The Owner's "Add a meter" dialog, also used to edit one: name, unit,
 *      the kind (counter only) and an optional feed from the boat, chosen
 *      from the paths the boat has sent.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import { useEffect, useId, useRef, useState, type SyntheticEvent } from 'react';
import { saveSeries, type SeriesRow } from './readings-api';
import {
  AUDIENCES,
  AUDIENCE_HELP,
  CATEGORIES,
  KINDS,
  KIND_HELP,
  newSeriesId,
  type Audience,
  type Category,
  type Kind,
} from './readings-model';
import {
  BUTTON,
  ERROR_NOTE,
  FIELD,
  FIELD_ERROR,
  HELP,
  LABEL,
  PRIMARY,
} from './readings-ui';
import { ReadingsDialog } from './ReadingsDialog';

export const NAME_REQUIRED = 'Give the meter a name.';
export const UNIT_REQUIRED = 'Give the unit, for example h.';
export const SCALE_BAD =
  'The scale must be a number other than 0, and the offset a number.';

interface Props {
  // Absent: a new meter.
  editing?: SeriesRow;
  seenPaths: readonly string[];
  onClose: () => void;
  onSaved: (row: SeriesRow) => void;
}

export function SeriesDialog({ editing, seenPaths, onClose, onSaved }: Props) {
  const ids = useId();
  const nameRef = useRef<HTMLInputElement>(null);
  const [name, setName] = useState(editing?.name ?? '');
  const [unit, setUnit] = useState(editing?.unit ?? '');
  const [kind, setKind] = useState<Kind>(editing?.kind ?? 'Counter');
  const [category, setCategory] = useState<Category>(
    editing?.category ?? 'Other',
  );
  const [audience, setAudience] = useState<Audience>(
    editing?.audience ?? 'Crew',
  );
  const [fromBoat, setFromBoat] = useState(editing?.feed != null);
  const [path, setPath] = useState(editing?.feed?.path ?? '');
  const [scale, setScale] = useState(String(editing?.feed?.scale ?? 1));
  const [offset, setOffset] = useState(String(editing?.feed?.offset ?? 0));
  const [errors, setErrors] = useState<Record<string, string>>({});
  const [failure, setFailure] = useState<string | undefined>();
  const [busy, setBusy] = useState(false);
  useEffect(() => {
    nameRef.current?.focus();
  }, []);

  const submit = async (event: SyntheticEvent) => {
    event.preventDefault();
    if (busy) {
      return;
    }
    const found: Record<string, string> = {};
    if (name.trim() === '') {
      found.name = NAME_REQUIRED;
    }
    if (unit.trim() === '') {
      found.unit = UNIT_REQUIRED;
    }
    const scaleNumber = Number(scale);
    const offsetNumber = Number(offset);
    if (
      fromBoat &&
      (!Number.isFinite(scaleNumber) ||
        scaleNumber === 0 ||
        !Number.isFinite(offsetNumber) ||
        offset.trim() === '')
    ) {
      found['feed.scale'] = SCALE_BAD;
    }
    if (fromBoat && path.trim() === '') {
      found['feed.path'] = 'Choose or type the boat’s path.';
    }
    setErrors(found);
    setFailure(undefined);
    if (Object.keys(found).length > 0) {
      return;
    }
    setBusy(true);
    const outcome = await saveSeries(editing?.id ?? newSeriesId(), {
      name: name.trim(),
      unit: unit.trim(),
      category,
      audience,
      feed: fromBoat
        ? { path: path.trim(), scale: scaleNumber, offset: offsetNumber }
        : null,
      ...(editing === undefined ? { kind } : {}),
    });
    setBusy(false);
    if (outcome.ok) {
      onSaved(outcome.data);
      return;
    }
    const server: Record<string, string> = {};
    for (const [field, messages] of Object.entries(outcome.errors)) {
      if (messages[0] !== undefined) {
        server[field] = messages[0];
      }
    }
    setErrors(server);
    setFailure(outcome.message);
  };

  const error = (field: string) => errors[field];
  const invalid = (field: string) =>
    error(field) === undefined ? undefined : true;
  const described = (field: string) =>
    error(field) === undefined ? undefined : `${ids}-${field}-error`;
  const note = (field: string) =>
    error(field) === undefined ? null : (
      <p id={`${ids}-${field}-error`} className={FIELD_ERROR}>
        {error(field)}
      </p>
    );
  return (
    <ReadingsDialog
      title={editing === undefined ? 'Add a meter' : 'Edit the meter'}
      onClose={onClose}
    >
      <form
        noValidate
        onSubmit={(event) => {
          void submit(event);
        }}
        className="flex flex-col gap-4"
      >
        <div>
          <label htmlFor={`${ids}-name`} className={LABEL}>
            Name
          </label>
          <input
            id={`${ids}-name`}
            ref={nameRef}
            type="text"
            maxLength={60}
            autoComplete="off"
            className={FIELD}
            value={name}
            aria-invalid={invalid('name')}
            aria-describedby={described('name')}
            onChange={(event) => {
              setName(event.target.value);
            }}
          />
          {note('name')}
        </div>
        <div className="grid grid-cols-2 gap-3">
          <div>
            <label htmlFor={`${ids}-unit`} className={LABEL}>
              Unit
            </label>
            <input
              id={`${ids}-unit`}
              type="text"
              maxLength={10}
              autoComplete="off"
              className={FIELD}
              value={unit}
              aria-invalid={invalid('unit')}
              aria-describedby={described('unit')}
              onChange={(event) => {
                setUnit(event.target.value);
              }}
            />
            {note('unit')}
          </div>
          <div>
            <label htmlFor={`${ids}-kind`} className={LABEL}>
              Kind
            </label>
            <select
              id={`${ids}-kind`}
              className={FIELD}
              value={kind}
              disabled={editing !== undefined}
              onChange={(event) => {
                const picked =
                  KINDS.find((item) => item === event.target.value) ??
                  'Counter';
                setKind(picked);
                if (picked === 'Event') {
                  setUnit('s');
                  setFromBoat(false);
                }
              }}
            >
              {KINDS.map((item) => (
                <option key={item} value={item}>
                  {KIND_HELP[item]}
                </option>
              ))}
            </select>
          </div>
        </div>
        <div>
          <label htmlFor={`${ids}-category`} className={LABEL}>
            Category
          </label>
          <select
            id={`${ids}-category`}
            className={FIELD}
            value={category}
            onChange={(event) => {
              setCategory(
                CATEGORIES.find((item) => item === event.target.value) ??
                  'Other',
              );
            }}
          >
            {CATEGORIES.map((item) => (
              <option key={item} value={item}>
                {item}
              </option>
            ))}
          </select>
        </div>
        <div>
          <label htmlFor={`${ids}-audience`} className={LABEL}>
            Who sees this meter
          </label>
          <select
            id={`${ids}-audience`}
            className={FIELD}
            value={audience}
            onChange={(event) => {
              setAudience(
                AUDIENCES.find((item) => item === event.target.value) ?? 'Crew',
              );
            }}
          >
            {AUDIENCES.map((item) => (
              <option key={item} value={item}>
                {`${item}: ${AUDIENCE_HELP[item]}`}
              </option>
            ))}
          </select>
        </div>
        <fieldset className="flex flex-col gap-3 rounded-md border border-line p-3">
          <legend className="px-1 text-sm font-semibold">Feed</legend>
          <label className="flex items-start gap-2 text-sm">
            <input
              type="checkbox"
              className="mt-1 size-4"
              checked={fromBoat}
              onChange={(event) => {
                setFromBoat(event.target.checked);
              }}
            />
            <span>Feed from the boat</span>
          </label>
          {fromBoat && (
            <>
              <div>
                <label htmlFor={`${ids}-path`} className={LABEL}>
                  The boat’s path
                </label>
                <input
                  id={`${ids}-path`}
                  type="text"
                  list={`${ids}-seen`}
                  autoComplete="off"
                  className={FIELD}
                  value={path}
                  aria-invalid={invalid('feed.path')}
                  aria-describedby={described('feed.path')}
                  onChange={(event) => {
                    setPath(event.target.value);
                  }}
                />
                <datalist id={`${ids}-seen`}>
                  {seenPaths.map((seen) => (
                    <option key={seen} value={seen} />
                  ))}
                </datalist>
                {note('feed.path')}
                <p className={HELP}>
                  {seenPaths.length === 0
                    ? 'The boat has sent no other paths yet.'
                    : 'Paths the boat has sent are offered as you type.'}
                </p>
              </div>
              <div className="grid grid-cols-2 gap-3">
                <div>
                  <label htmlFor={`${ids}-scale`} className={LABEL}>
                    Scale
                  </label>
                  <input
                    id={`${ids}-scale`}
                    type="text"
                    inputMode="decimal"
                    className={FIELD}
                    value={scale}
                    aria-invalid={invalid('feed.scale')}
                    aria-describedby={described('feed.scale')}
                    onChange={(event) => {
                      setScale(event.target.value);
                    }}
                  />
                </div>
                <div>
                  <label htmlFor={`${ids}-offset`} className={LABEL}>
                    Offset
                  </label>
                  <input
                    id={`${ids}-offset`}
                    type="text"
                    inputMode="decimal"
                    className={FIELD}
                    value={offset}
                    onChange={(event) => {
                      setOffset(event.target.value);
                    }}
                  />
                </div>
              </div>
              {note('feed.scale')}
              <p className={HELP}>
                The boat sends SI units. Seconds to hours is a scale of
                0.000277778.
              </p>
            </>
          )}
        </fieldset>
        {failure !== undefined && (
          <p role="alert" className={ERROR_NOTE}>
            {failure}
          </p>
        )}
        <div className="flex flex-wrap justify-end gap-2">
          <button type="button" className={BUTTON} onClick={onClose}>
            Cancel
          </button>
          <button type="submit" className={PRIMARY} disabled={busy}>
            {busy ? 'Saving…' : 'Save'}
          </button>
        </div>
      </form>
    </ReadingsDialog>
  );
}
