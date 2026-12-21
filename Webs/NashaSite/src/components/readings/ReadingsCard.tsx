/*
 * Module Name
 *
 *      ReadingsCard.tsx
 *
 * Reference
 *
 *      docs/architecture/readings/readings.md section 7
 *
 * Abstract
 *
 *      The "Boat readings" card on the Stats page: one row per series with
 *      its latest value and how old it is, drawn from GET /api/readings after
 *      the page loads (the page is static, so no value is built into it). A
 *      role adds the Add reading button, the correction icon, and for the
 *      Owner the Add a meter button and each row's menu.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import { useEffect, useId, useRef, useState } from 'react';
import { PopupMenu } from '../ui/PopupMenu';
import { AddReadingDialog } from './AddReadingDialog';
import { ReadingsDialog } from './ReadingsDialog';
import { SeriesDialog } from './SeriesDialog';
import {
  correctLatest,
  deleteSeries,
  fetchBoatTimeZone,
  fetchReadings,
  fetchRoles,
  NO_ROLES,
  type CallerRoles,
  type ReadingsAnswer,
  type SeriesRow,
} from './readings-api';
import {
  addReadingLabel,
  audienceLabel,
  correctionLabel,
  counters,
  groupByCategory,
  runsLine,
  formatValue,
  isQuiet,
  numberOf,
  parseReading,
  READINGS_EMPTY,
  READINGS_EMPTY_OWNER,
  READINGS_FAILED,
  READINGS_LOADING,
  sourceAge,
  valueWithUnit,
} from './readings-model';
import { BUTTON, ERROR_NOTE, FIELD, PRIMARY } from './readings-ui';

type State =
  | { phase: 'loading' }
  | { phase: 'failed' }
  | { phase: 'ready'; answer: ReadingsAnswer };

type Dialog =
  | { kind: 'none' }
  | { kind: 'add'; seriesId?: string }
  | { kind: 'meter'; editing?: SeriesRow }
  | { kind: 'delete'; row: SeriesRow };

const BOAT_REPLACES = 'The boat will replace this at its next update.';
const ICON_BOX =
  'grid size-9 place-items-center rounded-xl border border-line bg-surface text-ink hover:border-ink hover:bg-page focus-visible:outline-3 focus-visible:outline-offset-2 focus-visible:outline-accent disabled:cursor-wait disabled:opacity-60';

function Pencil() {
  return (
    <svg
      viewBox="0 0 24 24"
      width="18"
      height="18"
      fill="none"
      stroke="currentColor"
      strokeWidth="2"
      strokeLinecap="round"
      strokeLinejoin="round"
      aria-hidden="true"
      focusable="false"
    >
      <path d="M4 20h4L19 9l-4-4L4 16v4Z" />
      <path d="M13.5 6.5l4 4" />
    </svg>
  );
}

function Dots() {
  return (
    <svg
      viewBox="0 0 24 24"
      width="18"
      height="18"
      fill="currentColor"
      aria-hidden="true"
      focusable="false"
    >
      <circle cx="5" cy="12" r="1.8" />
      <circle cx="12" cy="12" r="1.8" />
      <circle cx="19" cy="12" r="1.8" />
    </svg>
  );
}

// Who may correct this row's latest value: an Editor a manual one, the Owner
// any. The server checks again.
export function canCorrect(row: SeriesRow, roles: CallerRoles): boolean {
  if (numberOf(row.value) === null) {
    return false;
  }
  return roles.owner || (roles.editor && row.source === 'Manual');
}

function CorrectionBox({
  row,
  onSaved,
  onCancel,
}: {
  row: SeriesRow;
  onSaved: (row: SeriesRow) => void;
  onCancel: () => void;
}) {
  const inputId = useId();
  const ref = useRef<HTMLInputElement>(null);
  const [text, setText] = useState(
    formatValue(numberOf(row.value) ?? 0).replaceAll(',', ''),
  );
  const [error, setError] = useState<string | undefined>();
  const [busy, setBusy] = useState(false);
  useEffect(() => {
    ref.current?.focus();
    ref.current?.select();
  }, []);
  const save = async () => {
    const value = parseReading(text);
    if (value === null) {
      setError('Type the reading as a number, for example 1340.5.');
      return;
    }
    setBusy(true);
    const outcome = await correctLatest(row.id, value);
    setBusy(false);
    if (outcome.ok) {
      onSaved(outcome.data);
    } else {
      setError(outcome.errors.value?.[0] ?? outcome.message);
    }
  };
  return (
    <form
      className="flex flex-wrap items-center gap-2"
      noValidate
      onSubmit={(event) => {
        event.preventDefault();
        void save();
      }}
      onKeyDown={(event) => {
        if (event.key === 'Escape') {
          event.stopPropagation();
          onCancel();
        }
      }}
    >
      <label htmlFor={inputId} className="sr-only">
        {row.kind === 'Event'
          ? `Corrected length of the last ${row.name} run (seconds)`
          : `Corrected value for ${row.name} (${row.unit})`}
      </label>
      <input
        id={inputId}
        ref={ref}
        type="text"
        inputMode="decimal"
        autoComplete="off"
        className={`${FIELD} w-32 tabular-nums`}
        value={text}
        aria-invalid={error === undefined ? undefined : true}
        aria-describedby={error === undefined ? undefined : `${inputId}-error`}
        onChange={(event) => {
          setText(event.target.value);
        }}
      />
      <span className="text-sm text-ink-muted">{row.unit}</span>
      <button type="submit" className={PRIMARY} disabled={busy}>
        {busy ? 'Saving…' : 'Save'}
      </button>
      <button type="button" className={BUTTON} onClick={onCancel}>
        Cancel
      </button>
      {error !== undefined && (
        <p
          id={`${inputId}-error`}
          role="alert"
          className={`${ERROR_NOTE} w-full`}
        >
          {error}
        </p>
      )}
    </form>
  );
}

function ConfirmDelete({
  row,
  onClose,
  onDeleted,
}: {
  row: SeriesRow;
  onClose: () => void;
  onDeleted: () => void;
}) {
  const [busy, setBusy] = useState(false);
  const [failure, setFailure] = useState<string | undefined>();
  const confirm = async () => {
    setBusy(true);
    const outcome = await deleteSeries(row.id);
    setBusy(false);
    if (outcome.ok) {
      onDeleted();
    } else {
      setFailure(outcome.message);
    }
  };
  return (
    <ReadingsDialog title="Delete the meter" onClose={onClose}>
      <p className="mb-4 text-sm">
        {`Delete ${row.name} and every reading kept for it? This cannot be undone.`}
      </p>
      {failure !== undefined && (
        <p role="alert" className={`${ERROR_NOTE} mb-4`}>
          {failure}
        </p>
      )}
      <div className="flex flex-wrap justify-end gap-2">
        <button type="button" className={BUTTON} onClick={onClose}>
          Cancel
        </button>
        <button
          type="button"
          className={PRIMARY}
          disabled={busy}
          onClick={() => {
            void confirm();
          }}
        >
          {busy ? 'Deleting…' : 'Delete'}
        </button>
      </div>
    </ReadingsDialog>
  );
}

function Plus() {
  return (
    <svg
      viewBox="0 0 24 24"
      width="18"
      height="18"
      fill="none"
      stroke="currentColor"
      strokeWidth="2"
      strokeLinecap="round"
      aria-hidden="true"
      focusable="false"
    >
      <path d="M12 5v14M5 12h14" />
    </svg>
  );
}

function Tile({
  row,
  roles,
  now,
  editing,
  onEdit,
  onAdd,
  onCancel,
  onSaved,
  onMenu,
}: {
  row: SeriesRow;
  roles: CallerRoles;
  now: number;
  editing: boolean;
  onEdit: () => void;
  onAdd: () => void;
  onCancel: () => void;
  onSaved: (row: SeriesRow) => void;
  onMenu: (pick: 'edit' | 'delete') => void;
}) {
  const quiet = isQuiet(row, now);
  const fromBoat = row.source !== 'Manual';
  return (
    <li
      className="flex flex-col gap-2 rounded-2xl border border-line bg-surface p-5"
      data-series={row.id}
    >
      <div className="flex items-start justify-between gap-2">
        <div className="min-w-0">
          <p className="font-semibold">{row.name}</p>
          {(roles.editor || roles.owner) && row.audience != null && (
            <p className="text-xs text-ink-muted">
              {audienceLabel(row.audience)}
            </p>
          )}
        </div>
        {roles.owner && (
          <PopupMenu
            idPrefix={`series-${row.id}`}
            menuLabel={`${row.name} meter`}
            buttonChildren={<Dots />}
            buttonClassName={ICON_BOX}
            buttonLabel={`Change the ${row.name} meter`}
            buttonTitle={`Change the ${row.name} meter`}
            wrapClassName="relative"
            menuClassName="absolute right-0 top-[calc(100%+0.3rem)] z-20 m-0 w-48 list-none rounded-xl border border-line bg-surface p-1 shadow-lg"
            itemClassName="flex min-h-11 w-full items-center rounded-lg border-0 bg-transparent px-3 text-left text-sm font-semibold text-ink hover:bg-page focus-visible:outline-3 focus-visible:-outline-offset-2 focus-visible:outline-accent"
            items={[
              { key: 'edit', content: 'Edit the meter' },
              { key: 'delete', content: 'Delete the meter' },
            ]}
            onPick={(key) => {
              onMenu(key === 'delete' ? 'delete' : 'edit');
            }}
          />
        )}
      </div>
      {editing ? (
        <div className="flex flex-col gap-1">
          <CorrectionBox row={row} onSaved={onSaved} onCancel={onCancel} />
          {fromBoat && (
            <p className="text-xs text-ink-muted">{BOAT_REPLACES}</p>
          )}
        </div>
      ) : (
        <>
          <p className="text-3xl font-bold tabular-nums">
            {valueWithUnit(row)}
          </p>
          {runsLine(row) !== null && (
            <p className="text-sm text-ink-muted">{runsLine(row)}</p>
          )}
          <p
            className={
              quiet
                ? 'text-sm font-semibold text-amber-900 dark:text-amber-200'
                : 'text-sm text-ink-muted'
            }
          >
            {quiet && <span aria-hidden="true">⚠ </span>}
            {quiet && <span className="sr-only">Not read for a while: </span>}
            {sourceAge(row, now)}
          </p>
          {(roles.editor || canCorrect(row, roles)) && (
            <div className="mt-1 flex gap-2">
              {roles.editor && (
                <button
                  type="button"
                  className={ICON_BOX}
                  aria-label={addReadingLabel(row.name)}
                  title={addReadingLabel(row.name)}
                  onClick={onAdd}
                >
                  <Plus />
                </button>
              )}
              {canCorrect(row, roles) && (
                <button
                  type="button"
                  className={ICON_BOX}
                  aria-label={correctionLabel(row.name)}
                  title={correctionLabel(row.name)}
                  onClick={onEdit}
                >
                  <Pencil />
                </button>
              )}
            </div>
          )}
        </>
      )}
    </li>
  );
}

export default function ReadingsCard() {
  const [state, setState] = useState<State>({ phase: 'loading' });
  const [roles, setRoles] = useState<CallerRoles>(NO_ROLES);
  const [timeZone, setTimeZone] = useState('America/New_York');
  const [dialog, setDialog] = useState<Dialog>({ kind: 'none' });
  const [correcting, setCorrecting] = useState<string | null>(null);
  const headingId = useId();

  // Each pass asks for the readings, who is signed in and the boat's zone; a
  // save or a retry only raises `pass`.
  const [pass, setPass] = useState(0);
  const [now, setNow] = useState(() => Date.now());

  useEffect(() => {
    const controller = new AbortController();
    void (async () => {
      const [outcome, found] = await Promise.all([
        fetchReadings(controller.signal),
        fetchRoles(),
      ]);
      if (controller.signal.aborted) {
        return;
      }
      setRoles(found);
      setNow(Date.now());
      setState(
        outcome.ok
          ? { phase: 'ready', answer: outcome.data }
          : { phase: 'failed' },
      );
      if (found.editor) {
        setTimeZone(await fetchBoatTimeZone());
      }
    })();
    return () => {
      controller.abort();
    };
  }, [pass]);

  const reload = () => {
    setDialog({ kind: 'none' });
    setCorrecting(null);
    setPass((current) => current + 1);
  };

  const rows: readonly SeriesRow[] =
    state.phase === 'ready' ? state.answer.series : [];
  const meters = counters(rows);
  return (
    <section
      aria-labelledby={headingId}
      data-readings-card
      className="rounded-2xl border border-line bg-surface p-6 text-ink sm:p-8"
    >
      <div className="flex flex-wrap items-center justify-between gap-3">
        <h2 id={headingId} className="text-2xl font-bold">
          On board today
        </h2>
        {state.phase === 'ready' && (
          <div className="flex flex-wrap gap-2">
            {roles.owner && (
              <button
                type="button"
                className={BUTTON}
                onClick={() => {
                  setDialog({ kind: 'meter' });
                }}
              >
                Add a meter
              </button>
            )}
          </div>
        )}
      </div>
      {state.phase === 'loading' && (
        <p role="status" className="mt-4 text-ink-muted">
          {READINGS_LOADING}
        </p>
      )}
      {state.phase === 'failed' && (
        <div className="mt-4 flex flex-wrap items-center gap-3">
          <p role="alert" className={ERROR_NOTE}>
            {READINGS_FAILED}
          </p>
          <button
            type="button"
            className={BUTTON}
            onClick={() => {
              setState({ phase: 'loading' });
              setPass((current) => current + 1);
            }}
          >
            Try again
          </button>
        </div>
      )}
      {state.phase === 'ready' && rows.length === 0 && (
        <p className="mt-4 text-ink-muted">
          {roles.owner ? READINGS_EMPTY_OWNER : READINGS_EMPTY}
        </p>
      )}
      {state.phase === 'ready' &&
        groupByCategory(rows).map((group) => (
          <div
            key={group.category}
            className="mt-6"
            data-category={group.category}
          >
            <h3 className="mb-3 text-lg font-semibold">{group.category}</h3>
            <ul className="grid gap-4 sm:grid-cols-2 lg:grid-cols-3">
              {group.rows.map((row) => (
                <Tile
                  key={row.id}
                  row={row}
                  roles={roles}
                  now={now}
                  editing={correcting === row.id}
                  onEdit={() => {
                    setCorrecting(row.id);
                  }}
                  onAdd={() => {
                    setDialog({ kind: 'add', seriesId: row.id });
                  }}
                  onCancel={() => {
                    setCorrecting(null);
                  }}
                  onSaved={reload}
                  onMenu={(pick) => {
                    setDialog(
                      pick === 'delete'
                        ? { kind: 'delete', row }
                        : { kind: 'meter', editing: row },
                    );
                  }}
                />
              ))}
            </ul>
          </div>
        ))}
      {dialog.kind === 'add' && (
        <AddReadingDialog
          series={meters}
          {...(dialog.seriesId === undefined
            ? {}
            : { initialId: dialog.seriesId })}
          timeZone={timeZone}
          {...(roles.owner
            ? {
                onAddMeter: () => {
                  setDialog({ kind: 'meter' });
                },
              }
            : {})}
          onClose={() => {
            setDialog({ kind: 'none' });
          }}
          onSaved={reload}
        />
      )}
      {dialog.kind === 'meter' && (
        <SeriesDialog
          {...(dialog.editing === undefined ? {} : { editing: dialog.editing })}
          seenPaths={
            state.phase === 'ready' ? (state.answer.seenPaths ?? []) : []
          }
          onClose={() => {
            setDialog({ kind: 'none' });
          }}
          onSaved={reload}
        />
      )}
      {dialog.kind === 'delete' && (
        <ConfirmDelete
          row={dialog.row}
          onClose={() => {
            setDialog({ kind: 'none' });
          }}
          onDeleted={reload}
        />
      )}
    </section>
  );
}
