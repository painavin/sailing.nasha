/*
 * Module Name
 *
 *      DelayCtl.tsx
 *
 * Abstract
 *
 *      The public delay row: a slider from Off (00:00) to 72:00 and a field
 *      that shows and accepts the same time as hh:mm.
 *
 * Author
 *
 *      Navin Pai
 *
 */
// Both save through the page's one save path (ETag, audit-first); 00:00
// switches the public privacy rules off, so the server asks first.
import { useEffect, useRef, useState } from 'react';
import {
  DELAY_MAX_MINUTES,
  DELAY_MESSAGE,
  DELAY_STEP_MINUTES,
  formatClock,
  parseClock,
  RULES_OFF_NOTICE,
  sliderOf,
  spokenClock,
} from './delay-clock';
import { isEditable, numberOf } from './model';
import type { CtlProps } from './controls';
import { field, idOf } from './ui';

export function DelayCtl({ setting, model }: CtlProps) {
  const value = numberOf(setting.value);
  const [draft, setDraft] = useState(formatClock(value));
  // The saved value changed (a save, a reload): show it.
  const [seen, setSeen] = useState(value);
  if (seen !== value) {
    setSeen(value);
    setDraft(formatClock(value));
  }
  const timer = useRef(0);
  useEffect(
    () => () => {
      window.clearTimeout(timer.current);
    },
    [],
  );
  const editable = isEditable(setting);
  const status = model.status[setting.key];
  const problem = status?.state === 'error';
  const typed = parseClock(draft);
  const commit = (text: string) => {
    const minutes = parseClock(text);
    if (minutes === null) {
      model.invalid(setting.key, DELAY_MESSAGE);
      return;
    }
    if (minutes !== value) {
      model.save(setting, minutes);
    }
  };
  const base = idOf(setting.key, 'input');
  return (
    <div className="flex w-full max-w-xl flex-col gap-2">
      <div className="flex items-center gap-3">
        <input
          id={base}
          type="text"
          inputMode="numeric"
          autoComplete="off"
          aria-label={`${setting.label} as hours and minutes`}
          aria-describedby={
            problem
              ? `${idOf(setting.key, 'help')} ${idOf(setting.key, 'status')}`
              : idOf(setting.key, 'help')
          }
          aria-invalid={problem || undefined}
          disabled={!editable}
          value={draft}
          onChange={(event) => {
            setDraft(event.target.value);
          }}
          onBlur={() => {
            if (draft !== formatClock(value)) {
              commit(draft);
            }
          }}
          onKeyDown={(event) => {
            if (event.key === 'Enter') {
              event.currentTarget.blur();
            }
            if (event.key === 'Escape') {
              setDraft(formatClock(value));
              model.clear(setting.key);
            }
          }}
          className={`${field} w-24 text-center tabular-nums`}
        />
        <input
          type="range"
          min={0}
          max={DELAY_MAX_MINUTES}
          step={DELAY_STEP_MINUTES}
          value={sliderOf(draft)}
          disabled={!editable}
          aria-labelledby={idOf(setting.key, 'label')}
          aria-describedby={idOf(setting.key, 'help')}
          aria-valuetext={typed === null ? undefined : spokenClock(typed)}
          onChange={(event) => {
            const text = formatClock(Number(event.target.value));
            setDraft(text);
            window.clearTimeout(timer.current);
            timer.current = window.setTimeout(() => {
              commit(text);
            }, 600);
          }}
          className="min-w-0 flex-1 accent-teal-700 dark:accent-teal-300"
        />
      </div>
      <div
        className="flex justify-between pl-[calc(6rem+0.75rem)] text-xs text-ink-muted"
        aria-hidden="true"
      >
        <span>Off</span>
        <span>72:00</span>
      </div>
      <output
        htmlFor={base}
        className="text-sm text-ink-muted"
        id={idOf(setting.key, 'readout')}
      >
        {typed === null ? '' : spokenClock(typed)}
      </output>
      <div role="status" id={idOf(setting.key, 'notice')}>
        {value === 0 ? (
          <p className="rounded-md border border-amber-700 bg-amber-50 p-2 text-sm font-semibold text-amber-950 dark:border-amber-300 dark:bg-amber-950/40 dark:text-amber-100">
            {RULES_OFF_NOTICE}
          </p>
        ) : null}
      </div>
    </div>
  );
}
