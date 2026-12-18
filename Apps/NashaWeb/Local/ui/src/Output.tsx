// OUTPUT: what the splitter has built up to the playhead. Nothing here is drawn
// from the stored (final) segments.
import { useState } from 'react';
import { formatMetres, formatSeconds, formatTime, gpsFixRange } from './format';
import type { LiveKind } from './live';
import { coverage, endExtension, extensionText } from './overlap';
import { LABEL_TEXT, labelFor, localTime, savedFor, segmentKey } from './saved';
import type { Visible } from './visible';
import type { GpsFix, Segment, SegmentEvent } from './types';

interface OutputProps {
  visible: Visible;
  // The live run's open segment at this GPS fix: undefined while loading, null
  // when there is none.
  open: Segment | null | undefined;
  // The live run shown is for an earlier GPS fix: the next one is still
  // loading, so this one is dimmed, never hidden.
  liveStale: boolean;
  gpsFixes: readonly GpsFix[];
  // The splitter's own `segment` events, for the zones it looked up.
  segmentEvents: readonly SegmentEvent[];
  // GPS fix indexes of the checkpoints taken so far.
  checkpoints: readonly number[];
  // Unknown at this GPS fix: movement seen but not yet lasting as long as it
  // needs to; null when it is not Unknown that way.
  unknown: { seconds: number; spanSeconds: number } | null;
  // What the live run's open segment is, with Unknown while it has not decided:
  // never a stored kind.
  liveKind: LiveKind | undefined;
  onJump: (idx: number) => void;
  onShow: (longitude: number, latitude: number) => void;
}

interface RowProps {
  segment: Segment;
  label: string;
  gpsFixes: readonly GpsFix[];
  zones: { start: string | null; end: string | null };
  checkpoints: readonly number[];
  isOpen?: boolean;
  // The GPS fix index at which the splitter could decide this segment (closed
  // rows only).
  decidedAt?: number | undefined;
  expanded: boolean;
  onToggle: () => void;
  onJump: (idx: number) => void;
  onShow: (longitude: number, latitude: number) => void;
}

function Row({
  segment,
  label,
  gpsFixes,
  zones,
  checkpoints,
  isOpen = false,
  decidedAt,
  expanded,
  onToggle,
  onJump,
  onShow,
}: RowProps) {
  // An open segment has no end saved yet: its last GPS fix so far is not a
  // saved one.
  const saved = savedFor(segment, checkpoints).filter((item) => !(isOpen && item.role === 'last'));
  const counted = segment.gpsFixes - saved.filter((item) => item.role !== 'checkpoint').length;
  const extension = isOpen ? null : endExtension(segment, gpsFixes);
  return (
    <>
      <tr>
        <td>
          <button type="button" aria-expanded={expanded} onClick={onToggle}>
            {expanded ? '▾' : '▸'} {label}
          </button>
        </td>
        <td>
          {gpsFixRange(segment.firstIdx, segment.lastIdx)}
          {decidedAt === undefined ? '' : `, decided at idx ${String(decidedAt)}`}
        </td>
        <td>{formatTime(segment.start)}</td>
        <td>
          {formatTime(segment.end)}
          {extension ? <div className="extended">{extensionText(extension)}</div> : null}
        </td>
        <td>{segment.gpsFixes}</td>
        <td>{formatMetres(segment.distanceM)}</td>
        <td>{formatSeconds(segment.movingSeconds)}</td>
        <td>{formatSeconds(segment.stoppedSeconds)}</td>
      </tr>
      {expanded ? (
        <tr>
          <td colSpan={8}>
            <div className="saved">
              <strong>Saved GPS fixes of this {segment.kind}</strong> (the other {counted} are only
              counted into the sums):
              <ul>
                {saved.map((item) => {
                  const gpsFix = gpsFixes[item.idx];
                  const local = localTime(gpsFix, item.role === 'last' ? zones.end : zones.start);
                  const label = labelFor(segment.kind, item.role);
                  return (
                    <li key={`${item.role}${String(item.idx)}`}>
                      <button
                        type="button"
                        onClick={() => {
                          onJump(item.idx);
                        }}
                      >
                        Go to GPS fix idx {item.idx}
                      </button>{' '}
                      <button
                        type="button"
                        title="Centre the map here without moving the playhead (turns Follow off)"
                        aria-label={`Show the ${label} GPS fix idx ${String(item.idx)} on the map`}
                        disabled={!gpsFix}
                        onClick={() => {
                          if (gpsFix) {
                            onShow(gpsFix.longitude, gpsFix.latitude);
                          }
                        }}
                      >
                        Show on map
                      </button>{' '}
                      {gpsFix ? formatTime(gpsFix.time) : ''}
                      {local ? ` (local ${local})` : ''}: <strong>{label}</strong>,{' '}
                      {LABEL_TEXT[label]}
                      {item.role === 'last' && extension
                        ? `. The Stay's End time is later than this GPS fix: it ${extensionText(extension)}`
                        : ''}
                    </li>
                  );
                })}
                {segment.kind === 'Stay' && segment.centre ? (
                  <li>
                    <button
                      type="button"
                      title="Centre the map here without moving the playhead (turns Follow off)"
                      aria-label="Show the Stay Centre on the map"
                      onClick={() => {
                        const centre = segment.centre;
                        if (centre) {
                          onShow(centre.longitude, centre.latitude);
                        }
                      }}
                    >
                      Show on map
                    </button>{' '}
                    <strong>Stay Centre</strong> {segment.centre.latitude.toFixed(5)},{' '}
                    {segment.centre.longitude.toFixed(5)}, radius{' '}
                    {formatMetres(segment.radiusM ?? 0)}: {LABEL_TEXT['Stay Centre']}
                  </li>
                ) : null}
              </ul>
            </div>
          </td>
        </tr>
      ) : null}
    </>
  );
}

export function SegmentsOutput({
  visible,
  open,
  liveStale,
  gpsFixes,
  segmentEvents,
  checkpoints,
  unknown,
  liveKind,
  onJump,
  onShow,
}: OutputProps) {
  const [expanded, setExpanded] = useState<ReadonlySet<string>>(new Set());
  const dropped = visible.events.filter((item) => item.event.type === 'legDropped');
  const toggle = (id: string) => {
    const next = new Set(expanded);
    if (next.has(id)) {
      next.delete(id);
    } else {
      next.add(id);
    }
    setExpanded(next);
  };
  const zonesOf = (segment: Segment) => {
    const built = segmentEvents.find(
      (event) => event.kind === segment.kind && event.firstIdx === segment.firstIdx,
    );
    return { start: built?.startTimeZone ?? null, end: built?.endTimeZone ?? null };
  };
  const openId = open ? segmentKey(open) : '';
  const head = (
    <thead>
      <tr>
        <th scope="col">Kind</th>
        <th scope="col">Idx</th>
        <th scope="col">Start</th>
        <th scope="col">End</th>
        <th scope="col">GPS fixes</th>
        <th scope="col">Distance</th>
        <th scope="col">Moving</th>
        <th scope="col">Stopped</th>
      </tr>
    </thead>
  );
  const covered = coverage(visible.segments);
  const remaining = unknown ? Math.max(0, unknown.spanSeconds - unknown.seconds) : 0;
  return (
    <div>
      <h3>Built by the final run</h3>
      <p>
        <small>
          The splitter run over the whole window. A segment appears here at the GPS fix where the
          splitter could decide it (decided at), which can be later than its last GPS fix.
        </small>
      </p>
      {visible.segments.length === 0 ? (
        <p>Nothing built yet: step on to see Legs and Stays closed.</p>
      ) : (
        <table style={{ borderCollapse: 'collapse', fontSize: 13 }}>
          {head}
          <tbody>
            {visible.segments.map((segment) => (
              <Row
                key={segmentKey(segment)}
                decidedAt={visible.segmentDecidedAt.get(segmentKey(segment))}
                segment={segment}
                label={segment.kind}
                gpsFixes={gpsFixes}
                zones={zonesOf(segment)}
                checkpoints={checkpoints}
                expanded={expanded.has(segmentKey(segment))}
                onToggle={() => {
                  toggle(segmentKey(segment));
                }}
                onJump={onJump}
                onShow={onShow}
              />
            ))}
          </tbody>
        </table>
      )}
      {covered.segments > 0 ? (
        <p>
          <small>
            {covered.segments} segments hold {covered.distinct} GPS fixes: Legs {covered.legs},
            Stays {covered.stays}, of which {covered.shared} are in a Leg and a Stay (counted once;
            the rows add up to {covered.rowTotal}).
          </small>
        </p>
      ) : null}
      <p>
        Legs dropped: {dropped.length}. Checkpoints: {checkpoints.length}.
      </p>
      <h3>What a live run knows at this GPS fix</h3>
      <div className="live" style={{ opacity: liveStale ? 0.55 : 1 }}>
        <p>
          <small>
            The splitter run on the GPS fixes up to here only, as it would have run at that moment.
          </small>
        </p>
        {open === undefined ? (
          <p>Loading.</p>
        ) : open === null ? (
          <p>No open segment yet.</p>
        ) : (
          <table style={{ borderCollapse: 'collapse', fontSize: 13 }}>
            {head}
            <tbody>
              <Row
                key="live-open"
                segment={open}
                label={`${liveKind ?? open.kind} (open)`}
                gpsFixes={gpsFixes}
                zones={{ start: null, end: null }}
                checkpoints={checkpoints}
                isOpen
                expanded={expanded.has(openId)}
                onToggle={() => {
                  toggle(openId);
                }}
                onJump={onJump}
                onShow={onShow}
              />
            </tbody>
          </table>
        )}
        <p className="unknown-note">
          {liveKind === 'Unknown'
            ? `Unknown: moving for ${formatSeconds(unknown?.seconds ?? 0)} of the ${formatSeconds(unknown?.spanSeconds ?? 0)} needed${unknown ? `, ${formatSeconds(remaining)} more` : ''}. The live run has not yet decided Leg or Stay.`
            : ''}
        </p>
      </div>
    </div>
  );
}
