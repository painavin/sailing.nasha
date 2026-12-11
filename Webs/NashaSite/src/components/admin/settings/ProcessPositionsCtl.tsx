// The Process positions row (docs/guides/passage-log.md): two buttons, a running state, the result in plain words and a status line.
import { useCallback, useEffect, useRef, useState } from 'react';
import { ConfirmPanel } from './ConfirmPanel';
import { Icon } from './icons';
import { loadLastRun, runProcessing, type ProcessLast } from './process-api';
import {
  noticeOfFailure,
  noticeOfRun,
  REBUILD_QUESTION,
  statusLines,
  type Notice,
} from './process-model';
import { button, idOf } from './ui';

export type ProcessPhase = 'idle' | 'running' | 'confirm' | 'confirmHidden';

const POLL_MS = 4000;

const TONES: Record<Notice['tone'], string> = {
  good: 'text-emerald-800 dark:text-emerald-300',
  neutral: 'text-ink',
  bad: 'text-red-800 dark:text-red-300',
};

export interface ProcessViewProps {
  settingKey: string;
  label: string;
  last: ProcessLast | null;
  loadFailed: boolean;
  phase: ProcessPhase;
  notice: Notice | null;
  // The server's warning, with the count, shown in the second confirmation (phase 'confirmHidden').
  hiddenWarning?: string | null;
  onProcess: () => void;
  onAskRebuild: () => void;
  onRebuild: () => void;
  onRebuildAnyway?: () => void;
  onCancel: () => void;
}

export function ProcessPositionsView(props: ProcessViewProps) {
  const { settingKey, label, last, loadFailed, phase, notice, hiddenWarning } = props;
  const busy = phase === 'running' || last?.running === true;
  return (
    <div className="flex w-full flex-col gap-2" aria-busy={busy}>
      <div className="flex flex-wrap gap-2">
        <button
          type="button"
          className={button}
          disabled={busy}
          aria-describedby={idOf(settingKey, 'help')}
          onClick={props.onProcess}
        >
          {label}
        </button>
        <button
          type="button"
          className={button}
          disabled={busy || phase === 'confirm' || phase === 'confirmHidden'}
          aria-describedby={idOf(settingKey, 'help')}
          onClick={props.onAskRebuild}
        >
          Rebuild…
        </button>
      </div>
      {phase === 'confirm' ? (
        <ConfirmPanel
          message={REBUILD_QUESTION}
          confirmLabel="Rebuild"
          onConfirm={props.onRebuild}
          onCancel={props.onCancel}
        />
      ) : null}
      {phase === 'confirmHidden' && hiddenWarning ? (
        <ConfirmPanel
          message={hiddenWarning}
          confirmLabel="Rebuild anyway"
          onConfirm={props.onRebuildAnyway ?? props.onRebuild}
          onCancel={props.onCancel}
        />
      ) : null}
      <div role="status" aria-live="polite" id={idOf(settingKey, 'status')} className="text-sm">
        {phase === 'running' ? (
          <p className="text-ink-muted">Processing… this can take up to a minute.</p>
        ) : null}
        {notice && phase !== 'running' ? (
          <p className={`flex items-start gap-1 font-semibold ${TONES[notice.tone]}`}>
            {notice.tone === 'good' ? <Icon name="check" size={14} /> : null}
            {notice.text}
          </p>
        ) : null}
      </div>
      <div className="text-sm text-ink-muted" data-testid="process-status">
        {last ? (
          statusLines(last).map((line) => <p key={line}>{line}</p>)
        ) : loadFailed ? (
          <p>The last run could not be loaded.</p>
        ) : (
          <p>Loading the last run…</p>
        )}
      </div>
    </div>
  );
}

export function ProcessPositionsCtl({ settingKey, label }: { settingKey: string; label: string }) {
  const [last, setLast] = useState<ProcessLast | null>(null);
  const [loadFailed, setLoadFailed] = useState(false);
  const [phase, setPhase] = useState<ProcessPhase>('idle');
  const [notice, setNotice] = useState<Notice | null>(null);
  const [hiddenWarning, setHiddenWarning] = useState<string | null>(null);
  // Bumped to ask for the last run again: after a run, and while one started elsewhere is going.
  const [reads, setReads] = useState(0);
  const alive = useRef<boolean>(true);

  useEffect(() => {
    alive.current = true;
    return () => {
      alive.current = false;
    };
  }, []);

  useEffect(() => {
    const stale = { value: false };
    void (async () => {
      const loaded = await loadLastRun();
      if (stale.value) {
        return;
      }
      setLoadFailed(!loaded.ok);
      if (loaded.ok) {
        setLast(loaded.data);
      }
    })();
    return () => {
      stale.value = true;
    };
  }, [reads]);

  // A run started by someone else, or by the queue, is followed until it ends.
  const going = last?.running === true;
  useEffect(() => {
    if (!going) {
      return undefined;
    }
    const timer = window.setTimeout(() => {
      setReads((count) => count + 1);
    }, POLL_MS);
    return () => {
      window.clearTimeout(timer);
    };
  }, [going, last]);

  const start = useCallback(async (rebuild: boolean, confirmHidden = false) => {
    setPhase('running');
    setNotice(null);
    const outcome = await runProcessing(rebuild, rebuild, confirmHidden);
    if (!alive.current) {
      return;
    }
    if (!outcome.ok && outcome.kind === 'confirmHidden') {
      // Nothing was changed: ask again, saying how many hidden passages would become visible.
      setHiddenWarning(outcome.message);
      setPhase('confirmHidden');
      return;
    }
    setPhase('idle');
    setNotice(outcome.ok ? noticeOfRun(outcome.run) : noticeOfFailure(outcome));
    setReads((count) => count + 1);
  }, []);

  return (
    <ProcessPositionsView
      settingKey={settingKey}
      label={label}
      last={last}
      loadFailed={loadFailed}
      phase={phase}
      notice={notice}
      hiddenWarning={hiddenWarning}
      onProcess={() => {
        void start(false);
      }}
      onAskRebuild={() => {
        setNotice(null);
        setPhase('confirm');
      }}
      onRebuild={() => {
        void start(true);
      }}
      onRebuildAnyway={() => {
        void start(true, true);
      }}
      onCancel={() => {
        setPhase('idle');
      }}
    />
  );
}
