// Mirrors the C# models in Apps/NashaWeb/Local (LocalSplitterModels.cs, SegmentDiff.cs) and the trace events in
// Libs/NashaLib/Tracking/Domain/SplitTrace.cs; hand-written, see docs/guides/splitter-analyzer.md. Times are ISO strings.
export type SegmentKind = 'Leg' | 'Stay';

export interface Thresholds {
  movingSpeedKn: number;
  movingMinutes: number;
  stayDiameterM: number;
  stayMinMinutes: number;
  gapHours: number;
  minLegGpsFixes: number;
  overridden: string[];
}

export interface StoredSegment {
  id: string;
  kind: SegmentKind;
  start: string;
  end: string;
  gpsFixes: number;
  open: boolean;
}

export interface Overview {
  vesselId: string;
  gpsFixCount: number;
  firstGpsFix: string | null;
  lastGpsFix: string | null;
  thresholds: Thresholds;
  segments: StoredSegment[];
}

export interface Counts {
  gpsFixesRead: number;
  invalid: number;
  duplicates: number;
  outliers: number;
  accepted: number;
  gaps: number;
  droppedLegs: number;
  droppedLegGpsFixes: number;
}

export interface GpsFix {
  idx: number;
  time: string;
  latitude: number;
  longitude: number;
  sogMps: number | null;
  id: string;
}

export interface Segment {
  id: string;
  kind: SegmentKind;
  start: string;
  end: string;
  firstIdx: number;
  lastIdx: number;
  gpsFixes: number;
  distanceM: number;
  movingSeconds: number;
  stoppedSeconds: number;
  open: boolean;
  centre: { latitude: number; longitude: number } | null;
  radiusM: number | null;
}

export type CleanVerdict = 'Kept' | 'Invalid' | 'Duplicate' | 'Outlier';
export type StayVerdict = 'Stay' | 'TooShort' | 'NoMidnight';

export interface CleanEvent {
  type: 'clean';
  orderedIdx: number;
  gpsFixId: string;
  time: string;
  verdict: CleanVerdict;
  reason: string | null;
  acceptedIdx: number | null;
  impliedSpeedMps: number | null;
  gateMps: number;
}

export interface LabelEvent {
  type: 'label';
  gpsFixIdx: number;
  time: string;
  speedMps: number;
  speedSource: 'Sog' | 'Derived';
  thresholdMps: number;
  fast: boolean;
  isGap: boolean;
  gapSpeedMps: number | null;
  moving: boolean;
  candidateFirstIdx: number;
  candidateSeconds: number;
  movingSpanSeconds: number;
}

export interface BackdateEvent {
  type: 'backdate';
  firstIdx: number;
  confirmedAtIdx: number;
  moving: boolean;
}

export interface StopRunEvent {
  type: 'stopRun';
  firstIdx: number;
  lastIdx: number;
}

export interface StayAttemptEvent {
  type: 'stayAttempt';
  anchorIdx: number;
  lastIdx: number;
  brokenByIdx: number | null;
  brokenByDistanceM: number | null;
  count: number;
  durationSeconds: number;
  stayMinSeconds: number;
  diameterM: number;
  stayDiameterM: number;
  midnightTested: boolean;
  zoneId: string | null;
  localFirst: string | null;
  localLast: string | null;
  spansMidnight: boolean;
  verdict: StayVerdict;
  nextAnchorIdx: number;
}

export interface SegmentEvent {
  type: 'segment';
  kind: SegmentKind;
  firstIdx: number;
  lastIdx: number;
  start: string;
  end: string;
  gpsFixes: number;
  distanceM: number;
  startTimeZone: string | null;
  endTimeZone: string | null;
  startCountry: string | null;
  endCountry: string | null;
}

export interface LegDroppedEvent {
  type: 'legDropped';
  firstIdx: number;
  lastIdx: number;
  count: number;
  minLegGpsFixes: number;
}

export interface CheckpointEvent {
  type: 'checkpoint';
  settledIdx: number;
  gpsFixes: number;
}

export type TraceEvent =
  | CleanEvent
  | LabelEvent
  | BackdateEvent
  | StopRunEvent
  | StayAttemptEvent
  | SegmentEvent
  | LegDroppedEvent
  | CheckpointEvent;

export type EventKind = TraceEvent['type'];

export interface SpanRef {
  id: string | null;
  kind: SegmentKind;
  start: string;
  end: string;
  open: boolean;
}

export type ChangeKind = 'Added' | 'Removed' | 'StartMoved' | 'EndMoved' | 'BothMoved';

export interface SegmentChange {
  change: ChangeKind;
  kind: SegmentKind;
  before: SpanRef | null;
  after: SpanRef | null;
  startMovedSeconds: number | null;
  endMovedSeconds: number | null;
}

export interface WindowChange {
  change: SegmentChange;
  atWindowEdge: boolean;
}

export interface WindowAnswer {
  window: { from: string; to: string; segmentId: string | null; rawGpsFixes: number };
  thresholds: Thresholds;
  counts: Counts;
  gpsFixes: GpsFix[];
  events: TraceEvent[];
  segments: Segment[];
  stored: StoredSegment[];
  diff: { changes: WindowChange[]; unchanged: number };
}

export interface PrefixAnswer {
  k: number;
  accepted: number;
  counts: Counts;
  segments: Segment[];
  openSegment: Segment | null;
  differsFromFinal: SegmentChange[];
  unchanged: number;
}

export interface PrefixSummary {
  k: number;
  segmentCount: number;
  openKind: SegmentKind | null;
  differences: number;
}

export interface PrefixesAnswer {
  accepted: number;
  prefixes: PrefixSummary[];
}

// The six what-if fields, as text so a half-typed number is kept.
export interface OverrideFields {
  movingSpeedKn: string;
  movingMinutes: string;
  stayDiameterM: string;
  stayMinMinutes: string;
  gapHours: string;
  minLegGpsFixes: string;
}

// What the API says when it refuses: standard problem JSON, with the fields under errors.
export interface ApiProblem {
  status: number;
  title: string;
  detail: string;
  errors: Record<string, string[]>;
}
