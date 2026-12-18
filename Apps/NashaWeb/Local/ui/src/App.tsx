import { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import {
  loadOverview,
  loadPrefix,
  loadPrefixes,
  loadWindow,
  windowQuery,
  type WindowChoice,
} from './api';
import { Chart, anchorData, speedData } from './Charts';
import { storedRange, visibleAt } from './visible';
import { MapView } from './MapView';
import { InputPanel } from './Input';
import { SegmentsOutput } from './Output';
import { Playback } from './Controls';
import { PrefixPanel, Problem, StatePanel, StoredList, Timeline, WhatIf } from './Panels';
import { useTheme } from '@site/components/map/use-environment';
import { ThemeToggle, useThemeChoice } from './theme';
import { savedMarks, type MapFocus, type SavedLabel } from './saved';
import { unknownAt } from './trace';
import { liveKindOf } from './live';
import { quickRange, toApiTime, type Range } from './range';
import { parseTimes } from './format';
import { advance, prefersReducedMotion, type Clock, type Speed } from './playback';
import {
  BREAKPOINTS,
  TIMELINE_KINDS,
  breakIndexes,
  buildTrace,
  filterEvents,
  firstBreakBetween,
  nextEventIdx,
  stateAt,
  type BreakpointId,
} from './trace';
import type {
  ApiProblem,
  EventKind,
  OverrideFields,
  Overview,
  PrefixAnswer,
  PrefixSummary,
  Thresholds,
  WindowAnswer,
} from './types';

const toFields = (thresholds: Thresholds): OverrideFields => ({
  movingSpeedKn: String(thresholds.movingSpeedKn),
  movingMinutes: String(thresholds.movingMinutes),
  stayDiameterM: String(thresholds.stayDiameterM),
  stayMinMinutes: String(thresholds.stayMinMinutes),
  gapHours: String(thresholds.gapHours),
  minLegGpsFixes: String(thresholds.minLegGpsFixes),
});

interface Loadedwindow {
  answer: WindowAnswer;
  query: URLSearchParams;
  choice: WindowChoice;
}

type SpeedChoice = `rate:${number}` | `real:${number}`;

function toSpeed(choice: SpeedChoice): Speed {
  const [mode, value] = choice.split(':');
  return mode === 'rate'
    ? { mode: 'rate', perSecond: Number(value) }
    : { mode: 'realtime', factor: Number(value) };
}

export function App() {
  const [overview, setOverview] = useState<Overview | null>(null);
  const [problem, setProblem] = useState<ApiProblem | null>(null);
  const [loading, setLoading] = useState(false);
  const [loaded, setLoaded] = useState<Loadedwindow | null>(null);
  const [fields, setFields] = useState<OverrideFields | null>(null);
  const [themeChoice, setThemeChoice] = useThemeChoice();
  const dark = useTheme() === 'dark';
  const [range, setRange] = useState<Range>({ from: '', to: '' });

  const [playhead, setPlayheadState] = useState(0);
  const [playing, setPlaying] = useState(false);
  const [speedChoice, setSpeedChoice] = useState<SpeedChoice>('rate:5');
  const [follow, setFollow] = useState(true);
  const [breaks, setBreaks] = useState<Set<BreakpointId>>(new Set());
  const [kinds, setKinds] = useState<Set<EventKind>>(
    new Set(TIMELINE_KINDS.filter((kind) => kind.initial).map((kind) => kind.kind)),
  );
  const [keptToo, setKeptToo] = useState(false);
  const [jumpKind, setJumpKind] = useState<EventKind | ''>('');

  const [mode, setMode] = useState<'final' | 'live'>('final');
  const prefixCache = useRef(new Map<number, PrefixAnswer>());
  const [prefix, setPrefix] = useState<PrefixAnswer | undefined>(undefined);
  const [scan, setScan] = useState<PrefixSummary[] | null>(null);
  const [scanning, setScanning] = useState(false);
  const [scanStep, setScanStep] = useState(25);

  const clock = useRef<Clock>({ index: 0, carry: 0 });

  useEffect(() => {
    const controller = new AbortController();
    void loadOverview(controller.signal).then(
      (result) => {
        if (result.ok) {
          setOverview(result.value);
          setFields(toFields(result.value.thresholds));
        } else {
          setProblem(result.problem);
        }
      },
      () => undefined,
    );
    return () => {
      controller.abort();
    };
  }, []);

  const settings = useMemo(() => (overview ? toFields(overview.thresholds) : null), [overview]);

  const answer = loaded?.answer;
  const trace = useMemo(
    () => (answer ? buildTrace(answer.events, answer.gpsFixes.length) : null),
    [answer],
  );
  const times = useMemo(
    () => (answer ? parseTimes(answer.gpsFixes.map((gpsFix) => gpsFix.time)) : []),
    [answer],
  );
  const breakAt = useMemo(() => (trace ? breakIndexes(trace, breaks) : []), [trace, breaks]);
  // Everything shown is a function of the events up to the playhead
  // (visibleAt), so stepping back takes it away again.
  const visible = useMemo(
    () => (trace && answer ? visibleAt(trace, answer.segments, playhead) : null),
    [trace, answer, playhead],
  );
  const timeline = useMemo(
    () => (visible ? filterEvents(visible.events, kinds, keptToo) : []),
    [visible, kinds, keptToo],
  );
  const speedSeries = useMemo(
    () => (answer && trace ? speedData(answer.gpsFixes, trace.labelAt, playhead) : null),
    [answer, trace, playhead],
  );
  const anchorSeries = useMemo(
    () => (answer && visible ? anchorData(answer.gpsFixes, visible.testing, playhead) : null),
    [answer, visible, playhead],
  );
  const [showStored, setShowStored] = useState(false);
  // "Show on map" in the output: where to centre the map, without moving the
  // playhead.
  const [focus, setFocus] = useState<MapFocus | null>(null);
  // What the splitter has saved so far: the segments closed by the playhead and
  // the checkpoints taken.
  const segmentEvents = useMemo(
    () =>
      trace
        ? trace.events.flatMap((item) => (item.event.type === 'segment' ? [item.event] : []))
        : [],
    [trace],
  );
  const checkpointIdxs = useMemo(
    () =>
      visible
        ? visible.events.flatMap((item) =>
            item.event.type === 'checkpoint' ? [item.event.settledIdx] : [],
          )
        : [],
    [visible],
  );
  const marks = useMemo(
    () =>
      visible ? savedMarks(visible.segments, checkpointIdxs) : new Map<number, SavedLabel[]>(),
    [visible, checkpointIdxs],
  );
  const storedDrawn = useMemo(() => {
    if (!answer || !showStored) {
      return null;
    }
    return answer.stored.flatMap((segment) => {
      const range = storedRange(segment, times);
      return range ? [{ kind: segment.kind, ...range }] : [];
    });
  }, [answer, showStored, times]);

  const setPlayhead = useCallback(
    (idx: number) => {
      const last = Math.max(0, times.length - 1);
      const next = Math.min(Math.max(0, idx), last);
      clock.current = { index: next, carry: 0 };
      setPlayheadState(next);
    },
    [times.length],
  );

  const runWindow = useCallback(
    async (choice: WindowChoice, withFields: OverrideFields) => {
      if (!settings) {
        return;
      }
      const query = windowQuery(choice, withFields, settings);
      setLoading(true);
      setProblem(null);
      setPlaying(false);
      const result = await loadWindow(query);
      setLoading(false);
      if (!result.ok) {
        setProblem(result.problem);
        return;
      }
      prefixCache.current = new Map();
      setPrefix(undefined);
      setScan(null);
      setLoaded({ answer: result.value, query, choice });
      setFields(toFields(result.value.thresholds));
      clock.current = { index: 0, carry: 0 };
      setPlayheadState(0);
      setFollow(true);
    },
    [settings],
  );

  // On open: all the stored GPS fixes, paused at the first GPS fix (the API
  // refuses more than its cap, and says so).
  const autoLoaded = useRef(false);
  useEffect(() => {
    if (autoLoaded.current || !overview || !fields) {
      return;
    }
    autoLoaded.current = true;
    const all = quickRange('all', overview.firstGpsFix, overview.lastGpsFix);
    if (all) {
      // Starting a request on open is what this effect is for.
      /* eslint-disable react-hooks/set-state-in-effect */
      setRange(all);
      void runWindow({ kind: 'range', from: toApiTime(all.from), to: toApiTime(all.to) }, fields);
      /* eslint-enable react-hooks/set-state-in-effect */
    }
  }, [overview, fields, runWindow]);

  // The live run at this GPS fix, fetched once the playhead settles and kept
  // for the next visit.
  useEffect(() => {
    if (!loaded) {
      return;
    }
    const k = playhead + 1;
    const cached = prefixCache.current.get(k);
    if (cached) {
      setPrefix(cached);
      return;
    }
    const controller = new AbortController();
    const timer = setTimeout(() => {
      void loadPrefix(loaded.query, k, controller.signal).then(
        (result) => {
          if (result.ok) {
            prefixCache.current.set(k, result.value);
            setPrefix(result.value);
          } else {
            setProblem(result.problem);
          }
        },
        () => undefined,
      );
    }, 250);
    return () => {
      clearTimeout(timer);
      controller.abort();
    };
  }, [loaded, playhead]);

  // Playback: a frame loop that moves the clock and stops at the end or at a
  // breakpoint.
  useEffect(() => {
    if (!playing || !trace) {
      return;
    }
    const speed = toSpeed(speedChoice);
    let frame = 0;
    let before = performance.now();
    const tick = (now: number) => {
      const from = clock.current.index;
      const moved = advance(clock.current, now - before, speed, times);
      before = now;
      const hit = firstBreakBetween(breakAt, from, moved.index);
      if (hit !== null) {
        clock.current = { index: hit, carry: 0 };
        setPlayheadState(hit);
        setPlaying(false);
        return;
      }
      clock.current = moved;
      if (moved.index !== from) {
        setPlayheadState(moved.index);
      }
      if (moved.index >= times.length - 1) {
        setPlaying(false);
        return;
      }
      frame = requestAnimationFrame(tick);
    };
    frame = requestAnimationFrame(tick);
    return () => {
      cancelAnimationFrame(frame);
    };
  }, [playing, speedChoice, trace, times, breakAt]);

  const jumpToNext = useCallback(() => {
    if (trace) {
      const next = nextEventIdx(trace, playhead, jumpKind === '' ? null : jumpKind);
      if (next !== null) {
        setPlayhead(next);
      }
    }
  }, [trace, playhead, jumpKind, setPlayhead]);

  useEffect(() => {
    const onKey = (event: KeyboardEvent) => {
      const target = event.target;
      if (
        target instanceof HTMLElement &&
        ['INPUT', 'SELECT', 'TEXTAREA'].includes(target.tagName) &&
        target.getAttribute('type') !== 'checkbox' &&
        target.getAttribute('type') !== 'radio'
      ) {
        return;
      }
      if (event.key === ' ' && target instanceof HTMLElement && target.tagName !== 'BUTTON') {
        event.preventDefault();
        setPlaying((value) => !value);
      } else if (event.key === 'ArrowRight') {
        setPlaying(false);
        setPlayhead(playhead + (event.shiftKey ? 10 : 1));
      } else if (event.key === 'ArrowLeft') {
        setPlaying(false);
        setPlayhead(playhead - (event.shiftKey ? 10 : 1));
      } else if (event.key === 'n') {
        jumpToNext();
      }
    };
    window.addEventListener('keydown', onKey);
    return () => {
      window.removeEventListener('keydown', onKey);
    };
  }, [playhead, setPlayhead, jumpToNext]);

  const scanWindow = async () => {
    if (!loaded || !answer) {
      return;
    }
    setScanning(true);
    const result = await loadPrefixes(loaded.query, {
      fromK: 1,
      toK: answer.gpsFixes.length,
      step: Math.max(scanStep, Math.ceil(answer.gpsFixes.length / 400)),
    });
    setScanning(false);
    if (result.ok) {
      setScan(result.value.prefixes);
    } else {
      setProblem(result.problem);
    }
  };

  const gpsFix = answer?.gpsFixes[playhead];
  const mapSegments = mode === 'live' ? (prefix?.segments ?? []) : (visible?.segments ?? []);
  const reducedMotion = prefersReducedMotion();
  const secondsAt =
    gpsFix && answer.gpsFixes[0]
      ? (Date.parse(gpsFix.time) - Date.parse(answer.gpsFixes[0].time)) / 1000
      : 0;

  const rangeChoice = (): WindowChoice => ({
    kind: 'range',
    from: toApiTime(range.from),
    to: toApiTime(range.to),
  });
  const ready = answer && trace && visible && speedSeries && anchorSeries && gpsFix;

  return (
    <main className="app">
      <header className="top">
        <h1>Splitter analyzer</h1>
        <ThemeToggle choice={themeChoice} onChoice={setThemeChoice} />
        <span>
          Local only.{' '}
          {overview
            ? `${String(overview.gpsFixCount)} GPS fixes in the local database.`
            : 'Loading the overview.'}
          {loading ? ' Loading the window.' : ''}
        </span>
        {problem ? (
          <div className="problem">
            <Problem problem={problem} />
            {problem.status === 400 && problem.errors.window ? (
              <p>Narrow the range in the input on the left and press Load.</p>
            ) : null}
          </div>
        ) : null}
      </header>
      <div className="layout">
        <div className="input card">
          <InputPanel
            range={range}
            onRange={setRange}
            firstGpsFix={overview?.firstGpsFix ?? null}
            lastGpsFix={overview?.lastGpsFix ?? null}
            loading={loading || !overview}
            onLoad={() => {
              if (fields) {
                void runWindow(rangeChoice(), fields);
              }
            }}
            counts={answer?.counts ?? null}
            gpsFixes={answer?.gpsFixes ?? []}
            playhead={playhead}
            marks={marks}
            onJump={setPlayhead}
          />
        </div>
        <div className="map card">
          <h2>Map</h2>
          {ready ? (
            <>
              <MapView
                gpsFixes={answer.gpsFixes}
                paint={visible.paint}
                segments={mapSegments}
                stored={storedDrawn}
                focus={focus}
                checkpoints={checkpointIdxs}
                attempt={visible.testing}
                playhead={playhead}
                follow={follow}
                onFollow={setFollow}
              />
              <details>
                <summary>Legend</summary>
                <small>
                  Grey dots are the raw GPS fixes. As the playhead passes them: blue moving, grey
                  stopped, orange dashed Unknown (movement seen but not yet lasting long enough to
                  count), yellow the range a backdate just relabelled; green Legs and purple Stays
                  appear when the splitter decides them. Saved GPS fixes: Leg Start and Stay Start
                  (white dot), Leg End and Stay End (black dot), each ringed green for a Leg and
                  purple for a Stay; Stay Centre (pink dot) and Checkpoint (yellow dot); the same
                  words are pills in the raw table. The pink circle is the Stay diameter around the
                  candidate's anchor.
                </small>
              </details>
              <Playback
                playing={playing}
                onPlaying={setPlaying}
                speedChoice={speedChoice}
                onSpeed={setSpeedChoice}
                jumpKind={jumpKind}
                onJumpKind={setJumpKind}
                playhead={playhead}
                last={answer.gpsFixes.length - 1}
                onPlayhead={setPlayhead}
                onNext={jumpToNext}
                reducedMotion={reducedMotion}
              />
            </>
          ) : (
            <p>
              {loading
                ? 'Loading.'
                : 'Load a range of raw GPS fixes to see them on the map and step through how they are consumed.'}
            </p>
          )}
        </div>
        <div className="status card">
          <h2>Status: how the GPS fixes are being consumed</h2>
          {ready ? (
            <>
              <StatePanel
                state={stateAt(trace, playhead)}
                visible={visible}
                playhead={playhead}
                total={answer.gpsFixes.length}
                time={gpsFix.time}
                gpsFixes={answer.gpsFixes}
              />
              <Chart
                title="Speed against time (kn), with the moving threshold, up to the playhead"
                yLabel="speed (kn)"
                data={speedSeries}
                xKey={`speed${String(answer.gpsFixes.length)}${answer.window.from}`}
                playheadSeconds={secondsAt}
                dark={dark}
              />
              <Chart
                title="Distance from the anchor of the Stay candidate being tested (m), with the Stay diameter"
                yLabel="distance (m)"
                data={anchorSeries}
                xKey={`anchor${String(visible.testing?.event.anchorIdx ?? -1)}-${String(visible.testing?.event.lastIdx ?? -1)}`}
                playheadSeconds={secondsAt}
                dark={dark}
              />
              <fieldset>
                <legend>Pause on</legend>
                {BREAKPOINTS.map((point) => (
                  <label key={point.id} style={{ marginRight: 12, display: 'inline-block' }}>
                    <input
                      type="checkbox"
                      checked={breaks.has(point.id)}
                      onChange={(event) => {
                        const next = new Set(breaks);
                        if (event.target.checked) {
                          next.add(point.id);
                        } else {
                          next.delete(point.id);
                        }
                        setBreaks(next);
                      }}
                    />{' '}
                    {point.label}
                  </label>
                ))}
              </fieldset>
            </>
          ) : (
            <p>Nothing consumed yet.</p>
          )}
        </div>
        <div className="output">
          <div className="card">
            {ready ? (
              <>
                <SegmentsOutput
                  visible={visible}
                  open={prefix === undefined ? undefined : prefix.openSegment}
                  liveStale={prefix !== undefined && prefix.k !== playhead + 1}
                  gpsFixes={answer.gpsFixes}
                  segmentEvents={segmentEvents}
                  checkpoints={checkpointIdxs}
                  unknown={unknownAt(trace, playhead)}
                  liveKind={liveKindOf(
                    prefix === undefined ? undefined : prefix.openSegment,
                    visible.segments,
                    trace.labelAt[playhead]?.movingSpanSeconds ?? 600,
                  )}
                  onJump={setPlayhead}
                  onShow={(longitude, latitude) => {
                    setFollow(false);
                    setFocus({ longitude, latitude, at: Date.now() });
                  }}
                />
                <details>
                  <summary>Compare with the stored (final) segments (on request)</summary>
                  <p>
                    <label>
                      <input
                        type="checkbox"
                        checked={showStored}
                        onChange={(event) => {
                          setShowStored(event.target.checked);
                        }}
                      />{' '}
                      Show the stored (final) segments on the map
                    </label>
                  </p>
                  <StoredList stored={answer.stored} />
                </details>
                <details>
                  <summary>Live run against the final result (on request)</summary>
                  <PrefixPanel
                    mode={mode}
                    onMode={setMode}
                    prefix={prefix}
                    scan={scan}
                    scanning={scanning}
                    step={scanStep}
                    onStep={setScanStep}
                    onScan={() => {
                      void scanWindow();
                    }}
                    onJump={setPlayhead}
                  />
                </details>
              </>
            ) : (
              <p>Nothing built yet.</p>
            )}
            {fields && settings ? (
              <details>
                <summary>
                  Threshold what-if and the diff against the stored segments (on request)
                </summary>
                <WhatIf
                  fields={fields}
                  overridden={answer?.thresholds.overridden ?? []}
                  loading={loading || !loaded}
                  changes={answer?.diff.changes ?? []}
                  unchanged={answer?.diff.unchanged ?? 0}
                  onField={(name, value) => {
                    setFields({ ...fields, [name]: value });
                  }}
                  onRerun={() => {
                    if (loaded) {
                      void runWindow(loaded.choice, fields);
                    }
                  }}
                  onReset={() => {
                    if (loaded) {
                      setFields(settings);
                      void runWindow(loaded.choice, settings);
                    }
                  }}
                />
              </details>
            ) : null}
          </div>
          <div className="card">
            {ready ? (
              <Timeline
                events={timeline}
                gpsFixes={answer.gpsFixes}
                playhead={playhead}
                kinds={kinds}
                keptToo={keptToo}
                onKinds={setKinds}
                onKeptToo={setKeptToo}
                onJump={setPlayhead}
              />
            ) : (
              <p>No events yet.</p>
            )}
          </div>
        </div>
      </div>
    </main>
  );
}
