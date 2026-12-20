/*
 * Module Name
 *
 *      ProcessPositionsCtl.tsx
 *
 * Reference
 *
 *      docs/architecture/tracking/gps-fix-processing.md section 3.7
 *
 * Abstract
 *
 *      The Process positions row: two buttons that queue the work and answer at
 *      once, then a status line that follows it (queued, running, finished).
 *
 * Author
 *
 *      Navin Pai
 *
 */
import { useCallback, useEffect, useRef, useState } from 'react';
import { ConfirmPanel } from './ConfirmPanel';
import { Icon } from './icons';
import {
  acknowledgeFailure,
  loadLastRun,
  requestProcessing,
  type ProcessFailure,
  type ProcessLast,
} from './process-api';
import {
  noticeOfFailure,
  noticeOfFinished,
  noticeOfQueued,
  POLL_MS,
  REPROCESS_QUESTION,
  statusLines,
  STILL_RUNNING_NOTICE,
  watchStep,
  type Notice,
} from './process-model';
import { button, idOf } from './ui';

// 'sending' is the press in flight; 'watching' is a queued request the card
// follows until it finishes.
export type ProcessPhase =
  'idle' | 'sending' | 'confirm' | 'confirmHidden' | 'watching';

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
  // A Reprocess that failed and was aborted: shown as an error until the Owner
  // leaves or presses again.
  failure?: ProcessFailure | null;
  // The server's warning, with the count, shown in the second confirmation
  // (phase 'confirmHidden').
  hiddenWarning?: string | null;
  onProcess: () => void;
  onAskReprocess: () => void;
  onReprocess: () => void;
  onReprocessAnyway?: () => void;
  onCancel: () => void;
}

export function ProcessPositionsView(props: ProcessViewProps) {
  const {
    settingKey,
    label,
    last,
    loadFailed,
    phase,
    notice,
    hiddenWarning,
    failure,
  } = props;
  const busy = phase === 'sending' || last?.running === true;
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
          onClick={props.onAskReprocess}
        >
          Reprocess…
        </button>
      </div>
      {phase === 'confirm' ? (
        <ConfirmPanel
          message={REPROCESS_QUESTION}
          confirmLabel="Reprocess"
          onConfirm={props.onReprocess}
          onCancel={props.onCancel}
        />
      ) : null}
      {phase === 'confirmHidden' && hiddenWarning ? (
        <ConfirmPanel
          message={hiddenWarning}
          confirmLabel="Reprocess anyway"
          onConfirm={props.onReprocessAnyway ?? props.onReprocess}
          onCancel={props.onCancel}
        />
      ) : null}
      {failure ? (
        <p
          role="alert"
          data-testid="process-failure"
          className="text-sm font-semibold text-red-800 dark:text-red-300"
        >
          {failure.message}
        </p>
      ) : null}
      <div
        role="status"
        aria-live="polite"
        id={idOf(settingKey, 'status')}
        className="text-sm"
      >
        {phase === 'sending' ? (
          <p className="text-ink-muted">Sending the request…</p>
        ) : null}
        {notice && phase !== 'sending' ? (
          <p
            className={`flex items-start gap-1 font-semibold ${TONES[notice.tone]}`}
          >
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

export function ProcessPositionsCtl({
  settingKey,
  label,
}: {
  settingKey: string;
  label: string;
}) {
  const [last, setLast] = useState<ProcessLast | null>(null);
  const [loadFailed, setLoadFailed] = useState(false);
  const [phase, setPhase] = useState<ProcessPhase>('idle');
  const [notice, setNotice] = useState<Notice | null>(null);
  const [hiddenWarning, setHiddenWarning] = useState<string | null>(null);
  const [failure, setFailure] = useState<ProcessFailure | null>(null);
  // The failure times already shown, so each one is acknowledged once.
  const acknowledged = useRef<Set<string>>(new Set());
  // Bumped to ask for the last run again: while a press is followed, and while
  // a run started elsewhere is going.
  const [reads, setReads] = useState(0);
  const alive = useRef<boolean>(true);
  // What the card saw when the press was made (the last finished time) and how
  // many times it has asked since.
  const watch = useRef<{ baseline: string | null; polls: number }>({
    baseline: null,
    polls: 0,
  });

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

  // A failure the server holds is copied into the card; the next effect
  // acknowledges it once it has been rendered.
  useEffect(() => {
    const held = last?.reprocessFailure ?? null;
    if (held !== null && !acknowledged.current.has(held.at)) {
      acknowledged.current.add(held.at);
      setFailure(held);
    }
  }, [last]);

  useEffect(() => {
    if (failure !== null) {
      void acknowledgeFailure(failure.at);
    }
  }, [failure]);

  // A followed press ends when its run has finished, or after MAX_POLLS asks
  // with a plain "still running".
  useEffect(() => {
    if (phase !== 'watching' || last === null) {
      return;
    }
    const step = watchStep(last, watch.current.baseline, watch.current.polls);
    if (step === 'finished') {
      setNotice(noticeOfFinished(last));
      setPhase('idle');
    } else if (step === 'gaveUp') {
      setNotice(STILL_RUNNING_NOTICE);
      setPhase('idle');
    }
  }, [phase, last, reads]);

  // Asks again every POLL_MS while a followed press is open or a run started
  // elsewhere is going; the timer is cleared on unmount.
  const polling = phase === 'watching' || last?.running === true;
  useEffect(() => {
    if (!polling) {
      return undefined;
    }
    const timer = window.setTimeout(() => {
      watch.current.polls += 1;
      setReads((count) => count + 1);
    }, POLL_MS);
    return () => {
      window.clearTimeout(timer);
    };
  }, [polling, last, reads]);

  const start = useCallback(
    async (reprocess: boolean, confirmHidden = false) => {
      setPhase('sending');
      setNotice(null);
      const outcome = await requestProcessing(
        reprocess,
        reprocess,
        confirmHidden,
      );
      if (!alive.current) {
        return;
      }
      if (!outcome.ok && outcome.kind === 'confirmHidden') {
        // Nothing was queued: ask again, saying how many hidden passages would
        // become visible.
        setHiddenWarning(outcome.message);
        setPhase('confirmHidden');
        return;
      }
      if (!outcome.ok) {
        setPhase('idle');
        setNotice(noticeOfFailure(outcome));
        return;
      }
      // Triggered: say so at once and follow the run in the background; the
      // page is not held.
      watch.current = { baseline: last?.last?.finishedAt ?? null, polls: 0 };
      setNotice(noticeOfQueued(outcome.queued));
      setPhase('watching');
      setReads((count) => count + 1);
    },
    [last],
  );

  return (
    <ProcessPositionsView
      settingKey={settingKey}
      label={label}
      last={last}
      loadFailed={loadFailed}
      phase={phase}
      notice={notice}
      failure={failure}
      hiddenWarning={hiddenWarning}
      onProcess={() => {
        void start(false);
      }}
      onAskReprocess={() => {
        setNotice(null);
        setPhase('confirm');
      }}
      onReprocess={() => {
        void start(true);
      }}
      onReprocessAnyway={() => {
        void start(true, true);
      }}
      onCancel={() => {
        setPhase('idle');
      }}
    />
  );
}
