// Readable labels for the time zone menu: "(UTC-05:00) New York (America/New_York)", grouped by region, sorted by offset then city.

export interface ZoneOption {
  id: string;
  label: string;
  // Minutes east of UTC at the moment the menu was built, or null when this browser does not know the id.
  offset: number | null;
  city: string;
}

export interface ZoneGroup {
  region: string;
  options: ZoneOption[];
}

const OTHER_REGION = 'Other';

const offsetPattern = /^GMT(?:([+\-−])(\d{1,2})(?::(\d{2}))?)?$/;

// The offset in force at `at`, so a zone in daylight saving shows its summer offset in summer: the label says what the clock reads now.
export function offsetMinutes(id: string, at: Date): number | null {
  let name: string | undefined;
  try {
    name = new Intl.DateTimeFormat('en-US', { timeZone: id, timeZoneName: 'longOffset' })
      .formatToParts(at)
      .find((part) => part.type === 'timeZoneName')?.value;
  } catch {
    // An id this browser does not know: the label then shows the id alone.
    return null;
  }
  const match = name === undefined ? null : offsetPattern.exec(name);
  if (!match) {
    return null;
  }
  if (match[1] === undefined) {
    return 0;
  }
  const minutes = Number(match[2]) * 60 + Number(match[3] ?? '0');
  return match[1] === '+' ? minutes : -minutes;
}

export function formatOffset(minutes: number): string {
  const sign = minutes < 0 ? '-' : '+';
  const absolute = Math.abs(minutes);
  const hours = String(Math.floor(absolute / 60)).padStart(2, '0');
  const rest = String(absolute % 60).padStart(2, '0');
  return `UTC${sign}${hours}:${rest}`;
}

// The last part of the id, as a person would say it: America/Argentina/Buenos_Aires is Buenos Aires.
export function cityOf(id: string): string {
  return (id.split('/').at(-1) ?? id).replaceAll('_', ' ');
}

export function regionOf(id: string): string {
  return id.includes('/') ? (id.split('/')[0] ?? OTHER_REGION) : OTHER_REGION;
}

export function zoneOption(id: string, at: Date): ZoneOption {
  const offset = offsetMinutes(id, at);
  const city = cityOf(id);
  const place = city === id ? city : `${city} (${id})`;
  return {
    id,
    city,
    offset,
    label: offset === null ? place : `(${formatOffset(offset)}) ${place}`,
  };
}

// Regions in name order with Other last; inside a region by offset, then city. A zone the browser cannot place sorts last in its region.
export function buildZoneGroups(ids: readonly string[], at: Date): ZoneGroup[] {
  const byRegion = new Map<string, ZoneOption[]>();
  for (const id of ids) {
    const region = regionOf(id);
    const options = byRegion.get(region) ?? [];
    options.push(zoneOption(id, at));
    byRegion.set(region, options);
  }
  const compare = (left: ZoneOption, right: ZoneOption) =>
    (left.offset ?? Number.POSITIVE_INFINITY) - (right.offset ?? Number.POSITIVE_INFINITY) ||
    left.city.localeCompare(right.city, 'en') ||
    left.id.localeCompare(right.id, 'en');
  return [...byRegion.entries()]
    .sort(([left], [right]) =>
      left === OTHER_REGION ? 1 : right === OTHER_REGION ? -1 : left.localeCompare(right, 'en'),
    )
    .map(([region, options]) => ({ region, options: options.sort(compare) }));
}
