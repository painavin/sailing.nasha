/*
 * Module Name
 *
 *      ZoneDialog.tsx
 *
 * Abstract
 *
 *      The dialog that adds or changes a privacy zone: a map to click the
 *      centre on, with the same position as plain number fields (a keyboard or
 *      screen-reader user cannot click a map).
 *
 * Author
 *
 *      Navin Pai
 *
 */
// The position is the owner's own and is shown only here, to the signed-in
// Owner; it is never logged, put in a URL or stored beyond the settings save.
import {
  useEffect,
  useId,
  useRef,
  useState,
  type ChangeEvent,
  type ReactNode,
} from 'react';
import type { BasemapAccess } from '../../map/basemap-access';
import {
  browserPosition,
  pageGeolocation,
  type StartView,
} from '../../map/browser-position';
import { sharedBasemapAccess } from '../../map/basemap-warm';
import type { ZonePickerProps } from '../../map/types';
import { useTheme } from '../../map/use-environment';
import { useRenewedBasemap } from '../../map/use-renewed-basemap';
import ZonePickerMap from '../../map/ZonePickerMap';
import { ZONE_MAX_RADIUS_NM, ZONE_MIN_RADIUS_NM, type Zone } from './model';
import { button, field } from './ui';
import {
  centreOf,
  pickedDraft,
  problemOf,
  radiusText,
  radiusToSlider,
  shapeOf,
  SLIDER_MAX,
  sliderToRadius,
  zoneOf,
  type Draft,
} from './zone-draft';

export const MAP_UNAVAILABLE =
  'The map could not load; enter the position as numbers.';
export const MAP_PARTIAL =
  'The map could not load all of its pieces. You can still enter the position as numbers.';

export interface ZoneDialogViewProps {
  title: string;
  draft: Draft;
  problem: string | null;
  // The map, or the note that says why there is none.
  mapSlot: ReactNode;
  mapNote: string | null;
  onChange: (part: keyof Draft, value: string) => void;
  onSlide: (position: number) => void;
  onSubmit: () => void;
  onCancel: () => void;
}

const FIELD_ID = (base: string, part: string) => `${base}-${part}`;

// Everything the dialog shows, as markup only, so it renders in a test with a
// stand-in for the map.
export function ZoneDialogView(props: ZoneDialogViewProps) {
  const {
    title,
    draft,
    problem,
    mapSlot,
    mapNote,
    onChange,
    onSlide,
    onSubmit,
    onCancel,
  } = props;
  const base = useId();
  const shape = shapeOf(draft);
  const set = (part: keyof Draft) => (event: ChangeEvent<HTMLInputElement>) => {
    onChange(part, event.target.value);
  };
  return (
    <form
      className="flex flex-col gap-3"
      onSubmit={(event) => {
        event.preventDefault();
        onSubmit();
      }}
    >
      <h2 className="text-lg font-semibold">{title}</h2>
      <div className="h-72 overflow-hidden rounded-md border border-line max-sm:h-64">
        {mapSlot}
      </div>
      <p id={FIELD_ID(base, 'hint')} className="text-sm text-ink-muted">
        Click the map to place the centre, and click again to move it. The
        circle shows the radius to scale. You can also type the position below.
      </p>
      {mapNote === null ? null : (
        <p role="status" className="text-sm font-semibold text-ink">
          {mapNote}
        </p>
      )}
      <div className="grid gap-3 sm:grid-cols-2">
        <div className="flex flex-col gap-1 sm:col-span-2">
          <label
            htmlFor={FIELD_ID(base, 'name')}
            className="text-sm font-semibold"
          >
            Name
          </label>
          <input
            id={FIELD_ID(base, 'name')}
            type="text"
            value={draft.name}
            onChange={set('name')}
            maxLength={60}
            className={field}
            autoComplete="off"
            autoFocus
          />
        </div>
        <div className="flex flex-col gap-1">
          <label
            htmlFor={FIELD_ID(base, 'lat')}
            className="text-sm font-semibold"
          >
            Latitude (-90 to 90)
          </label>
          <input
            id={FIELD_ID(base, 'lat')}
            type="text"
            inputMode="decimal"
            value={draft.lat}
            onChange={set('lat')}
            className={field}
            autoComplete="off"
          />
        </div>
        <div className="flex flex-col gap-1">
          <label
            htmlFor={FIELD_ID(base, 'lon')}
            className="text-sm font-semibold"
          >
            Longitude (-180 to 180)
          </label>
          <input
            id={FIELD_ID(base, 'lon')}
            type="text"
            inputMode="decimal"
            value={draft.lon}
            onChange={set('lon')}
            className={field}
            autoComplete="off"
          />
        </div>
        <div className="flex flex-col gap-1 sm:col-span-2">
          <label
            htmlFor={FIELD_ID(base, 'radius')}
            className="text-sm font-semibold"
          >
            Radius (nautical miles)
          </label>
          <div className="flex items-center gap-3">
            <input
              id={FIELD_ID(base, 'radius')}
              type="text"
              inputMode="decimal"
              value={draft.radius}
              onChange={set('radius')}
              className={`${field} w-28`}
              autoComplete="off"
            />
            <input
              type="range"
              min={0}
              max={SLIDER_MAX}
              step={1}
              value={radiusToSlider(draft.radius)}
              onChange={(event) => {
                onSlide(Number(event.target.value));
              }}
              aria-label="Radius slider"
              aria-describedby={FIELD_ID(base, 'radius-help')}
              {...(shape === null
                ? {}
                : { 'aria-valuetext': radiusText(shape.radiusNm) })}
              className="min-w-0 flex-1 accent-teal-700 dark:accent-teal-300"
            />
          </div>
          <p
            id={FIELD_ID(base, 'radius-help')}
            className="text-xs text-ink-muted"
          >
            From {String(ZONE_MIN_RADIUS_NM)} to {String(ZONE_MAX_RADIUS_NM)}{' '}
            nautical miles; the slider moves in coarse steps, so type for an
            exact value.
          </p>
        </div>
      </div>
      {problem === null ? null : (
        <p
          role="alert"
          className="font-semibold text-red-800 dark:text-red-300"
        >
          {problem}
        </p>
      )}
      <div className="flex gap-2">
        <button type="submit" className={button}>
          Save zone
        </button>
        <button type="button" className={button} onClick={onCancel}>
          Cancel
        </button>
      </div>
    </form>
  );
}

type Access =
  | { phase: 'loading' }
  | { phase: 'failed' }
  | { phase: 'ready'; first: BasemapAccess };

// The basemap token is fetched when the dialog opens, never before; a failure
// leaves the number fields working.
function useAccess(): Access {
  const [access, setAccess] = useState<Access>({ phase: 'loading' });
  useEffect(() => {
    let gone = false;
    void sharedBasemapAccess().then((result) => {
      if (gone) {
        return;
      }
      setAccess(
        result.ok
          ? { phase: 'ready', first: result.data }
          : { phase: 'failed' },
      );
    });
    return () => {
      gone = true;
    };
  }, []);
  return access;
}

export interface ZoneDialogProps {
  title: string;
  initial: Draft;
  // The other zones, for the duplicate-name rule.
  others: readonly Zone[];
  onSave: (zone: Zone) => void;
  onCancel: () => void;
  // True for a new zone: ask the browser where it is, once, to start the map
  // there. Never for an edit.
  startNearBrowser?: boolean;
  // The map to show; a test passes a stand-in.
  renderMap?: (props: ZonePickerProps) => ReactNode;
}

export function ZoneDialog(props: ZoneDialogProps) {
  const {
    title,
    initial,
    others,
    onSave,
    onCancel,
    startNearBrowser = false,
    renderMap,
  } = props;
  const ref = useRef<HTMLDialogElement>(null);
  const cancelRef = useRef(onCancel);
  useEffect(() => {
    cancelRef.current = onCancel;
  });
  const [draft, setDraft] = useState<Draft>(initial);
  const [problem, setProblem] = useState<string | null>(null);
  const [mapProblem, setMapProblem] = useState<'none' | 'partial' | 'fatal'>(
    'none',
  );
  // The map mounts after the dialog is open, so it measures a visible box.
  const [opened, setOpened] = useState(false);
  const theme = useTheme();
  const access = useAccess();
  const [start, setStart] = useState<StartView | null>(null);
  const basemap = useRenewedBasemap(
    access.phase === 'ready' ? access.first : null,
  );

  // Once, after the dialog is open, so the browser's prompt never comes before
  // it; the answer only sets the map's view.
  useEffect(() => {
    if (!startNearBrowser) {
      return undefined;
    }
    let live = true;
    void browserPosition(pageGeolocation()).then((found) => {
      if (live) {
        setStart(found);
      }
    });
    return () => {
      live = false;
    };
  }, [startNearBrowser]);

  useEffect(() => {
    const dialog = ref.current;
    if (dialog === null) {
      return undefined;
    }
    const opener =
      document.activeElement instanceof HTMLElement
        ? document.activeElement
        : null;
    dialog.showModal();
    setOpened(true);
    // Escape asks to close; the editor owns whether the dialog is there, so the
    // browser is not left to close it.
    const handleCancel = (event: Event) => {
      event.preventDefault();
      cancelRef.current();
    };
    dialog.addEventListener('cancel', handleCancel);
    return () => {
      dialog.removeEventListener('cancel', handleCancel);
      if (dialog.open) {
        dialog.close();
      }
      if (opener?.isConnected === true) {
        opener.focus();
      }
    };
  }, []);

  const centre = centreOf(draft);
  const mapProps: ZonePickerProps | null =
    basemap === null
      ? null
      : {
          theme,
          basemapUrl: basemap.baseUrl,
          basemapToken: basemap.token,
          basemapTilesFile: basemap.tilesFile,
          centre,
          startView: start,
          radiusNm: shapeOf(draft)?.radiusNm ?? null,
          onPick: (lon, lat) => {
            setDraft((current) => pickedDraft(current, lon, lat));
          },
          onProblem: (fatal) => {
            setMapProblem((current) =>
              fatal ? 'fatal' : current === 'fatal' ? current : 'partial',
            );
          },
          label:
            'Map for placing the zone centre. Click to set it. The latitude and longitude fields below do the same.',
        };
  const unavailable = access.phase === 'failed' || mapProblem === 'fatal';
  let mapSlot: ReactNode = (
    <p className="p-3 text-sm text-ink-muted">Loading the map…</p>
  );
  if (unavailable) {
    mapSlot = <p className="p-3 text-sm text-ink-muted">No map.</p>;
  } else if (opened && mapProps !== null) {
    mapSlot =
      renderMap === undefined ? (
        <ZonePickerMap {...mapProps} />
      ) : (
        renderMap(mapProps)
      );
  }
  let mapNote: string | null = null;
  if (unavailable) {
    mapNote = MAP_UNAVAILABLE;
  } else if (mapProblem === 'partial') {
    mapNote = MAP_PARTIAL;
  }

  return (
    <dialog
      ref={ref}
      aria-label={title}
      className="m-auto w-[min(48rem,100%)] overflow-y-auto rounded-xl border border-line bg-surface p-4 text-ink backdrop:bg-black/50 max-sm:m-0 max-sm:h-full max-sm:max-h-none max-sm:w-full max-sm:max-w-none max-sm:rounded-none"
    >
      <ZoneDialogView
        title={title}
        draft={draft}
        problem={problem}
        mapSlot={mapSlot}
        mapNote={mapNote}
        onChange={(part, value) => {
          setDraft((current) => ({ ...current, [part]: value }));
        }}
        onSlide={(position) => {
          setDraft((current) => ({
            ...current,
            radius: String(sliderToRadius(position)),
          }));
        }}
        onSubmit={() => {
          const found = problemOf(draft, others);
          if (found !== null) {
            setProblem(found);
            return;
          }
          onSave(zoneOf(draft));
        }}
        onCancel={onCancel}
      />
    </dialog>
  );
}
