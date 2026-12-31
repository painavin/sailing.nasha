/*
 * Module Name
 *
 *      AddReadingDialog.tsx
 *
 * Reference
 *
 *      docs/architecture/readings/readings.md section 7
 *
 * Abstract
 *
 *      The Add reading dialog: choose a meter, type the reading (with its
 *      unit), say when, and save. Enter saves and Escape cancels. A value
 *      below the latest asks "Save anyway?" before it is sent.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import { useEffect, useId, useRef, useState, type SyntheticEvent } from 'react';
import { addReading, type SeriesRow } from './readings-api';
import {
  fromBoatInput,
  lastLine,
  numberOf,
  parseReading,
  toBoatInput,
} from './readings-model';
import {
  BUTTON,
  ERROR_NOTE,
  FIELD,
  FIELD_ERROR,
  HELP,
  LABEL,
  PRIMARY,
  WARNING_NOTE,
} from './readings-ui';
import { ReadingsDialog } from './ReadingsDialog';

export const LOWER_PROMPT = 'Lower than the last reading. Save anyway?';
export const BAD_VALUE = 'Type the reading as a number, for example 1340.5.';
export const BAD_WHEN = 'Choose the date and time of the reading.';

interface Props {
  // The series to choose from.
  series: readonly SeriesRow[];
  // Offer only the series this accepts; every series when left out.
  filter?: (row: SeriesRow) => boolean;
  // The one the dialog was opened from.
  initialId?: string;
  timeZone: string;
  // The Owner is offered "Add a meter" at the foot of the choice.
  onAddMeter?: () => void;
  onClose: () => void;
  onSaved: (row: SeriesRow) => void;
  now?: () => number;
}

export function AddReadingDialog(props: Props) {
  const { initialId, timeZone, onAddMeter, onClose, onSaved } = props;
  const series: readonly SeriesRow[] =
    props.filter === undefined
      ? props.series
      : props.series.filter(props.filter);
  const clock = props.now ?? Date.now;
  const [seriesId, setSeriesId] = useState(
    series.find((row) => row.id === initialId)?.id ?? series[0]?.id ?? '',
  );
  const [text, setText] = useState('');
  const [when, setWhen] = useState(() =>
    toBoatInput(new Date(clock()), timeZone),
  );
  const [confirmLower, setConfirmLower] = useState(false);
  const [busy, setBusy] = useState(false);
  const [valueError, setValueError] = useState<string | undefined>();
  const [whenError, setWhenError] = useState<string | undefined>();
  const [failure, setFailure] = useState<string | undefined>();
  const valueRef = useRef<HTMLInputElement>(null);
  const ids = useId();
  // The dialog is open by now (its effect runs first), so this focus holds.
  useEffect(() => {
    valueRef.current?.focus();
  }, []);
  const selected = series.find((row) => row.id === seriesId);

  const submit = async (event: SyntheticEvent) => {
    event.preventDefault();
    if (busy || selected === undefined) {
      return;
    }
    setFailure(undefined);
    const value = parseReading(text);
    const at = fromBoatInput(when, timeZone);
    setValueError(value === null ? BAD_VALUE : undefined);
    setWhenError(at === null ? BAD_WHEN : undefined);
    if (value === null || at === null) {
      return;
    }
    const latest = numberOf(selected.value);
    if (
      selected.kind === 'Counter' &&
      latest !== null &&
      value < latest &&
      !confirmLower
    ) {
      setConfirmLower(true);
      return;
    }
    setBusy(true);
    const outcome = await addReading(selected.id, value, at, confirmLower);
    setBusy(false);
    if (outcome.ok) {
      onSaved(outcome.data);
      return;
    }
    if (outcome.errors.acceptLower !== undefined) {
      setConfirmLower(true);
      return;
    }
    setValueError(outcome.errors.value?.[0]);
    setWhenError(outcome.errors.at?.[0]);
    setFailure(outcome.message);
  };

  const describedBy = [
    `${ids}-last`,
    valueError === undefined ? null : `${ids}-value-error`,
  ]
    .filter((item) => item !== null)
    .join(' ');
  return (
    <ReadingsDialog title="Add a reading" onClose={onClose}>
      <form
        noValidate
        onSubmit={(event) => {
          void submit(event);
        }}
        className="flex flex-col gap-4"
      >
        <div>
          <label htmlFor={`${ids}-meter`} className={LABEL}>
            Meter
          </label>
          <select
            id={`${ids}-meter`}
            className={FIELD}
            value={seriesId}
            onChange={(event) => {
              setSeriesId(event.target.value);
              setConfirmLower(false);
            }}
          >
            {series.map((row) => (
              <option key={row.id} value={row.id}>
                {row.name}
              </option>
            ))}
          </select>
          {onAddMeter !== undefined && (
            <button
              type="button"
              className="mt-2 text-sm font-semibold text-accent underline underline-offset-2"
              onClick={onAddMeter}
            >
              Add a meter
            </button>
          )}
        </div>
        <div>
          <label htmlFor={`${ids}-value`} className={LABEL}>
            {selected === undefined
              ? 'Reading'
              : selected.kind === 'Event'
                ? 'Length (seconds)'
                : `Reading (${selected.unit})`}
          </label>
          <input
            id={`${ids}-value`}
            ref={valueRef}
            type="text"
            inputMode="decimal"
            autoComplete="off"
            className={FIELD}
            value={text}
            aria-describedby={describedBy}
            aria-invalid={valueError === undefined ? undefined : true}
            onChange={(event) => {
              setText(event.target.value);
              setConfirmLower(false);
            }}
          />
          <p id={`${ids}-last`} className={HELP}>
            {lastLine(selected, clock())}
          </p>
          {valueError !== undefined && (
            <p id={`${ids}-value-error`} className={FIELD_ERROR}>
              {valueError}
            </p>
          )}
        </div>
        <div>
          <label htmlFor={`${ids}-when`} className={LABEL}>
            {selected?.kind === 'Event'
              ? 'Started (boat time)'
              : 'When (boat time)'}
          </label>
          <input
            id={`${ids}-when`}
            type="datetime-local"
            className={FIELD}
            value={when}
            aria-invalid={whenError === undefined ? undefined : true}
            aria-describedby={
              whenError === undefined ? undefined : `${ids}-when-error`
            }
            onChange={(event) => {
              setWhen(event.target.value);
            }}
          />
          {whenError !== undefined && (
            <p id={`${ids}-when-error`} className={FIELD_ERROR}>
              {whenError}
            </p>
          )}
        </div>
        {confirmLower && (
          <p role="alert" className={WARNING_NOTE}>
            {LOWER_PROMPT}
          </p>
        )}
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
            {busy ? 'Saving…' : confirmLower ? 'Save anyway' : 'Save'}
          </button>
        </div>
      </form>
    </ReadingsDialog>
  );
}
