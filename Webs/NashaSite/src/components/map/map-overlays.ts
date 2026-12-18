/*
 * Module Name
 *
 *      map-overlays.ts
 *
 * Reference
 *
 *      docs/architecture/site/public-site-values.md
 *      docs/architecture/mapping/basemap-and-places.md
 *
 * Abstract
 *
 *      Which extra layers a site map draws: the Owner's display switches (GET
 *      /api/public/site) and the files the map token names. A switch is on only
 *      when its file is chosen; with no file the switch does nothing.
 *
 * Author
 *
 *      Navin Pai
 *
 */
// Nothing here reads a position.
import type { PublicSiteValues } from '../../lib/public-site/store';
import type { BasemapAccess } from './basemap-access';

export type MapAudience = 'public' | 'private';

// The file to draw, or null for a layer that stays off.
export interface MapOverlays {
  readonly geoNames: string | null;
  readonly seamap: string | null;
}

export const NO_OVERLAYS: MapOverlays = { geoNames: null, seamap: null };

function named(file: string | null | undefined): string | null {
  return typeof file === 'string' && file !== '' ? file : null;
}

export function chosenOverlays(
  access: Pick<BasemapAccess, 'geoNamesFile' | 'seamapFile'> | null,
  values: PublicSiteValues,
  audience: MapAudience,
): MapOverlays {
  if (access === null) {
    return NO_OVERLAYS;
  }
  const wantGeoNames =
    audience === 'public' ? values.geoNamesPublic : values.geoNamesPrivate;
  const wantSeamap =
    audience === 'public' ? values.seamapPublic : values.seamapPrivate;
  return {
    geoNames: wantGeoNames ? named(access.geoNamesFile) : null,
    seamap: wantSeamap ? named(access.seamapFile) : null,
  };
}

export function sameOverlays(a: MapOverlays, b: MapOverlays): boolean {
  return a.geoNames === b.geoNames && a.seamap === b.seamap;
}
