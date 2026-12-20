/*
 * Module Name
 *
 *      use-settings.ts
 *
 * Abstract
 *
 *      The page's state: every setting from the API, a per-row save state, and
 *      the recent changes. Saves go one setting at a time.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import { useCallback, useEffect, useRef, useState } from 'react';
import {
  listChanges,
  listSettings,
  resetSetting,
  saveSetting,
  type SaveOutcome,
} from './settings-api';
import type { CategoryView, ChangeView, Json, SettingView } from './model';

export type SaveState =
  'idle' | 'saving' | 'saved' | 'error' | 'conflict' | 'confirm';

export interface RowStatus {
  state: SaveState;
  message?: string;
  // The other person's version during a conflict.
  theirs?: SettingView;
  // What we tried to save, for Try again, Overwrite with mine and Confirm.
  pending?: { value: Json } | { reset: true };
  // After a reset, show "Back to the default" instead of "Saved".
  reset?: boolean;
}

export type LoadState =
  'loading' | 'ready' | 'unauthorized' | 'forbidden' | 'failed';

export interface SettingsModel {
  load: LoadState;
  loadMessage: string | null;
  categories: CategoryView[];
  settings: SettingView[];
  changes: ChangeView[];
  status: Record<string, RowStatus>;
  save: (setting: SettingView, value: Json) => void;
  reset: (setting: SettingView) => void;
  confirm: (setting: SettingView) => void;
  overwrite: (setting: SettingView) => void;
  takeTheirs: (key: string) => void;
  invalid: (key: string, message: string) => void;
  clear: (key: string) => void;
  reload: () => void;
}

export const SAVED_MS = 3500;

const NO_ANSWER =
  'Not saved. The server did not answer. Your change is still here; try again.';

export function useSettings(): SettingsModel {
  const [load, setLoad] = useState<LoadState>('loading');
  const [loadMessage, setLoadMessage] = useState<string | null>(null);
  const [categories, setCategories] = useState<CategoryView[]>([]);
  const [settings, setSettings] = useState<SettingView[]>([]);
  const [changes, setChanges] = useState<ChangeView[]>([]);
  const [status, setStatus] = useState<Record<string, RowStatus>>({});
  const timers = useRef<Record<string, number>>({});
  const settingsRef = useRef<SettingView[]>([]);
  const [reloadCount, setReloadCount] = useState(0);

  useEffect(() => {
    settingsRef.current = settings;
  }, [settings]);

  useEffect(() => {
    const pending = timers.current;
    return () => {
      Object.values(pending).forEach((timer) => {
        window.clearTimeout(timer);
      });
    };
  }, []);

  useEffect(() => {
    const alive = { current: true };
    const stopped = () => !alive.current;
    void (async () => {
      // One call after the other: the header and the footer are already
      // calling.
      const listed = await listSettings();
      if (stopped()) {
        return;
      }
      if (!listed.ok) {
        setLoad(
          listed.kind === 'unauthorized'
            ? 'unauthorized'
            : listed.kind === 'forbidden'
              ? 'forbidden'
              : 'failed',
        );
        setLoadMessage(listed.problem?.detail ?? null);
        return;
      }
      setCategories(listed.data.categories);
      setSettings(listed.data.settings);
      setLoad('ready');
      const recent = await listChanges();
      if (!stopped() && recent.ok) {
        setChanges(recent.data.changes);
      }
    })();
    return () => {
      alive.current = false;
    };
  }, [reloadCount]);

  const put = useCallback((key: string, next: RowStatus) => {
    window.clearTimeout(timers.current[key]);
    setStatus((previous) => ({ ...previous, [key]: next }));
    if (next.state === 'saved') {
      timers.current[key] = window.setTimeout(() => {
        setStatus((previous) =>
          previous[key]?.state === 'saved'
            ? { ...previous, [key]: { state: 'idle' } }
            : previous,
        );
      }, SAVED_MS);
    }
  }, []);

  const refreshChanges = useCallback(async () => {
    const recent = await listChanges();
    if (recent.ok) {
      setChanges(recent.data.changes);
    }
  }, []);

  const apply = useCallback(
    (
      key: string,
      outcome: SaveOutcome,
      pending: RowStatus['pending'],
      reset: boolean,
    ) => {
      if (outcome.ok) {
        setSettings((previous) =>
          previous.map((setting) =>
            setting.key === key ? outcome.setting : setting,
          ),
        );
        put(key, reset ? { state: 'saved', reset: true } : { state: 'saved' });
        void refreshChanges();
        return;
      }
      switch (outcome.kind) {
        case 'conflict':
          put(
            key,
            outcome.current
              ? {
                  state: 'conflict',
                  theirs: outcome.current,
                  ...(pending ? { pending } : {}),
                }
              : {
                  state: 'error',
                  message:
                    'Someone else changed this. Reload the page to see their version.',
                },
          );
          return;
        case 'confirm':
          put(key, {
            state: 'confirm',
            message: outcome.message,
            ...(pending ? { pending } : {}),
          });
          return;
        case 'invalid':
          put(key, {
            state: 'error',
            message: outcome.problem?.detail ?? 'That value is not allowed.',
          });
          return;
        case 'unauthorized':
          put(key, {
            state: 'error',
            message: 'You are signed out. Sign in again, then try again.',
          });
          return;
        case 'forbidden':
          put(key, {
            state: 'error',
            message: 'Only the owner can change this.',
          });
          return;
        case 'notFound':
          put(key, {
            state: 'error',
            message: 'This setting no longer exists. Reload the page.',
          });
          return;
        default:
          put(key, {
            state: 'error',
            // A 409 is "Processing is running": show the server's words.
            message:
              outcome.status === 409 && outcome.problem?.detail
                ? outcome.problem.detail
                : NO_ANSWER,
            ...(pending ? { pending } : {}),
          });
      }
    },
    [put, refreshChanges],
  );

  const current = useCallback(
    (key: string) => settingsRef.current.find((setting) => setting.key === key),
    [],
  );

  const send = useCallback(
    async (
      setting: SettingView,
      pending: NonNullable<RowStatus['pending']>,
      confirmed: boolean,
      eTag?: string,
    ) => {
      const row = current(setting.key) ?? setting;
      put(setting.key, { state: 'saving', pending });
      const outcome =
        'reset' in pending
          ? await resetSetting(setting.key, eTag ?? row.eTag, confirmed)
          : await saveSetting(
              setting.key,
              pending.value,
              eTag ?? row.eTag,
              confirmed,
            );
      apply(setting.key, outcome, pending, 'reset' in pending);
    },
    [apply, current, put],
  );

  const save = useCallback(
    (setting: SettingView, value: Json) => {
      const pending = { value };
      // An alarm setting always asks first; the server asks again if the page
      // forgot (it answers a confirm error).
      if (setting.confirmation === 'always') {
        put(setting.key, {
          state: 'confirm',
          message: `${setting.label} is an alarm setting. Confirm the change; it is written to the audit log.`,
          pending,
        });
        return;
      }
      void send(setting, pending, false);
    },
    [put, send],
  );

  const reset = useCallback(
    (setting: SettingView) => {
      const pending = { reset: true as const };
      if (setting.confirmation !== 'none') {
        put(setting.key, {
          state: 'confirm',
          message:
            setting.confirmation === 'always'
              ? `Put ${setting.label} back to its default? It is an alarm setting, so this is confirmed and audited.`
              : `Put ${setting.label} back to its default? Removing zones can make positions public.`,
          pending,
        });
        return;
      }
      void send(setting, pending, false);
    },
    [put, send],
  );

  const confirm = useCallback(
    (setting: SettingView) => {
      const pending = status[setting.key]?.pending;
      if (pending) {
        void send(setting, pending, true);
      }
    },
    [send, status],
  );

  const overwrite = useCallback(
    (setting: SettingView) => {
      const row = status[setting.key];
      if (row?.pending && row.theirs) {
        // Their ETag, so the write is knowingly on top of what they saved.
        void send(
          setting,
          row.pending,
          setting.confirmation === 'always',
          row.theirs.eTag,
        );
      }
    },
    [send, status],
  );

  const takeTheirs = useCallback(
    (key: string) => {
      const theirs = status[key]?.theirs;
      if (theirs) {
        setSettings((previous) =>
          previous.map((setting) => (setting.key === key ? theirs : setting)),
        );
      }
      put(key, { state: 'idle' });
    },
    [put, status],
  );

  const invalid = useCallback(
    (key: string, message: string) => {
      put(key, { state: 'error', message });
    },
    [put],
  );

  const clear = useCallback(
    (key: string) => {
      put(key, { state: 'idle' });
    },
    [put],
  );

  const reload = useCallback(() => {
    setLoad('loading');
    setReloadCount((count) => count + 1);
  }, []);

  return {
    load,
    loadMessage,
    categories,
    settings,
    changes,
    status,
    save,
    reset,
    confirm,
    overwrite,
    takeTheirs,
    invalid,
    clear,
    reload,
  };
}
