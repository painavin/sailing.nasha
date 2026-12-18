// INPUT: the raw GPS fixes of the chosen time range. Nothing derived appears
// here.
import { useEffect, useRef, useState } from 'react';
import { formatKnots, formatTime } from './format';
import { LABEL_TEXT, type SavedLabel } from './saved';
import { quickRange, type QuickRange, type Range } from './range';
import type { Counts, GpsFix } from './types';

interface InputProps {
  range: Range;
  onRange: (range: Range) => void;
  firstGpsFix: string | null;
  lastGpsFix: string | null;
  loading: boolean;
  onLoad: () => void;
  counts: Counts | null;
  gpsFixes: readonly GpsFix[];
  playhead: number;
  // Letters for the GPS fixes the splitter has saved so far: F first, L last, C
  // checkpoint.
  marks: ReadonlyMap<number, readonly SavedLabel[]>;
  onJump: (idx: number) => void;
}

const QUICK: { kind: QuickRange; label: string }[] = [
  { kind: 'day', label: 'Last day' },
  { kind: 'threeDays', label: 'Last 3 days' },
  { kind: 'all', label: 'All' },
];

export function InputPanel({
  range,
  onRange,
  firstGpsFix,
  lastGpsFix,
  loading,
  onLoad,
  counts,
  gpsFixes,
  playhead,
  marks,
  onJump,
}: InputProps) {
  return (
    <section className="input-card">
      <h2>Input: raw GPS fixes</h2>
      <p>
        <label>
          From (UTC){' '}
          <input
            type="datetime-local"
            step={1}
            value={range.from}
            onChange={(event) => {
              onRange({ ...range, from: event.target.value });
            }}
          />
        </label>
      </p>
      <p>
        <label>
          To (UTC){' '}
          <input
            type="datetime-local"
            step={1}
            value={range.to}
            onChange={(event) => {
              onRange({ ...range, to: event.target.value });
            }}
          />
        </label>
      </p>
      <p>
        {QUICK.map((quick) => (
          <button
            key={quick.kind}
            type="button"
            disabled={loading || firstGpsFix === null}
            onClick={() => {
              const next = quickRange(quick.kind, firstGpsFix, lastGpsFix);
              if (next) {
                onRange(next);
              }
            }}
            style={{ marginRight: 4 }}
          >
            {quick.label}
          </button>
        ))}
      </p>
      <p>
        <button
          type="button"
          disabled={loading || range.from === '' || range.to === ''}
          onClick={onLoad}
        >
          Load
        </button>
      </p>
      {counts ? (
        <p>
          Read {counts.gpsFixesRead}, invalid {counts.invalid}, duplicate {counts.duplicates},
          outlier {counts.outliers}, accepted {counts.accepted}, gaps {counts.gaps}.
        </p>
      ) : (
        <p>Choose a range and press Load.</p>
      )}
      <p className="table-head">
        idx&nbsp;&nbsp;&nbsp; time (UTC)&nbsp;&nbsp;&nbsp; speed&nbsp;&nbsp;&nbsp; saved
      </p>
      <RawTable gpsFixes={gpsFixes} playhead={playhead} marks={marks} onJump={onJump} />
    </section>
  );
}

const ROW_HEIGHT = 20;

// A long window is drawn row by row as it scrolls, so thousands of rows stay
// light.
function RawTable({
  gpsFixes,
  playhead,
  marks,
  onJump,
}: {
  gpsFixes: readonly GpsFix[];
  playhead: number;
  marks: ReadonlyMap<number, readonly SavedLabel[]>;
  onJump: (idx: number) => void;
}) {
  const box = useRef<HTMLDivElement>(null);
  const [top, setTop] = useState(0);
  const [height, setHeight] = useState(280);

  // The table fills the card it is in, so its height is measured, not fixed.
  useEffect(() => {
    const element = box.current;
    if (!element) {
      return;
    }
    const observer = new ResizeObserver(() => {
      setHeight(element.clientHeight);
    });
    observer.observe(element);
    return () => {
      observer.disconnect();
    };
  }, [gpsFixes.length]);

  // Keep the current GPS fix in view.
  useEffect(() => {
    const element = box.current;
    if (element) {
      const wanted = playhead * ROW_HEIGHT - height / 2;
      if (Math.abs(element.scrollTop - wanted) > height / 3) {
        element.scrollTop = Math.max(0, wanted);
      }
    }
    // Only a new playhead moves the table; a resize leaves it where it is.
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [playhead]);

  if (gpsFixes.length === 0) {
    return <p>No GPS fixes loaded.</p>;
  }
  const first = Math.max(0, Math.floor(top / ROW_HEIGHT) - 3);
  const last = Math.min(gpsFixes.length - 1, first + Math.ceil(height / ROW_HEIGHT) + 6);
  const rows = gpsFixes.slice(first, last + 1);
  return (
    <div
      ref={box}
      role="region"
      aria-label="Raw GPS fixes: idx, time and speed"
      onScroll={(event) => {
        setTop(event.currentTarget.scrollTop);
      }}
      className="raw-table"
    >
      <div style={{ height: gpsFixes.length * ROW_HEIGHT, position: 'relative' }}>
        {rows.map((gpsFix) => (
          <button
            key={gpsFix.idx}
            type="button"
            onClick={() => {
              onJump(gpsFix.idx);
            }}
            aria-current={gpsFix.idx === playhead}
            style={{
              position: 'absolute',
              top: gpsFix.idx * ROW_HEIGHT,
              height: ROW_HEIGHT,
              width: '100%',
              textAlign: 'left',
              border: 0,
              padding: '0 4px',
              fontFamily: 'ui-monospace, monospace',
              fontSize: 12,
              background: gpsFix.idx === playhead ? 'var(--highlight)' : 'transparent',
              color: 'inherit',
              fontWeight: gpsFix.idx === playhead ? 'bold' : 'normal',
            }}
          >
            {String(gpsFix.idx).padStart(5, ' ')} {formatTime(gpsFix.time).slice(5, 19)}{' '}
            {gpsFix.sogMps === null ? '' : formatKnots(gpsFix.sogMps)}
            {(marks.get(gpsFix.idx) ?? []).map((label) => (
              <span key={label} className="pill" title={`${label}: ${LABEL_TEXT[label]}`}>
                {label}
              </span>
            ))}
          </button>
        ))}
      </div>
    </div>
  );
}
