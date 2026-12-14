// The playback controls, directly under the map.
import { gpsFixIdx, idxSpan } from './format';
import { REAL_TIME_FACTORS, RATES } from './playback';
import { TIMELINE_KINDS } from './trace';
import type { EventKind } from './types';

interface Props {
  playing: boolean;
  onPlaying: (playing: boolean) => void;
  speedChoice: string;
  onSpeed: (choice: `rate:${number}` | `real:${number}`) => void;
  jumpKind: EventKind | '';
  onJumpKind: (kind: EventKind | '') => void;
  playhead: number;
  last: number;
  onPlayhead: (idx: number) => void;
  onNext: () => void;
  reducedMotion: boolean;
}

export function Playback({
  playing,
  onPlaying,
  speedChoice,
  onSpeed,
  jumpKind,
  onJumpKind,
  playhead,
  last,
  onPlayhead,
  onNext,
  reducedMotion,
}: Props) {
  return (
    <section>
      <p>
        <button
          type="button"
          onClick={() => {
            onPlaying(!playing);
          }}
        >
          {playing ? 'Pause' : 'Play'}
        </button>{' '}
        <button
          type="button"
          onClick={() => {
            onPlaying(false);
            onPlayhead(playhead - 1);
          }}
        >
          Back one GPS fix
        </button>{' '}
        <button
          type="button"
          onClick={() => {
            onPlaying(false);
            onPlayhead(playhead + 1);
          }}
        >
          Step one GPS fix
        </button>{' '}
        <button type="button" onClick={onNext}>
          Next event
        </button>{' '}
        <label>
          of kind{' '}
          <select
            value={jumpKind}
            onChange={(event) => {
              onJumpKind(event.target.value as EventKind | '');
            }}
          >
            <option value="">any notable</option>
            {TIMELINE_KINDS.map((kind) => (
              <option key={kind.kind} value={kind.kind}>
                {kind.label}
              </option>
            ))}
          </select>
        </label>{' '}
        <label>
          Speed{' '}
          <select
            value={speedChoice}
            onChange={(event) => {
              onSpeed(event.target.value as `rate:${number}` | `real:${number}`);
            }}
          >
            {RATES.map((rate) => (
              <option key={rate} value={`rate:${String(rate)}`}>
                {rate} GPS fixes per second
              </option>
            ))}
            {REAL_TIME_FACTORS.map((factor) => (
              <option key={factor} value={`real:${String(factor)}`}>
                real time x {factor}
              </option>
            ))}
          </select>
        </label>
      </p>
      <p>
        <output aria-live="off">{gpsFixIdx(playhead)}</output> <small>({idxSpan(last + 1)})</small>
        <input
          type="range"
          aria-label={`Scrubber over the accepted GPS fixes, ${idxSpan(last + 1)}`}
          min={0}
          max={last}
          value={playhead}
          onChange={(event) => {
            onPlaying(false);
            onPlayhead(Number(event.target.value));
          }}
          style={{ width: '100%' }}
        />
      </p>
      <p>
        <small>
          Keys: space plays or pauses, left and right step (shift for 10), n goes to the next event.
          {reducedMotion ? ' Reduced motion: the map jumps.' : ''} Nothing plays until you press
          Play.
        </small>
      </p>
    </section>
  );
}
