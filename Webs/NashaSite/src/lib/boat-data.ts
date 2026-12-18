/*
 * Module Name
 *
 *      boat-data.ts
 *
 * Reference
 *
 *      docs/architecture/boat/boat-data.md section 1
 *
 * Abstract
 *
 *      The front end's boat data contract. Screens read only `boatData`; Phase
 *      4a swaps the implementation.
 *
 * Author
 *
 *      Navin Pai
 *
 */
// Contract and the placeholder rules: boat-data.

/** A WGS 84 position in decimal degrees. */
export interface GeoPoint {
  readonly lat: number;
  readonly lon: number;
}

/**
 * boat-data section 1 power figures for today: solar made and power used since
 * local midnight, and the house bank.
 */
export interface PowerToday {
  readonly solarKwh: number;
  readonly usedKwh: number;
  readonly batteryPercent: number;
}

/**
 * The parts of the boat data that are still placeholders; lifetime stats are
 * real and live in lifetime-stats.ts.
 */
export type SampleFeature = 'powerToday' | 'regionMap';

export interface BoatDataSource {
  /**
   * Per feature: true while it shows placeholder values. Every screen showing
   * one must carry the "Sample data" label.
   */
  readonly sample: Readonly<Record<SampleFeature, boolean>>;
  getPowerToday(signal?: AbortSignal): Promise<PowerToday>;
}

export const SAMPLE_DATA_LABEL = 'Sample data';

export function sampleDataLabel(
  source: Pick<BoatDataSource, 'sample'>,
  feature: SampleFeature,
): string | undefined {
  return source.sample[feature] ? SAMPLE_DATA_LABEL : undefined;
}

// Front-end twin of NashaLib/Boat/PlaceholderBoatData (back end comes later).
// Never feeds alarms, maintenance or exports; the front end has none of those,
// and the back end must keep it that way.
export class PlaceholderBoatData implements BoatDataSource {
  readonly sample = { powerToday: true, regionMap: true } as const;

  getPowerToday(): Promise<PowerToday> {
    return Promise.resolve({ solarKwh: 3.4, usedKwh: 2.9, batteryPercent: 86 });
  }
}

export const boatData: BoatDataSource = new PlaceholderBoatData();
