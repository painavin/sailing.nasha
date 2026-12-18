/*
 * Module Name
 *
 *      PlayCard.tsx
 *
 * Abstract
 *
 *      The Play card: play and pause, speed, colour by speed, and a scrubber
 *      over the picked passage in the boat's local time. The map's playhead
 *      marker is driven from the same time by the page.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import { useId } from 'react';
import { FRAME } from './layout';
import {
  boatTime,
  formatDegrees,
  formatKnots,
  PLAY_SPEEDS,
  type Motion,
} from './playback';
import type { Player } from './use-player';

interface Props {
  title: string;
  startMs: number;
  endMs: number;
  player: Player;
  motion: Motion | null;
  colourBySpeed: boolean;
  onColourBySpeed: (on: boolean) => void;
  timeZone: string;
  // When there is no passage to play: said plainly in the same card, with no
  // controls.
  message?: string | null;
  // How the scrubber's time is written, when it is not the real time (the
  // season timelapse maps it to each Leg's real time).
  formatTime?: (ms: number) => string;
  // Scrubber positions (ms) to tick, such as the joins between Legs; decoration
  // only.
  marks?: readonly number[];
}

export function PlayCard({
  title,
  startMs,
  endMs,
  player,
  motion,
  colourBySpeed,
  onColourBySpeed,
  timeZone,
  message = null,
  formatTime,
  marks = [],
}: Props) {
  const headingId = useId();
  const timeText = formatTime ?? ((ms: number) => boatTime(ms, timeZone));
  if (message !== null) {
    return (
      <section
        aria-labelledby={headingId}
        data-card="play"
        className={FRAME.play}
      >
        <h2 id={headingId} className="eyebrow text-ink-muted">
          Play the voyage
        </h2>
        <p className="mt-3 text-sm text-ink-muted">{message}</p>
      </section>
    );
  }
  return (
    <section
      aria-labelledby={headingId}
      data-card="play"
      className={FRAME.play}
    >
      <div className="flex items-baseline justify-between gap-3">
        <h2 id={headingId} className="eyebrow text-ink-muted">
          Play the voyage
        </h2>
        <p className="text-sm text-ink-muted tabular-nums">
          {title} · {formatKnots(motion?.speedKn ?? null)} ·{' '}
          {formatDegrees(motion?.courseDeg ?? null)}
        </p>
      </div>
      <div className="mt-3 flex flex-wrap items-center gap-x-3 gap-y-2">
        <button
          type="button"
          onClick={player.toggle}
          aria-label={player.playing ? 'Pause playback' : 'Play'}
          className="grid size-11 shrink-0 place-items-center rounded-full bg-ink text-page focus-visible:outline-3 focus-visible:outline-offset-2 focus-visible:outline-accent"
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
        <div
          role="radiogroup"
          aria-label="Playback speed"
          className="inline-flex rounded-full border border-line p-0.5"
        >
          {PLAY_SPEEDS.map((speed) => (
            <button
              key={speed}
              type="button"
              role="radio"
              aria-checked={player.speed === speed}
              onClick={() => {
                player.setSpeed(speed);
              }}
              className={`min-w-11 rounded-full px-2.5 py-1.5 text-sm font-semibold tabular-nums focus-visible:outline-3 focus-visible:outline-offset-2 focus-visible:outline-accent ${player.speed === speed ? 'bg-ink text-page' : 'text-ink-muted hover:text-ink'}`}
            >
              {speed}×
            </button>
          ))}
        </div>
        <label className="flex items-center gap-2 text-sm font-medium">
          <input
            type="checkbox"
            checked={colourBySpeed}
            onChange={(event) => {
              onColourBySpeed(event.target.checked);
            }}
            className="size-4 accent-[var(--color-accent)]"
          />
          Colour by speed
        </label>
      </div>
      <div className="relative mt-3">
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
          aria-valuetext={timeText(player.timeMs)}
          className="h-2 w-full min-w-0 cursor-pointer accent-[var(--color-accent)]"
        />
        {marks.length > 0 && endMs > startMs && (
          <div
            aria-hidden="true"
            className="pointer-events-none absolute inset-x-0 top-0 h-2"
          >
            {marks.map((mark) => (
              <span
                key={mark}
                data-mark=""
                className="absolute top-0 h-2 w-0.5 -translate-x-1/2 bg-ink"
                style={{
                  left: `${(((mark - startMs) / (endMs - startMs)) * 100).toFixed(3)}%`,
                }}
              />
            ))}
          </div>
        )}
      </div>
      <div className="mt-1 flex justify-between gap-2 text-xs text-ink-muted tabular-nums">
        <span>{timeText(startMs)}</span>
        <span className="font-semibold text-ink">
          Boat time {timeText(player.timeMs)}
        </span>
        <span>{timeText(endMs)}</span>
      </div>
    </section>
  );
}
