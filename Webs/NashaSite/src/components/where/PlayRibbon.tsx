/*
 * Module Name
 *
 *      PlayRibbon.tsx
 *
 * Abstract
 *
 *      The Play ribbon: the phone's Play card, laid over the bottom of the map.
 *
 * Author
 *
 *      Navin Pai
 *
 */
// It drives the same player as the card (play and pause, speed, the scrubber,
// the boat time); the card is hidden below the lg breakpoint and the ribbon
// exists only there.
import { PLAY_SPEEDS, type PlaySpeed } from './playback';
import type { Player } from './use-player';

interface Props {
  startMs: number;
  endMs: number;
  player: Player;
  // How the scrubber's time is written; the same function the Play card is
  // given.
  formatTime: (ms: number) => string;
}

const FOCUS =
  'focus-visible:outline-3 focus-visible:outline-offset-2 focus-visible:outline-accent';

function nextSpeed(speed: PlaySpeed): PlaySpeed {
  return (
    PLAY_SPEEDS[(PLAY_SPEEDS.indexOf(speed) + 1) % PLAY_SPEEDS.length] ?? speed
  );
}

export function PlayRibbon({ startMs, endMs, player, formatTime }: Props) {
  return (
    <section
      aria-label="Voyage controls"
      data-ribbon="play"
      className="absolute inset-x-2 bottom-8 z-10 rounded-2xl border border-line bg-surface px-2 pt-1.5 pb-1 shadow-lg lg:hidden"
    >
      <div className="flex items-center gap-2">
        <button
          type="button"
          onClick={player.toggle}
          aria-label={player.playing ? 'Pause playback' : 'Play'}
          className={`grid size-11 shrink-0 place-items-center rounded-full bg-ink text-page ${FOCUS}`}
        >
          <svg
            viewBox="0 0 24 24"
            className="size-5"
            fill="currentColor"
            aria-hidden="true"
          >
            {player.playing ? (
              <path d="M7 5h3.5v14H7zM13.5 5H17v14h-3.5z" />
            ) : (
              <path d="M8 5v14l11-7z" />
            )}
          </svg>
        </button>
        <input
          type="range"
          min={startMs}
          max={endMs}
          step={1000}
          value={player.timeMs}
          onChange={(event) => {
            player.setTimeMs(Number(event.target.value));
          }}
          aria-label="Voyage time"
          aria-valuetext={formatTime(player.timeMs)}
          className="h-11 min-w-0 flex-1 cursor-pointer accent-[var(--color-accent)]"
        />
        <button
          type="button"
          onClick={() => {
            player.setSpeed(nextSpeed(player.speed));
          }}
          aria-label={`Playback speed ${player.speed.toString()}×. Change speed`}
          className={`min-h-11 min-w-11 shrink-0 rounded-full border border-line px-2 text-sm font-semibold tabular-nums ${FOCUS}`}
        >
          {player.speed}×
        </button>
      </div>
      <p className="text-center text-xs text-ink-muted tabular-nums">
        Boat time{' '}
        <span className="font-semibold text-ink">
          {formatTime(player.timeMs)}
        </span>
      </p>
    </section>
  );
}
