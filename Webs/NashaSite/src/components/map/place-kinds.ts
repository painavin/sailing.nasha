/*
 * Module Name
 *
 *      place-kinds.ts
 *
 * Abstract
 *
 *      The kind of a GeoNames place, ported from PlaceKinds in
 *      Libs/NashaLib/Mapping/GeoNames/Domain/PlaceKind.cs; the test
 *      place-kinds.test.ts reads that file and fails when the two tables
 *      differ.
 *
 * Author
 *
 *      Navin Pai
 *
 */
export type PlaceKindWord =
  | 'marina'
  | 'anchorage'
  | 'harbour'
  | 'bay'
  | 'island'
  | 'point'
  | 'town'
  | 'region'
  | 'other';

// Keys are "<class>.<code>", as in the C# table.
export const KIND_BY_CODE: Readonly<Record<string, PlaceKindWord>> = {
  'S.MAR': 'marina',
  'H.ANCH': 'anchorage',
  'H.RDST': 'anchorage',
  'H.HBR': 'harbour',
  'H.HBRX': 'harbour',
  'H.BAY': 'bay',
  'H.BAYS': 'bay',
  'H.BGHT': 'bay',
  'H.COVE': 'bay',
  'H.GULF': 'bay',
  'H.INLT': 'bay',
  'T.ISL': 'island',
  'T.ISLS': 'island',
  'T.ISLET': 'island',
  'T.ISLF': 'island',
  'T.ISLM': 'island',
  'T.ISLT': 'island',
  'T.ISLX': 'island',
  'T.ATOL': 'island',
  'T.RK': 'island',
  'T.RKS': 'island',
  'H.RF': 'island',
  'H.RFC': 'island',
  'H.RFX': 'island',
  'T.PT': 'point',
  'T.PTS': 'point',
  'T.CAPE': 'point',
  'A.ADM1': 'region',
};

// Populated places that are not towns: historical, abandoned and destroyed.
export const NOT_TOWNS: readonly string[] = ['PPLH', 'PPLQ', 'PPLW'];

export function placeKindOf(
  featureClass: string,
  featureCode: string,
): PlaceKindWord {
  const kind = KIND_BY_CODE[`${featureClass}.${featureCode}`];
  if (kind !== undefined) {
    return kind;
  }
  return featureClass === 'P' && !NOT_TOWNS.includes(featureCode)
    ? 'town'
    : 'other';
}

// The dots have a white ring, so each colour reads on both themes; the label
// carries the name, so colour is only a hint.
export const KIND_COLOURS: Readonly<Record<PlaceKindWord, string>> = {
  marina: '#0b7285',
  anchorage: '#1864ab',
  harbour: '#5f3dc4',
  bay: '#1098ad',
  island: '#2b8a3e',
  point: '#c2255c',
  town: '#e8590c',
  region: '#868e96',
  other: '#495057',
};

// A MapLibre colour expression that gives what placeKindOf gives, so the map
// and the table cannot disagree.
export function kindColourExpression(): unknown[] {
  const byColour = new Map<string, string[]>();
  for (const [key, kind] of Object.entries(KIND_BY_CODE)) {
    const colour = KIND_COLOURS[kind];
    byColour.set(colour, [...(byColour.get(colour) ?? []), key]);
  }
  const match: unknown[] = [
    'match',
    ['concat', ['get', 'class'], '.', ['get', 'code']],
  ];
  for (const [colour, keys] of byColour) {
    match.push(keys, colour);
  }
  match.push([
    'case',
    [
      'all',
      ['==', ['get', 'class'], 'P'],
      ['!', ['in', ['get', 'code'], ['literal', NOT_TOWNS]]],
    ],
    KIND_COLOURS.town,
    KIND_COLOURS.other,
  ]);
  return match;
}

// The kinds with a checkbox; region is not drawn apart, so it stays on with
// them.
export const KIND_CHOICES: readonly PlaceKindWord[] = [
  'marina',
  'anchorage',
  'harbour',
  'bay',
  'island',
  'point',
  'town',
  'other',
];

// A MapLibre filter that keeps only the places whose kind is in `shown`, by the
// same table as placeKindOf.
export function kindFilterExpression(
  shown: ReadonlySet<PlaceKindWord>,
): unknown[] {
  const key: unknown[] = ['concat', ['get', 'class'], '.', ['get', 'code']];
  const isTown: unknown[] = [
    'all',
    ['==', ['get', 'class'], 'P'],
    ['!', ['in', ['get', 'code'], ['literal', NOT_TOWNS]]],
  ];
  const listed = Object.entries(KIND_BY_CODE)
    .filter(([, kind]) => kind === 'region' || shown.has(kind))
    .map(([code]) => code);
  const parts: unknown[] = [];
  if (listed.length > 0) {
    parts.push(['in', key, ['literal', listed]]);
  }
  if (shown.has('town')) {
    parts.push(isTown);
  }
  if (shown.has('other')) {
    parts.push([
      'all',
      ['!', ['in', key, ['literal', Object.keys(KIND_BY_CODE)]]],
      ['!', isTown],
    ]);
  }
  return ['any', ...parts];
}
