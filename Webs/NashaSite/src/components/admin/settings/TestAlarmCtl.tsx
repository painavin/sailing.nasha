/*
 * Module Name
 *
 *      TestAlarmCtl.tsx
 *
 * Reference
 *
 *      docs/architecture/notify/alarm-delivery.md
 *
 * Abstract
 *
 *      The Test alarm row: one button with a plain confirmation, live status
 *      while the phones ring, the last results, and the server's own words for
 *      any error. Times are in the boat's zone.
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
  loadTestAlarm,
  sendTestAlarm,
  type TestAlarmResponse,
  type TestAlarmView,
} from './test-alarm-api';
import {
  clearedLine,
  emailOnlyLine,
  CONFIRM_QUESTION,
  failureNotice,
  formatBoatTime,
  outcomeTone,
  personLine,
  POLL_MS,
  type Notice,
  type PersonTone,
} from './test-alarm-model';
import { button, idOf } from './ui';

export type TestAlarmPhase = 'idle' | 'confirm' | 'sending';

const TONES: Record<Notice['tone'], string> = {
  good: 'text-emerald-800 dark:text-emerald-300',
  neutral: 'text-ink',
  bad: 'text-red-800 dark:text-red-300',
};

const PERSON_TONES: Record<PersonTone, string> = {
  good: 'text-emerald-800 dark:text-emerald-300',
  waiting: 'text-ink-muted',
  bad: 'text-red-800 dark:text-red-300',
};

const PERSON_ICONS: Record<PersonTone, string> = {
  good: 'check',
  waiting: 'clock',
  bad: 'x',
};

export interface TestAlarmViewProps {
  settingKey: string;
  label: string;
  response: TestAlarmResponse | null;
  loadFailed: boolean;
  phase: TestAlarmPhase;
  notice: Notice | null;
  timeZone: string;
  onAsk: () => void;
  onSend: () => void;
  onCancel: () => void;
}

function People({ view, timeZone }: { view: TestAlarmView; timeZone: string }) {
  return (
    <ul className="mt-1 flex flex-col gap-0.5 text-sm">
      {view.people.map((person) => {
        const line = personLine(person, timeZone);
        return (
          <li
            key={person.label}
            className={`flex items-start gap-1.5 ${PERSON_TONES[line.tone]}`}
          >
            <span className="mt-0.5">
              <Icon name={PERSON_ICONS[line.tone]} size={14} />
            </span>
            <span>
              <span className="font-semibold">{line.label}</span> {line.text}
            </span>
          </li>
        );
      })}
    </ul>
  );
}

function Extras({ view }: { view: TestAlarmView }) {
  const cleared = clearedLine(view.clearedKeys);
  const emailOnly = emailOnlyLine(view.emailOnly);
  const emailFailures = view.emails.filter((email) => !email.sent);
  const emailed = view.emails
    .filter((email) => email.sent)
    .map((email) => email.label);
  return (
    <>
      {emailOnly ? (
        <p className="mt-1 text-sm text-ink-muted">{emailOnly}</p>
      ) : null}
      {cleared ? (
        <p className="mt-1 text-sm font-semibold text-red-800 dark:text-red-300">
          {cleared}
        </p>
      ) : null}
      {emailed.length > 0 ? (
        <p className="mt-1 text-sm text-ink-muted">
          An information email, which cannot be acknowledged, was sent to{' '}
          {emailed.join(', ')}.
        </p>
      ) : null}
      {emailFailures.map((email) => (
        <p
          key={email.label}
          className="mt-1 text-sm text-red-800 dark:text-red-300"
        >
          The information email to {email.label} could not be sent
          {email.failure ? `: ${email.failure}` : '.'}
        </p>
      ))}
      {view.problems.map((problem) => (
        <p
          key={problem}
          className="mt-1 text-sm text-red-800 dark:text-red-300"
        >
          {problem}
        </p>
      ))}
    </>
  );
}

export function TestAlarmCardView(props: TestAlarmViewProps) {
  const { settingKey, label, response, loadFailed, phase, notice, timeZone } =
    props;
  const current = response?.current ?? null;
  const running = current?.status === 'running';
  const busy = phase === 'sending' || running;
  const finished: TestAlarmView[] = [
    ...(current?.status === 'finished' ? [current] : []),
    ...(response?.previous ?? []),
  ];
  return (
    <div className="flex w-full flex-col gap-2" aria-busy={busy}>
      <div className="flex flex-wrap gap-2">
        <button
          type="button"
          className={button}
          disabled={busy || phase === 'confirm'}
          aria-describedby={idOf(settingKey, 'help')}
          onClick={props.onAsk}
        >
          {label}
        </button>
      </div>
      {phase === 'confirm' ? (
        <ConfirmPanel
          message={CONFIRM_QUESTION}
          confirmLabel="Ring the phones"
          onConfirm={props.onSend}
          onCancel={props.onCancel}
        />
      ) : null}
      <div
        role="status"
        aria-live="polite"
        id={idOf(settingKey, 'status')}
        className="text-sm"
      >
        {phase === 'sending' ? (
          <p className="text-ink-muted">Sending the test alarm…</p>
        ) : null}
        {notice && phase !== 'sending' ? (
          <p className={`font-semibold ${TONES[notice.tone]}`}>{notice.text}</p>
        ) : null}
      </div>
      <div data-testid="test-alarm-status">
        {current && running ? (
          <section aria-label="Test alarm running">
            <h4 className="text-sm font-semibold text-ink">Running now</h4>
            <p className="text-sm text-ink">{current.message}</p>
            <p className="text-sm text-ink-muted">
              Started {formatBoatTime(current.startedAt, timeZone)}; it ends by{' '}
              {formatBoatTime(current.expiresAt, timeZone)}.
            </p>
            <People view={current} timeZone={timeZone} />
            <Extras view={current} />
          </section>
        ) : null}
        {loadFailed ? (
          <p className="text-sm text-ink-muted">
            The test alarm status could not be loaded.
          </p>
        ) : null}
        {!response && !loadFailed ? (
          <p className="text-sm text-ink-muted">Loading the last results…</p>
        ) : null}
        {response && finished.length === 0 && !running ? (
          <p className="text-sm text-ink-muted">
            No test alarm has been sent yet.
          </p>
        ) : null}
        {finished.length > 0 ? (
          <section aria-label="Last test alarms">
            <h4 className="text-sm font-semibold text-ink">Last results</h4>
            <ul className="mt-1 flex flex-col gap-2">
              {finished.map((view) => (
                <li
                  key={view.id}
                  className="rounded-md border border-ink-muted/30 p-2"
                >
                  <p
                    className={`text-sm font-semibold ${TONES[outcomeTone(view)]}`}
                  >
                    {formatBoatTime(view.startedAt, timeZone)}: {view.message}
                  </p>
                  <People view={view} timeZone={timeZone} />
                  <Extras view={view} />
                </li>
              ))}
            </ul>
          </section>
        ) : null}
      </div>
    </div>
  );
}

export function TestAlarmCtl({
  settingKey,
  label,
  timeZone,
}: {
  settingKey: string;
  label: string;
  timeZone: string;
}) {
  const [response, setResponse] = useState<TestAlarmResponse | null>(null);
  const [loadFailed, setLoadFailed] = useState(false);
  const [phase, setPhase] = useState<TestAlarmPhase>('idle');
  const [notice, setNotice] = useState<Notice | null>(null);
  // Bumped to ask the server again: after a send, and while a test runs.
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
      const loaded = await loadTestAlarm();
      if (stale.value) {
        return;
      }
      setLoadFailed(!loaded.ok);
      if (loaded.ok) {
        setResponse(loaded.data);
      }
    })();
    return () => {
      stale.value = true;
    };
  }, [reads]);

  // A running test is followed until it ends; each look also lets the server
  // read Pushover's receipts.
  const going = response?.current?.status === 'running';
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
  }, [going, response]);

  const send = useCallback(async () => {
    setPhase('sending');
    setNotice(null);
    const sent = await sendTestAlarm();
    if (!alive.current) {
      return;
    }
    setPhase('idle');
    if (sent.ok) {
      setResponse(sent.data);
      setLoadFailed(false);
    } else {
      setNotice(failureNotice(sent));
      setReads((count) => count + 1);
    }
  }, []);

  return (
    <TestAlarmCardView
      settingKey={settingKey}
      label={label}
      response={response}
      loadFailed={loadFailed}
      phase={phase}
      notice={notice}
      timeZone={timeZone}
      onAsk={() => {
        setNotice(null);
        setPhase('confirm');
      }}
      onSend={() => {
        void send();
      }}
      onCancel={() => {
        setPhase('idle');
      }}
    />
  );
}
