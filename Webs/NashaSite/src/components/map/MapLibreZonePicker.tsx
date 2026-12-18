/*
 * Module Name
 *
 *      MapLibreZonePicker.tsx
 *
 * Abstract
 *
 *      The MapLibre map for placing a privacy zone: click to set the centre,
 *      the circle is drawn to scale as a GeoJSON polygon.
 *
 * Author
 *
 *      Navin Pai
 *
 */
// Loaded on demand by ZonePickerMap, so the map library is not in the settings
// page's bundle until a zone dialog opens.
import 'maplibre-gl/dist/maplibre-gl.css';
import './map.css';
import {
  AttributionControl,
  Map as MapLibreMap,
  NavigationControl,
  ScaleControl,
} from 'maplibre-gl';
import { useEffect, useRef, useState } from 'react';
import { BROWSER_START_ZOOM } from './browser-position';
import { toLngLatBounds } from './fit';
import { resolveBasemapUrl } from './style';
import { withBasemapToken } from './basemap-access';
import {
  basemapTokenFor,
  DEFAULT_TILES_FILE,
  setBasemapToken,
} from './pmtiles-registry';
import { registerPmtiles } from './register-pmtiles';
import { buildZoneStyle, ZONE_SOURCE } from './zone-style';
import {
  boundsInside,
  ringBounds,
  zoneGeoJson,
  zoneRing,
  type ZoneGeoJson,
} from './zone-geo';
import type { Bounds, ZonePickerProps } from './types';

const FIT_PADDING = 32;
const FIT_MAX_ZOOM = 12;
const MAX_ZOOM = 16;
// With no zone yet the whole world shows; the Owner zooms in. No position is
// assumed or fetched.
const WORLD_CENTRE: [number, number] = [0, 20];
const WORLD_ZOOM = 1.2;

function prefersReducedMotion(): boolean {
  return window.matchMedia('(prefers-reduced-motion: reduce)').matches;
}

function viewOf(map: MapLibreMap): Bounds {
  const view = map.getBounds();
  return [view.getWest(), view.getSouth(), view.getEast(), view.getNorth()];
}

interface DataSource {
  setData: (data: ZoneGeoJson) => void;
}

export default function MapLibreZonePicker(props: ZonePickerProps) {
  const {
    theme,
    basemapUrl,
    basemapToken,
    basemapTilesFile = DEFAULT_TILES_FILE,
    label,
  } = props;
  const containerRef = useRef<HTMLDivElement>(null);
  const mapRef = useRef<MapLibreMap | null>(null);
  // The map's own handlers read the newest props through this, so they never go
  // stale.
  const latest = useRef(props);
  const shownTheme = useRef(theme);
  // 'browser' once the view started at the browser's position; a plain word for
  // tests and nothing else, never a coordinate.
  const startShown = useRef<'world' | 'browser'>('world');
  const [startView, setStartView] = useState<'world' | 'browser'>('world');
  // A person who has panned or zoomed is not moved when the position arrives
  // late.
  const touched = useRef(false);
  useEffect(() => {
    latest.current = props;
  });

  useEffect(() => {
    const container = containerRef.current;
    if (container === null) {
      return undefined;
    }
    const initial = latest.current;
    const base = resolveBasemapUrl(initial.basemapUrl, window.location.href);
    const tilesFile = initial.basemapTilesFile ?? DEFAULT_TILES_FILE;
    const initialStart =
      initial.centre === null ? (initial.startView ?? null) : null;
    startShown.current = initialStart === null ? 'world' : 'browser';
    setStartView(startShown.current);
    let map: MapLibreMap;
    try {
      registerPmtiles(base, tilesFile, initial.basemapToken ?? '');
      map = new MapLibreMap({
        container,
        style: buildZoneStyle(
          initial.theme,
          base,
          tilesFile,
          zoneGeoJson(initial.centre, initial.radiusNm),
        ),
        maxZoom: MAX_ZOOM,
        center:
          initialStart === null
            ? WORLD_CENTRE
            : [initialStart.lon, initialStart.lat],
        zoom: initialStart === null ? WORLD_ZOOM : BROWSER_START_ZOOM,
        transformRequest: (url) => ({
          url: withBasemapToken(url, base, basemapTokenFor(base)),
        }),
        attributionControl: false,
        dragRotate: false,
        pitchWithRotate: false,
        fadeDuration: prefersReducedMotion() ? 0 : 300,
      });
    } catch {
      // No WebGL or a blocked worker: the dialog falls back to the number
      // fields.
      initial.onProblem(true);
      return undefined;
    }
    map.touchZoomRotate.disableRotation();
    map.keyboard.disableRotation();
    map.addControl(new AttributionControl({ compact: false }), 'bottom-right');
    map.addControl(
      new NavigationControl({ showCompass: false, visualizePitch: false }),
      'top-right',
    );
    map.addControl(new ScaleControl({ unit: 'nautical' }), 'bottom-left');
    if (initial.centre !== null && initial.radiusNm !== null) {
      const box = ringBounds(
        zoneRing(initial.centre.lon, initial.centre.lat, initial.radiusNm),
      );
      map.fitBounds(toLngLatBounds(box), {
        padding: FIT_PADDING,
        maxZoom: FIT_MAX_ZOOM,
        animate: false,
      });
    } else if (initial.centre !== null) {
      map.jumpTo({ center: [initial.centre.lon, initial.centre.lat], zoom: 8 });
    }
    map.on('dragstart', () => {
      touched.current = true;
    });
    map.on('zoomstart', (event) => {
      if ('originalEvent' in event) {
        touched.current = true;
      }
    });
    map.on('click', (event) => {
      latest.current.onPick(event.lngLat.lng, event.lngLat.lat);
    });
    map.getCanvas().style.cursor = 'crosshair';
    // A refused token or a missing file is reported, never swallowed; the
    // dialog says it in plain words.
    map.on('error', () => {
      latest.current.onProblem(false);
    });
    const canvas = map.getCanvas();
    canvas.setAttribute('role', 'application');
    canvas.setAttribute('aria-label', latest.current.label);
    const resize = new ResizeObserver(() => {
      map.resize();
    });
    resize.observe(container);
    mapRef.current = map;
    return () => {
      resize.disconnect();
      map.remove();
      mapRef.current = null;
    };
  }, []);

  useEffect(() => {
    setBasemapToken(
      resolveBasemapUrl(basemapUrl, window.location.href),
      basemapToken ?? '',
    );
  }, [basemapUrl, basemapToken]);

  // A theme change swaps the basemap; the zone's data goes with the new style.
  useEffect(() => {
    const map = mapRef.current;
    if (map === null || shownTheme.current === theme) {
      return;
    }
    shownTheme.current = theme;
    const base = resolveBasemapUrl(basemapUrl, window.location.href);
    registerPmtiles(base, basemapTilesFile, basemapToken ?? '');
    map.setStyle(
      buildZoneStyle(
        theme,
        base,
        basemapTilesFile,
        zoneGeoJson(latest.current.centre, latest.current.radiusNm),
      ),
    );
    // eslint-disable-next-line react-hooks/exhaustive-deps -- only a theme change restyles
  }, [theme]);

  // The position can arrive after the map is up: centre there once, only while
  // nothing is placed or touched.
  const startLon = props.startView?.lon;
  const startLat = props.startView?.lat;
  useEffect(() => {
    const map = mapRef.current;
    if (
      map === null ||
      startLon === undefined ||
      startLat === undefined ||
      startShown.current === 'browser' ||
      touched.current ||
      latest.current.centre !== null
    ) {
      return;
    }
    startShown.current = 'browser';
    setStartView('browser');
    map.jumpTo({ center: [startLon, startLat], zoom: BROWSER_START_ZOOM });
  }, [startLon, startLat]);

  // The marker and circle follow the fields; the view moves only when what
  // changed has left it.
  const { centre, radiusNm } = props;
  const centreLon = centre?.lon;
  const centreLat = centre?.lat;
  useEffect(() => {
    const map = mapRef.current;
    if (map === null) {
      return;
    }
    const data = zoneGeoJson(
      centreLon === undefined || centreLat === undefined
        ? null
        : { lon: centreLon, lat: centreLat },
      radiusNm,
    );
    const source = map.getSource(ZONE_SOURCE) as unknown as
      DataSource | undefined;
    source?.setData(data);
    if (centreLon === undefined || centreLat === undefined) {
      return;
    }
    const view = viewOf(map);
    const animate = !prefersReducedMotion();
    if (radiusNm !== null) {
      const box = ringBounds(zoneRing(centreLon, centreLat, radiusNm));
      if (!boundsInside(box, view)) {
        map.fitBounds(toLngLatBounds(box), {
          padding: FIT_PADDING,
          maxZoom: FIT_MAX_ZOOM,
          animate,
        });
      }
    } else if (
      !boundsInside([centreLon, centreLat, centreLon, centreLat], view)
    ) {
      map.easeTo({
        center: [centreLon, centreLat],
        duration: animate ? 500 : 0,
      });
    }
  }, [centreLon, centreLat, radiusNm]);

  return (
    <div className="nasha-map nasha-map--zone" data-start-view={startView}>
      <div
        ref={containerRef}
        className="nasha-map__canvas"
        aria-label={label}
      />
    </div>
  );
}
