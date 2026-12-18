// The side panels: window picker, state at the playhead, event timeline,
// live-versus-final view and the threshold what-if. Plain labelled rows and
// buttons; no styling beyond what makes it readable.
import {
  formatKnots,
  formatLocal,
  formatMetres,
  formatSeconds,
  formatTime,
  gpsFixIdx,
  gpsFixRange,
  idxSpan,
} from './format';
import { attemptExtension, endExtension, extensionText } from './overlap';
import { TIMELINE_KINDS, newestFirst, type FixState, type IndexedEvent } from './trace';
import type { Visible } from './visible';
import type {
  ApiProblem,
  ChangeKind,
  Counts,
  EventKind,
  GpsFix,
  OverrideFields,
  PrefixAnswer,
  PrefixSummary,
  SegmentChange,
  StayAttemptEvent,
  StoredSegment,
  WindowChange,
} from './types';

export function Problem({ problem }: { problem: ApiProblem }) {
  const fields = Object.entries(problem.errors);
  return (
    <div role="alert" style={{ border: '2px solid var(--alert)', padding: 8, margin: '8px 0' }}>
      <strong>
        {problem.title} ({problem.status})
      </strong>
      {problem.detail ? <div>{problem.detail}</div> : null}
      {fields.map(([field, messages]) => (
        <div key={field}>
          {field}: {messages.join(' ')}
        </div>
      ))}
    </div>
  );
}

function Row({ name, children }: { name: string; children: React.ReactNode }) {
  return (
    <tr>
      <th scope="row" style={{ textAlign: 'left', paddingRight: 12, verticalAlign: 'top' }}>
        {name}
      </th>
      <td>{children}</td>
    </tr>
  );
}

export function CountsView({ counts }: { counts: Counts }) {
  return (
    <p>
      Read {counts.gpsFixesRead}, invalid {counts.invalid}, duplicate {counts.duplicates}, outlier{' '}
      {counts.outliers}, accepted {counts.accepted}, gaps {counts.gaps}, dropped Legs{' '}
      {counts.droppedLegs} ({counts.droppedLegGpsFixes} GPS fixes).
    </p>
  );
}

export function StoredList({ stored }: { stored: readonly StoredSegment[] }) {
  return (
    <ul>
      {stored.map((segment) => (
        <li key={segment.id}>
          {segment.kind} {formatTime(segment.start)} to {formatTime(segment.end)} (
          {segment.gpsFixes} GPS fixes){segment.open ? ' open' : ''}
        </li>
      ))}
      {stored.length === 0 ? <li>No stored segments overlap this window.</li> : null}
    </ul>
  );
}

interface StateProps {
  state: FixState;
  visible: Visible;
  playhead: number;
  total: number;
  time: string;
  gpsFixes: readonly GpsFix[];
}

function AttemptText({
  attempt,
  gpsFixes,
}: {
  attempt: StayAttemptEvent;
  gpsFixes: readonly GpsFix[];
}) {
  const extension = attemptExtension(attempt, gpsFixes);
  return (
    <>
      anchor {gpsFixIdx(attempt.anchorIdx)}, to idx {attempt.lastIdx} ({attempt.count} GPS fixes)
      <br />
      duration {formatSeconds(attempt.durationSeconds)} against the Stay minimum{' '}
      {formatSeconds(attempt.stayMinSeconds)}
      {extension ? `; it ${extensionText(extension)}` : ''}
      <br />
      diameter {formatMetres(attempt.diameterM)} against the setting{' '}
      {formatMetres(attempt.stayDiameterM)}
      {attempt.brokenByIdx === null
        ? ''
        : `; broken by ${gpsFixIdx(attempt.brokenByIdx)} at ${formatMetres(attempt.brokenByDistanceM ?? 0)}`}
      <br />
      midnight:{' '}
      {attempt.midnightTested
        ? `${attempt.spansMidnight ? 'spanned' : 'not spanned'} in ${attempt.zoneId ?? 'no zone'}, local ${formatLocal(attempt.localFirst)} to ${formatLocal(attempt.localLast)}`
        : 'not tested (too short)'}
      <br />
      verdict: <strong>{attempt.verdict}</strong>
    </>
  );
}

// Only what the replay has produced up to the playhead; the rows say "none yet"
// until then.
export function StatePanel({ state, visible, playhead, total, time, gpsFixes }: StateProps) {
  const { label, lastBackdate } = state;
  const { testing, decided } = visible;
  return (
    <section>
      <h2>
        {gpsFixIdx(playhead)} of {idxSpan(total)} ({total} in the window)
      </h2>
      <table>
        <tbody>
          <Row name="Time">{formatTime(time)}</Row>
          <Row name="Cleaner">
            {state.clean.length === 0
              ? 'no verdict on this GPS fix'
              : state.clean.map((verdict) => (
                  <div key={verdict.orderedIdx}>
                    {verdict.verdict}
                    {verdict.reason ? `: ${verdict.reason}` : ''}
                    {verdict.impliedSpeedMps === null
                      ? ''
                      : `, implied ${formatKnots(verdict.impliedSpeedMps)} against the gate ${formatKnots(verdict.gateMps)}`}
                  </div>
                ))}
          </Row>
          <Row name="Speed">
            {label
              ? `${formatKnots(label.speedMps)} (${label.speedSource === 'Sog' ? 'SOG' : 'derived'}) against the moving threshold ${formatKnots(label.thresholdMps)}${label.fast ? ': fast' : ': slow'}`
              : 'none yet'}
          </Row>
          <Row name="Gap">
            {label
              ? label.isGap
                ? `yes, implied ${formatKnots(label.gapSpeedMps)}`
                : 'no'
              : 'none yet'}
          </Row>
          <Row name="Label">
            {label ? (label.moving ? 'moving' : 'stopped') : 'none yet'}
            {state.flipped ? ' (flipped here)' : ''}
          </Row>
          <Row name="Unknown">
            {label && label.candidateFirstIdx >= 0
              ? label.moving
                ? `no: a stop in the middle of a Leg (stopped for ${formatSeconds(label.candidateSeconds)} of ${formatSeconds(label.movingSpanSeconds)} needed)`
                : `yes, since ${gpsFixIdx(label.candidateFirstIdx)}: moving for ${formatSeconds(label.candidateSeconds)} of ${formatSeconds(label.movingSpanSeconds)} needed`
              : 'no'}
          </Row>
          <Row name="Latest backdate">
            {lastBackdate
              ? `${gpsFixRange(lastBackdate.firstIdx, lastBackdate.confirmedAtIdx)} relabelled ${lastBackdate.moving ? 'moving' : 'stopped'}`
              : 'none yet'}
          </Row>
          <Row name="Stay candidate being tested">
            {testing ? (
              testing.complete ? (
                <AttemptText attempt={testing.event} gpsFixes={gpsFixes} />
              ) : (
                `anchor ${gpsFixIdx(testing.event.anchorIdx)}, growing: ${playhead - testing.event.anchorIdx + 1} GPS fixes so far; the result comes when its last GPS fix is reached`
              )
            ) : (
              'none'
            )}
          </Row>
          <Row name="Last Stay verdict">
            {decided ? <AttemptText attempt={decided} gpsFixes={gpsFixes} /> : 'none yet'}
          </Row>
        </tbody>
      </table>
    </section>
  );
}

function describe(item: IndexedEvent, gpsFixes: readonly GpsFix[]): string {
  const { event } = item;
  switch (event.type) {
    case 'clean':
      return `${event.verdict}${event.reason ? `: ${event.reason}` : ''}`;
    case 'label':
      return `${event.moving ? 'moving' : 'stopped'}${event.isGap ? ' (gap)' : ''}`;
    case 'backdate':
      return `${gpsFixRange(event.firstIdx, event.confirmedAtIdx)} relabelled ${event.moving ? 'moving' : 'stopped'}`;
    case 'stopRun':
      return `stopped run ${gpsFixRange(event.firstIdx, event.lastIdx)}`;
    case 'stayAttempt':
      return `Stay candidate from idx ${String(event.anchorIdx)}: ${event.verdict}`;
    case 'segment': {
      const extension = endExtension(event, gpsFixes);
      return `${event.kind} built, ${gpsFixRange(event.firstIdx, event.lastIdx)}${extension ? `, ${extensionText(extension)}` : ''}`;
    }
    case 'legDropped':
      return `Leg dropped, ${event.count} GPS fixes (least ${event.minLegGpsFixes})`;
    case 'checkpoint':
      return `checkpoint at ${gpsFixIdx(event.settledIdx)}`;
  }
}

interface TimelineProps {
  events: readonly IndexedEvent[];
  gpsFixes: readonly GpsFix[];
  playhead: number;
  kinds: ReadonlySet<EventKind>;
  keptToo: boolean;
  onKinds: (kinds: Set<EventKind>) => void;
  onKeptToo: (keptToo: boolean) => void;
  onJump: (idx: number) => void;
}

// Rows shown at most, the newest first, so a long window stays light.
const TIMELINE_ROWS = 200;

// `events` are already only those up to the playhead; the later ones do not
// exist yet as far as the page is concerned.
export function Timeline({
  events,
  gpsFixes,
  playhead,
  kinds,
  keptToo,
  onKinds,
  onKeptToo,
  onJump,
}: TimelineProps) {
  const shown = newestFirst(events).slice(0, TIMELINE_ROWS);
  return (
    <section>
      <h2>Events up to here ({events.length})</h2>
      <p>
        {TIMELINE_KINDS.map(({ kind, label }) => (
          <label key={kind} style={{ marginRight: 10 }}>
            <input
              type="checkbox"
              checked={kinds.has(kind)}
              onChange={(event) => {
                const next = new Set(kinds);
                if (event.target.checked) {
                  next.add(kind);
                } else {
                  next.delete(kind);
                }
                onKinds(next);
              }}
            />{' '}
            {label}
          </label>
        ))}
        <label>
          <input
            type="checkbox"
            checked={keptToo}
            onChange={(event) => {
              onKeptToo(event.target.checked);
            }}
          />{' '}
          kept GPS fixes
        </label>
      </p>
      <div style={{ maxHeight: 240, overflow: 'auto', border: '1px solid var(--border)' }}>
        {shown.map((item) => (
          <div key={item.order}>
            <button
              type="button"
              onClick={() => {
                onJump(item.idx);
              }}
              aria-current={item.idx === playhead}
              style={{
                width: '100%',
                textAlign: 'left',
                fontWeight: item.idx === playhead ? 'bold' : 'normal',
                background: item.idx === playhead ? 'var(--highlight)' : 'transparent',
                color: 'inherit',
                border: 0,
              }}
            >
              {gpsFixIdx(item.idx)}, {formatTime(gpsFixes[item.idx]?.time ?? null)}:{' '}
              {describe(item, gpsFixes)}
            </button>
          </div>
        ))}
        {shown.length === 0 ? <div>Nothing yet: step on to build the data.</div> : null}
      </div>
    </section>
  );
}

const CHANGE_TEXT: Record<ChangeKind, string> = {
  Added: 'added',
  Removed: 'removed',
  StartMoved: 'start moved',
  EndMoved: 'end moved',
  BothMoved: 'start and end moved',
};

export function ChangeText({ change, edge }: { change: SegmentChange; edge?: boolean }) {
  const span = change.after ?? change.before;
  return (
    <li>
      {change.kind} {CHANGE_TEXT[change.change]}
      {change.startMovedSeconds ? `, start by ${formatSeconds(change.startMovedSeconds)}` : ''}
      {change.endMovedSeconds ? `, end by ${formatSeconds(change.endMovedSeconds)}` : ''}
      {span ? ` (${formatTime(span.start)})` : ''}
      {edge ? ' [at the window edge]' : ''}
    </li>
  );
}

interface PrefixProps {
  mode: 'final' | 'live';
  onMode: (mode: 'final' | 'live') => void;
  prefix: PrefixAnswer | undefined;
  scan: PrefixSummary[] | null;
  scanning: boolean;
  step: number;
  onStep: (step: number) => void;
  onScan: () => void;
  onJump: (idx: number) => void;
}

export function PrefixPanel({
  mode,
  onMode,
  prefix,
  scan,
  scanning,
  step,
  onStep,
  onScan,
  onJump,
}: PrefixProps) {
  return (
    <section>
      <h2>Live run against the final result</h2>
      <p>
        <label>
          <input
            type="radio"
            name="mode"
            checked={mode === 'final'}
            onChange={() => {
              onMode('final');
            }}
          />{' '}
          Final result
        </label>{' '}
        <label>
          <input
            type="radio"
            name="mode"
            checked={mode === 'live'}
            onChange={() => {
              onMode('live');
            }}
          />{' '}
          What a live run showed at this GPS fix
        </label>
      </p>
      {prefix === undefined ? (
        <p>Loading the live result.</p>
      ) : (
        <>
          <p>
            Live run at {gpsFixIdx(prefix.k - 1)} (the first {prefix.k} GPS fixes):{' '}
            {prefix.segments.length} segments; {prefix.differsFromFinal.length} differ from the
            final result ({prefix.unchanged} the same).
          </p>
          <ul>
            {prefix.differsFromFinal.map((change) => (
              <ChangeText
                key={`${change.kind}${change.before?.start ?? ''}${change.after?.start ?? ''}`}
                change={change}
              />
            ))}
          </ul>
        </>
      )}
      <p>
        <label>
          Every{' '}
          <input
            type="number"
            min={1}
            value={step}
            onChange={(event) => {
              onStep(Math.max(1, Number(event.target.value)));
            }}
            style={{ width: 70 }}
          />{' '}
          GPS fixes
        </label>{' '}
        <button type="button" disabled={scanning} onClick={onScan}>
          Scan the window
        </button>
      </p>
      {scan ? (
        <ul style={{ maxHeight: 160, overflow: 'auto' }}>
          {scan
            .filter((summary) => summary.differences > 0)
            .map((summary) => (
              <li key={summary.k}>
                <button
                  type="button"
                  onClick={() => {
                    onJump(summary.k - 1);
                  }}
                >
                  {gpsFixIdx(summary.k - 1)}
                </button>{' '}
                {summary.differences} differ, {summary.segmentCount} segments, open{' '}
                {summary.openKind ?? 'none'}
              </li>
            ))}
          {scan.every((summary) => summary.differences === 0) ? (
            <li>The live result matched at every step.</li>
          ) : null}
        </ul>
      ) : null}
    </section>
  );
}

const FIELD_LABELS: [keyof OverrideFields, string][] = [
  ['movingSpeedKn', 'Moving speed (kn)'],
  ['movingMinutes', 'Moving minutes'],
  ['stayDiameterM', 'Stay diameter (m)'],
  ['stayMinMinutes', 'Stay minutes'],
  ['gapHours', 'Gap (hours)'],
  ['minLegGpsFixes', 'Least Leg GPS fixes'],
];

interface WhatIfProps {
  fields: OverrideFields;
  overridden: readonly string[];
  loading: boolean;
  changes: readonly WindowChange[];
  unchanged: number;
  onField: (name: keyof OverrideFields, value: string) => void;
  onRerun: () => void;
  onReset: () => void;
}

export function WhatIf({
  fields,
  overridden,
  loading,
  changes,
  unchanged,
  onField,
  onRerun,
  onReset,
}: WhatIfProps) {
  return (
    <section>
      <h2>
        Thresholds{' '}
        {overridden.length > 0 ? (
          <mark>overridden: {overridden.join(', ')}</mark>
        ) : (
          <small>(the saved settings)</small>
        )}
      </h2>
      <p>
        {FIELD_LABELS.map(([name, text]) => (
          <label key={name} style={{ marginRight: 10 }}>
            {text}{' '}
            <input
              value={fields[name]}
              onChange={(event) => {
                onField(name, event.target.value);
              }}
              style={{ width: 70 }}
            />
          </label>
        ))}
      </p>
      <p>
        <button type="button" disabled={loading} onClick={onRerun}>
          Re-run
        </button>{' '}
        <button type="button" disabled={loading} onClick={onReset}>
          Back to the settings
        </button>
      </p>
      <p>
        Against the stored segments: {changes.length} differ, {unchanged} the same.
      </p>
      <ul>
        {changes.map((item) => (
          <ChangeText
            key={`${item.change.kind}${item.change.before?.start ?? ''}${item.change.after?.start ?? ''}`}
            change={item.change}
            edge={item.atWindowEdge}
          />
        ))}
      </ul>
    </section>
  );
}
