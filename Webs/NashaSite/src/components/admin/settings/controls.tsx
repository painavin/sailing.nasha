/*
 * Module Name
 *
 *      controls.tsx
 *
 * Reference
 *
 *      docs/architecture/settings/settings.md
 *
 * Abstract
 *
 *      The row controls: one per setting type, saving through the callbacks the
 *      page passes in.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import { useEffect, useRef, useState, type ReactNode } from 'react';
import { Icon } from './icons';
import {
  asListItems,
  display,
  dateToInstant,
  instantToDate,
  isComingSoon,
  isEditable,
  numberOf,
  BOAT_TIME_ZONE_KEY,
  PROCESS_KEY,
  TEST_ALARM_KEY,
  sizeOf,
  type Json,
  type SettingView,
} from './model';
import type { RowStatus, SettingsModel } from './use-settings';
import { button, field, idOf } from './ui';
import { AlertPeopleCard } from './AlertPeopleCard';
import { RECIPIENTS_KEY } from './alert-people';
import { ConfirmPanel } from './ConfirmPanel';
import { DelayCtl } from './DelayCtl';
import { ProcessPositionsCtl } from './ProcessPositionsCtl';
import { TestAlarmCtl } from './TestAlarmCtl';
import { PeopleListCtl } from './PeopleList';
import { ZonesEditor } from './ZonesEditor';

export { button, idOf };

export const ENTRA_URL = 'https://entra.microsoft.com/';

export interface CtlProps {
  setting: SettingView;
  model: SettingsModel;
}

export function ComingSoon() {
  return (
    <span className="inline-flex items-center rounded-full border border-ink-muted/50 px-2 py-0.5 text-xs font-semibold whitespace-nowrap text-ink-muted">
      Coming soon
    </span>
  );
}

// The line under a run-time file choice: information, or a warning when nothing
// valid is chosen.
export function NoticeLine({ setting }: { setting: SettingView }) {
  const notice = setting.notice;
  if (!notice) {
    return null;
  }
  return (
    <p
      id={idOf(setting.key, 'notice')}
      className={
        notice.warning
          ? 'mt-1 rounded-md border border-amber-700 bg-amber-50 p-2 text-sm text-amber-950 dark:border-amber-300 dark:bg-amber-950/40 dark:text-amber-100'
          : 'mt-1 text-sm text-ink-muted'
      }
    >
      {notice.warning ? <span className="sr-only">Warning: </span> : null}
      {notice.text}
    </p>
  );
}

export function Switch(props: {
  checked: boolean;
  onChange: (next: boolean) => void;
  labelledBy: string;
  describedBy?: string;
  disabled?: boolean;
}) {
  const { checked, onChange, labelledBy, describedBy, disabled } = props;
  return (
    <button
      type="button"
      role="switch"
      aria-checked={checked}
      aria-labelledby={labelledBy}
      {...(describedBy ? { 'aria-describedby': describedBy } : {})}
      disabled={disabled}
      onClick={() => {
        onChange(!checked);
      }}
      className={`relative inline-flex h-6 w-10 shrink-0 items-center rounded-full border-2 transition-colors disabled:cursor-not-allowed disabled:opacity-60 motion-reduce:transition-none ${
        checked ? 'border-accent bg-accent' : 'border-ink-muted bg-transparent'
      }`}
    >
      <span
        aria-hidden="true"
        className={`absolute size-4 rounded-full transition-all motion-reduce:transition-none ${
          checked ? 'left-[18px] bg-page' : 'left-0.5 bg-ink-muted'
        }`}
      />
    </button>
  );
}

function hasProblem(status: RowStatus | undefined): boolean {
  return status?.state === 'error';
}

function TextCtl({ setting, model }: CtlProps) {
  const value = typeof setting.value === 'string' ? setting.value : '';
  const [draft, setDraft] = useState(value);
  // The saved value changed (a save, a reload): show it. Adjusting state while
  // rendering is React's own pattern for this.
  const [seen, setSeen] = useState(value);
  if (seen !== value) {
    setSeen(value);
    setDraft(value);
  }
  const status = model.status[setting.key];
  const editable = isEditable(setting);
  const common = {
    id: idOf(setting.key, 'input'),
    'aria-labelledby': idOf(setting.key, 'label'),
    'aria-describedby': hasProblem(status)
      ? `${idOf(setting.key, 'help')} ${idOf(setting.key, 'status')}`
      : idOf(setting.key, 'help'),
    'aria-invalid': hasProblem(status) || undefined,
    disabled: !editable,
    value: draft,
    maxLength: Number(setting.maxLength),
    onChange: (event: { target: { value: string } }) => {
      setDraft(event.target.value);
    },
    onBlur: () => {
      if (draft !== value) {
        model.save(setting, draft);
      }
    },
  };
  return setting.type === 'text' && Number(setting.maxLength) > 120 ? (
    <textarea
      {...common}
      rows={3}
      className={`${field} w-full`}
      onKeyDown={(event) => {
        if (event.key === 'Escape') {
          setDraft(value);
        }
      }}
    />
  ) : (
    <input
      {...common}
      type="text"
      className={`${field} w-full sm:w-64`}
      onKeyDown={(event) => {
        if (event.key === 'Enter') {
          event.currentTarget.blur();
        }
        if (event.key === 'Escape') {
          setDraft(value);
        }
      }}
    />
  );
}

function StepperCtl({ setting, model }: CtlProps) {
  const isWhole = setting.type !== 'decimal';
  const { min, max } = sizeOf(setting);
  const value = numberOf(setting.value);
  const [draft, setDraft] = useState(String(value));
  const [seen, setSeen] = useState(value);
  if (seen !== value) {
    setSeen(value);
    setDraft(String(value));
  }
  const timer = useRef(0);
  useEffect(
    () => () => {
      window.clearTimeout(timer.current);
    },
    [],
  );
  const status = model.status[setting.key];
  const editable = isEditable(setting);
  const step = isWhole ? 1 : 0.5;
  const parse = (text: string) =>
    text.trim() === '' ? Number.NaN : Number(text);
  const commit = (text: string) => {
    const number = parse(text);
    if (!Number.isFinite(number) || (isWhole && !Number.isInteger(number))) {
      model.invalid(
        setting.key,
        isWhole ? 'Enter a whole number.' : 'Enter a number.',
      );
      return;
    }
    if (min !== null && number < min) {
      model.invalid(
        setting.key,
        `Must be at least ${String(min)} ${setting.unit ?? ''}.`.trim(),
      );
      return;
    }
    if (max !== null && number > max) {
      model.invalid(
        setting.key,
        `Must be at most ${String(max)} ${setting.unit ?? ''}.`.trim(),
      );
      return;
    }
    if (number !== value) {
      model.save(setting, number);
    }
  };
  const bump = (direction: 1 | -1) => {
    const current = Number.isFinite(parse(draft)) ? parse(draft) : value;
    const next = Math.min(
      max ?? Infinity,
      Math.max(min ?? -Infinity, current + direction * step),
    );
    setDraft(String(next));
    window.clearTimeout(timer.current);
    timer.current = window.setTimeout(() => {
      commit(String(next));
    }, 600);
  };
  const edge =
    'inline-flex size-8 items-center justify-center rounded-md border border-ink-muted/60 bg-surface text-ink hover:bg-page disabled:cursor-not-allowed disabled:opacity-60';
  const unitId = idOf(setting.key, 'unit');
  const describedBy = [
    idOf(setting.key, 'help'),
    setting.unit ? unitId : '',
    hasProblem(status) ? idOf(setting.key, 'status') : '',
  ]
    .filter((id) => id !== '')
    .join(' ');
  // The unit sits under the number so the minus, number and plus keep one line
  // on a phone.
  return (
    <div className="inline-flex flex-col items-center gap-1" data-stepper>
      <div className="inline-flex items-center gap-1.5">
        <button
          type="button"
          className={edge}
          disabled={!editable || (min !== null && parse(draft) <= min)}
          onClick={() => {
            bump(-1);
          }}
          aria-label={`Decrease ${setting.label}`}
        >
          <Icon name="minus" size={16} />
        </button>
        <input
          id={idOf(setting.key, 'input')}
          type="text"
          inputMode={isWhole ? 'numeric' : 'decimal'}
          aria-labelledby={idOf(setting.key, 'label')}
          aria-describedby={describedBy}
          aria-invalid={hasProblem(status) || undefined}
          disabled={!editable}
          value={draft}
          onChange={(event) => {
            setDraft(event.target.value);
          }}
          onBlur={() => {
            if (draft !== String(value)) {
              commit(draft);
            }
          }}
          onKeyDown={(event) => {
            if (event.key === 'Enter') {
              event.currentTarget.blur();
            }
            if (event.key === 'Escape') {
              setDraft(String(value));
              model.clear(setting.key);
            }
          }}
          className={`${field} w-24 text-center tabular-nums`}
        />
        <button
          type="button"
          className={edge}
          disabled={!editable || (max !== null && parse(draft) >= max)}
          onClick={() => {
            bump(1);
          }}
          aria-label={`Increase ${setting.label}`}
        >
          <Icon name="plus" size={16} />
        </button>
      </div>
      {setting.unit ? (
        <span id={unitId} className="text-center text-sm text-ink-muted">
          {setting.unit}
        </span>
      ) : null}
    </div>
  );
}

const CHOICE_NONE = 'Not chosen';

function ChoiceCtl({ setting, model }: CtlProps) {
  const value = typeof setting.value === 'string' ? setting.value : '';
  const choices = setting.choices ?? [];
  // A run-time list with nothing in it is a control with nothing to pick, so it
  // is shown but disabled.
  const editable = isEditable(setting) && setting.notice?.locked !== true;
  const describedBy = [
    idOf(setting.key, 'help'),
    setting.notice ? idOf(setting.key, 'notice') : '',
  ]
    .filter((id) => id !== '')
    .join(' ');
  const label = (choice: string) => (choice === '' ? CHOICE_NONE : choice);
  // A short fixed list reads best as a segmented control; a long or run-time
  // list is a menu.
  if (
    choices.length > 1 &&
    choices.length <= 3 &&
    choices.every((choice) => choice.length <= 18) &&
    setting.type === 'choice'
  ) {
    return (
      <div
        role="radiogroup"
        aria-labelledby={idOf(setting.key, 'label')}
        className="inline-flex rounded-lg border border-ink-muted/60 bg-page p-0.5"
      >
        {choices.map((choice) => (
          <label key={choice} className="relative">
            <input
              type="radio"
              name={idOf(setting.key, 'radio')}
              value={choice}
              checked={value === choice}
              disabled={!editable}
              onChange={() => {
                model.save(setting, choice);
              }}
              className="peer sr-only"
            />
            <span className="block cursor-pointer rounded-md px-3 py-1 text-sm font-semibold text-ink-muted peer-checked:bg-surface peer-checked:text-ink peer-checked:shadow-sm peer-focus-visible:outline-3 peer-focus-visible:outline-accent peer-disabled:cursor-not-allowed peer-disabled:opacity-60">
              {label(choice)}
            </span>
          </label>
        ))}
      </div>
    );
  }
  const options = choices.includes(value) ? choices : [value, ...choices];
  return (
    <select
      id={idOf(setting.key, 'input')}
      aria-labelledby={idOf(setting.key, 'label')}
      aria-describedby={describedBy}
      disabled={!editable}
      value={value}
      onChange={(event) => {
        model.save(setting, event.target.value);
      }}
      className={`${field} w-full sm:w-72`}
    >
      {options.map((choice) => (
        <option key={choice} value={choice}>
          {label(choice)}
        </option>
      ))}
    </select>
  );
}

function DateCtl({ setting, model }: CtlProps) {
  const editable = isEditable(setting);
  return (
    <input
      id={idOf(setting.key, 'input')}
      type="date"
      aria-labelledby={idOf(setting.key, 'label')}
      aria-describedby={idOf(setting.key, 'help')}
      disabled={!editable}
      value={instantToDate(setting.value)}
      min="1970-01-01"
      onChange={(event) => {
        if (event.target.value !== '') {
          model.save(setting, dateToInstant(event.target.value));
        }
      }}
      className={`${field} w-44`}
    />
  );
}

function StringListCtl({ setting, model }: CtlProps) {
  const items = asListItems(setting.value);
  const [adding, setAdding] = useState('');
  const editable = isEditable(setting);
  const status = model.status[setting.key];
  const names = items.map((item) => item.name);
  const apply = (next: string[]) => {
    model.save(setting, next);
  };
  return (
    <div className="w-full">
      {items.length === 0 ? (
        <p className="text-sm text-ink-muted">None yet.</p>
      ) : null}
      <ul
        aria-labelledby={idOf(setting.key, 'label')}
        className="flex flex-wrap gap-2"
      >
        {items.map((item) => (
          <li
            key={item.name}
            className="inline-flex items-center gap-1 rounded-full border border-ink-muted/60 bg-surface py-1 pr-1 pl-3 text-sm text-ink"
          >
            {setting.sensitive ? (
              <span translate="no">{item.name}</span>
            ) : (
              item.name
            )}
            <button
              type="button"
              disabled={!editable}
              aria-label={`Remove ${item.name}`}
              onClick={() => {
                apply(names.filter((name) => name !== item.name));
              }}
              className="inline-flex size-6 items-center justify-center rounded-full hover:bg-page disabled:cursor-not-allowed disabled:opacity-50"
            >
              <Icon name="x" size={14} />
            </button>
          </li>
        ))}
      </ul>
      <form
        className="mt-3 flex flex-wrap items-center gap-2"
        onSubmit={(event) => {
          event.preventDefault();
          const name = adding.trim();
          if (name === '') {
            return;
          }
          setAdding('');
          apply([...names, name]);
        }}
      >
        <label className="sr-only" htmlFor={idOf(setting.key, 'add')}>
          Add to {setting.label}
        </label>
        <input
          id={idOf(setting.key, 'add')}
          type="text"
          disabled={!editable}
          value={adding}
          onChange={(event) => {
            setAdding(event.target.value);
          }}
          placeholder="Add"
          aria-describedby={
            hasProblem(status) ? idOf(setting.key, 'status') : undefined
          }
          className={`${field} w-56`}
        />
        <button type="submit" disabled={!editable} className={button}>
          <Icon name="plus" size={16} /> Add
        </button>
      </form>
    </div>
  );
}

function ToggleListCtl({ setting, model }: CtlProps) {
  const items = asListItems(setting.value);
  const editable = isEditable(setting);
  if (items.length === 0) {
    return <p className="text-sm text-ink-muted">Nothing to show yet.</p>;
  }
  return (
    <ul
      aria-labelledby={idOf(setting.key, 'label')}
      className="w-full divide-y divide-line rounded-md border border-line"
    >
      {items.map((item) => {
        const labelId = idOf(setting.key, `item-${item.name}`);
        return (
          <li
            key={item.name}
            className="flex items-center justify-between gap-3 px-3 py-2"
          >
            <span id={labelId} className="text-sm text-ink">
              {item.name}
            </span>
            <Switch
              checked={item.on === true}
              disabled={!editable}
              labelledBy={labelId}
              onChange={(next) => {
                model.save(
                  setting,
                  items.map((other) =>
                    other.name === item.name ? { ...other, on: next } : other,
                  ) as unknown as Json,
                );
              }}
            />
          </li>
        );
      })}
    </ul>
  );
}

// Who has which role, from the sign-in records: read-only, names only (admin
// settings guide, the people list). The first answer rides on the settings
// call.
function RoleListCtl({ setting }: CtlProps) {
  return <PeopleListCtl value={setting.value} />;
}

export function EntraLink({ text }: { text: string }) {
  return (
    <a href={ENTRA_URL} target="_blank" rel="noreferrer" className={button}>
      {text} <Icon name="external" size={16} />
      <span className="sr-only"> (opens in a new tab)</span>
    </a>
  );
}

export function Control({ setting, model }: CtlProps): ReactNode {
  const editable = isEditable(setting);
  const props = { setting, model };
  if (setting.kind === 'link') {
    return (
      <EntraLink
        text={typeof setting.value === 'string' ? setting.value : 'Open'}
      />
    );
  }
  if (
    setting.kind === 'action' &&
    setting.key === PROCESS_KEY &&
    setting.wired
  ) {
    return (
      <ProcessPositionsCtl
        settingKey={setting.key}
        label={
          typeof setting.value === 'string'
            ? setting.value
            : 'Process positions'
        }
      />
    );
  }
  if (
    setting.kind === 'action' &&
    setting.key === TEST_ALARM_KEY &&
    setting.wired
  ) {
    const zone = model.settings.find(
      (candidate) => candidate.key === BOAT_TIME_ZONE_KEY,
    )?.value;
    return (
      <TestAlarmCtl
        settingKey={setting.key}
        label={
          typeof setting.value === 'string'
            ? setting.value
            : 'Send test alarm now'
        }
        timeZone={typeof zone === 'string' && zone !== '' ? zone : 'UTC'}
      />
    );
  }
  if (setting.kind === 'action') {
    return (
      <button
        type="button"
        disabled
        className={button}
        aria-describedby={idOf(setting.key, 'help')}
      >
        {typeof setting.value === 'string' ? setting.value : 'Run'}
      </button>
    );
  }
  if (setting.kind === 'fact') {
    if (setting.key === 'Nasha:People:RoleList') {
      return <RoleListCtl {...props} />;
    }
    return (
      <span className="flex flex-wrap items-center justify-end gap-3 text-right text-sm font-semibold text-ink tabular-nums">
        {typeof setting.value === 'string' || typeof setting.value === 'number'
          ? String(setting.value)
          : ''}
        {setting.key === 'Nasha:People:SignupWindow' ? (
          <EntraLink text="Open the Entra admin center" />
        ) : null}
      </span>
    );
  }
  // The alert list is the "Who is alerted" card, not a list of words.
  if (setting.key === RECIPIENTS_KEY) {
    return <AlertPeopleCard {...props} />;
  }
  switch (setting.type) {
    case 'bool':
      return (
        <Switch
          checked={setting.value === true}
          disabled={!editable}
          labelledBy={idOf(setting.key, 'label')}
          describedBy={idOf(setting.key, 'help')}
          onChange={(next) => {
            model.save(setting, next);
          }}
        />
      );
    case 'clockduration':
      return <DelayCtl {...props} />;
    case 'int':
    case 'duration':
    case 'decimal':
      return <StepperCtl {...props} />;
    case 'choice':
      return <ChoiceCtl {...props} />;
    case 'instant':
      return <DateCtl {...props} />;
    case 'list':
      if (setting.listShape === 'zones') {
        return <ZonesEditor {...props} />;
      }
      return setting.listShape === 'toggles' ? (
        <ToggleListCtl {...props} />
      ) : (
        <StringListCtl {...props} />
      );
    default:
      return <TextCtl {...props} />;
  }
}

// Saving, Saved, an error in plain words, a confirmation, or "someone else
// changed this".
export function StatusLine({ setting, model }: CtlProps) {
  const status = model.status[setting.key];
  const message = status?.message;
  const pending = status?.pending;
  return (
    <div
      role="status"
      aria-live="polite"
      id={idOf(setting.key, 'status')}
      className="text-sm"
    >
      {status?.state === 'saving' ? (
        <p className="mt-1 text-ink-muted">Saving…</p>
      ) : null}
      {status?.state === 'saved' ? (
        <p className="mt-1 flex items-center gap-1 font-semibold text-emerald-800 dark:text-emerald-300">
          <Icon name="check" size={14} />
          {status.reset === true
            ? 'Back to the default'
            : setting.publishes
              ? 'Saved and published'
              : 'Saved'}
        </p>
      ) : null}
      {status?.state === 'error' ? (
        <p className="mt-1 font-semibold text-red-800 dark:text-red-300">
          {message}{' '}
          {pending ? (
            <button
              type="button"
              className="underline underline-offset-2"
              onClick={() => {
                if ('value' in pending) {
                  model.save(setting, pending.value);
                } else {
                  model.reset(setting);
                }
              }}
            >
              Try again
            </button>
          ) : null}
        </p>
      ) : null}
      {status?.state === 'confirm' ? (
        <ConfirmPanel
          message={message ?? ''}
          onConfirm={() => {
            model.confirm(setting);
          }}
          onCancel={() => {
            model.clear(setting.key);
          }}
        />
      ) : null}
      {status?.state === 'conflict' ? (
        <div className="mt-1 rounded-md border border-amber-700 bg-amber-50 p-2 text-amber-950 dark:border-amber-300 dark:bg-amber-950/40 dark:text-amber-100">
          <p className="font-semibold">
            Someone else changed this while you were editing.
          </p>
          {setting.sensitive ? null : (
            <p className="mt-0.5">
              Theirs: “{display(status.theirs?.value)}”
              {status.pending && 'value' in status.pending ? (
                <>
                  <br />
                  Yours: “{display(status.pending.value)}”
                </>
              ) : null}
            </p>
          )}
          <div className="mt-2 flex flex-wrap gap-2">
            <button
              type="button"
              className={button}
              onClick={() => {
                model.takeTheirs(setting.key);
              }}
            >
              Reload their version
            </button>
            <button
              type="button"
              className={button}
              onClick={() => {
                model.overwrite(setting);
              }}
            >
              Overwrite with mine
            </button>
          </div>
        </div>
      ) : null}
    </div>
  );
}

export { isComingSoon };
