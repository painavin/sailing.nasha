// The front end's boat data contract. Screens read only `boatData`; Phase 4a swaps the implementation.
// Contract and the placeholder rules (plan §1 point 5): docs/architecture/boat-data.md.

/** A WGS 84 position in decimal degrees. */
export interface GeoPoint {
  readonly lat: number;
  readonly lon: number;
}

/** The public season track for the L8 teaser: server-simplified, delayed and privacy-trimmed (S3–S5, S9). */
export interface SeasonTrack {
  readonly season: string;
  readonly points: readonly GeoPoint[];
}

/** S1 power figures for today: solar made and power used since local midnight, and the house bank. */
export interface PowerToday {
  readonly solarKwh: number;
  readonly usedKwh: number;
  readonly batteryPercent: number;
}

/** The parts of the boat data that are still placeholders; lifetime stats are real and live in lifetime-stats.ts. */
export type SampleFeature = 'seasonTrack' | 'powerToday' | 'regionMap';

export interface BoatDataSource {
  /** Per feature: true while it shows placeholder values. Every screen showing one must carry the "Sample data" label. */
  readonly sample: Readonly<Record<SampleFeature, boolean>>;
  getSeasonTrack(signal?: AbortSignal): Promise<SeasonTrack>;
  getPowerToday(signal?: AbortSignal): Promise<PowerToday>;
}

export const SAMPLE_DATA_LABEL = 'Sample data';

export function sampleDataLabel(
  source: Pick<BoatDataSource, 'sample'>,
  feature: SampleFeature,
): string | undefined {
  return source.sample[feature] ? SAMPLE_DATA_LABEL : undefined;
}

// A made-up loop in the open South Indian Ocean, half a world from Florida and Seattle and
// nowhere near an anchorage, so it can never hint at the boat's real position (plan §1 point 5).
const SAMPLE_TRACK_CENTRE: GeoPoint = { lat: -31, lon: 84 };

function sampleLoop(): readonly GeoPoint[] {
  // Lobed radii read as a cruise, not a circle. Fixed values, so every build draws the same track.
  const radiiDeg = [2.2, 2.8, 3.4, 2.6, 2.0, 2.9, 3.6, 3.1, 2.4, 1.8, 2.5, 3.2];
  const points = radiiDeg.map((radiusDeg, stepIdx) => {
    const angle = (2 * Math.PI * stepIdx) / radiiDeg.length;
    return {
      lat: SAMPLE_TRACK_CENTRE.lat + radiusDeg * Math.sin(angle),
      lon: SAMPLE_TRACK_CENTRE.lon + radiusDeg * Math.cos(angle) * 1.3,
    };
  });
  const [first] = points;
  return first ? [...points, first] : points;
}

// Front-end twin of NashaLib/Boat/PlaceholderBoatData (back end comes later). Never feeds alarms,
// maintenance or exports; the front end has none of those, and the back end must keep it that way.
export class PlaceholderBoatData implements BoatDataSource {
  readonly sample = { seasonTrack: true, powerToday: true, regionMap: true } as const;

  getSeasonTrack(): Promise<SeasonTrack> {
    return Promise.resolve({ season: 'Sample season', points: sampleLoop() });
  }

  getPowerToday(): Promise<PowerToday> {
    return Promise.resolve({ solarKwh: 3.4, usedKwh: 2.9, batteryPercent: 86 });
  }
}

export const boatData: BoatDataSource = new PlaceholderBoatData();
