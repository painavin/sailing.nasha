/*
 * Module Name
 *
 *      fixtures.ts
 *
 * Abstract
 *
 *      Sample API answers for the settings page, shared by the unit tests and
 *      the e2e stubs (CI has no API). Made-up values only.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import type { SettingsResponse } from '@site/components/admin/settings/settings-api';
import type { PeopleList } from '@site/components/admin/settings/people-list';
import type {
  CategoryView,
  ChangeView,
  SettingView,
} from '@site/components/admin/settings/model';
import type { ProcessLast } from '@site/components/admin/settings/process-api';
import type {
  TestAlarmPersonView,
  TestAlarmResponse,
  TestAlarmView,
} from '@site/components/admin/settings/test-alarm-api';

export const sampleCategories: CategoryView[] = [
  {
    id: 'general',
    label: 'General',
    group: 'The boat',
    blurb: 'Name, time zone and the Season card text',
  },
  {
    id: 'public',
    label: 'Public and privacy',
    group: 'The boat',
    blurb: 'What the public sees, and when',
  },
  {
    id: 'map',
    label: 'Map and tracking',
    group: 'The boat',
    blurb: 'Basemap, tracks and lifetime stats',
  },
  {
    id: 'alerts',
    label: 'Alerts and devices',
    group: 'People and alerts',
    blurb: 'Alarm recipients, thresholds and boat devices',
  },
  {
    id: 'about',
    label: 'About',
    group: 'System',
    blurb: 'Version, environment and how the system is set up',
  },
];

type Overrides = Partial<SettingView> &
  Pick<SettingView, 'key' | 'category' | 'label'>;

export function sampleSetting(overrides: Overrides): SettingView {
  return {
    section: 'Section',
    help: 'Help text.',
    type: 'text',
    kind: 'value',
    value: '',
    default: '',
    isDefault: true,
    eTag: '"default"',
    min: null,
    max: null,
    unit: null,
    choices: null,
    maxLength: 500,
    allowEmpty: false,
    maxItems: 100,
    listShape: 'strings',
    wired: true,
    sensitive: false,
    provisional: false,
    publishes: false,
    confirmation: 'none',
    keywords: [],
    ...overrides,
  };
}

export const sampleSettingList: SettingView[] = [
  sampleSetting({
    key: 'Nasha:General:CruisingRegion',
    category: 'general',
    label: 'Cruising region',
    help: 'One region name, never a place. Published the moment you save.',
    section: 'Season card',
    value: 'Florida',
    default: 'Florida',
    maxLength: 40,
    publishes: true,
    keywords: ['where', 'season'],
  }),
  sampleSetting({
    key: 'Nasha:General:ContactForwardTo',
    category: 'general',
    label: 'Contact form goes to',
    section: 'Site',
    value: 'forward@example.com',
    wired: false,
    provisional: true,
  }),
  sampleSetting({
    key: 'Nasha:Logbook:BoatTimeZone',
    category: 'general',
    label: 'Boat time zone',
    help: 'Follows the boat: set by the system from the last GPS fix each processing run handled. Crew see times in this zone; the public sees UTC.',
    section: 'The boat',
    type: 'text',
    kind: 'fact',
    value: 'America/New_York',
    default: 'America/New_York',
    keywords: ['clock', 'timezone'],
  }),
  sampleSetting({
    key: 'Nasha:Public:DelayMinutes',
    category: 'public',
    label: 'Public delay after departure',
    help: 'How long after we leave before an exact anchorage and track can show. 00:00 switches the public privacy rules off: everyone sees every passage, including the one in progress, and privacy zones and the hold-back are ignored.',
    section: 'When places become public',
    type: 'clockduration',
    value: 1440,
    default: 1440,
    min: 0,
    max: 4320,
    unit: 'minutes',
    confirmation: 'ondecrease',
    keywords: ['location', 'delay', 'privacy'],
  }),
  sampleSetting({
    key: 'Nasha:Public:HoldBackNm',
    category: 'public',
    label: "Keep clear of the boat's current position",
    help: 'A past passage is held back if any part of it comes within this distance of where the boat is now, or was in the last day.',
    section: 'When places become public',
    type: 'decimal',
    value: 25,
    default: 25,
    min: 0,
    max: 500,
    unit: 'nautical miles',
    confirmation: 'onzero',
  }),
  sampleSetting({
    key: 'Nasha:Public:PrivacyZones',
    category: 'public',
    label: 'Privacy zones',
    section: 'Privacy zones',
    type: 'list',
    listShape: 'zones',
    value: [],
    default: [],
    maxItems: 50,
    sensitive: true,
    confirmation: 'onremoveorshrink',
    keywords: ['zone', 'marina'],
  }),
  sampleSetting({
    key: 'Nasha:Tracking:ProcessNow',
    category: 'map',
    label: 'Process positions',
    section: 'Processing',
    help: 'Brings the legs and stays, the public passages and the lifetime stats up to date from the stored positions: it queues a run that starts at once, and the card shows when it is done. New positions are also processed on their own a few minutes after they arrive.',
    kind: 'action',
    value: 'Process positions',
    keywords: ['process', 'reprocess', 'recalculate'],
  }),
  sampleSetting({
    key: 'Nasha:Data:Export',
    category: 'map',
    label: 'Export everything',
    section: 'Data',
    kind: 'action',
    value: 'Export',
    wired: false,
  }),
  sampleSetting({
    key: 'Nasha:Alerts:WindKnots',
    category: 'alerts',
    label: 'Wind above',
    section: 'Thresholds',
    type: 'decimal',
    value: 30,
    default: 30,
    min: 5,
    max: 80,
    unit: 'knots',
    wired: false,
    sensitive: true,
    confirmation: 'always',
  }),
  sampleSetting({
    key: 'Nasha:Alerts:SendTest',
    category: 'alerts',
    label: 'Send a test alarm now',
    section: 'Test alarm',
    help: 'Goes to every recipient.',
    kind: 'action',
    value: 'Send test alarm now',
  }),
  sampleSetting({
    key: 'Nasha:Alerts:WeeklyTest',
    category: 'alerts',
    label: 'Weekly test alarm',
    section: 'Test alarm',
    type: 'bool',
    value: true,
    default: true,
    wired: false,
  }),
  sampleSetting({
    key: 'Nasha:About:Version',
    category: 'about',
    label: 'Version',
    section: 'This build',
    kind: 'fact',
    value: '1.2.3',
    wired: false,
  }),
];

export const sampleChanges: ChangeView[] = [
  {
    key: 'Nasha:Public:DelayMinutes',
    label: 'Public delay after departure',
    at: '2026-12-09T15:00:00+00:00',
    kind: 'updated',
    summary: '48:00 to 24:00',
  },
];

export function sampleResponse(): SettingsResponse {
  return { categories: sampleCategories, settings: sampleSettingList };
}

export const sampleRun: NonNullable<ProcessLast['last']> = {
  status: 'done',
  message: 'Done: 13 legs and 13 stays; 10 public passages; stats updated.',
  startedAt: '2026-12-10T15:00:00+00:00',
  finishedAt: '2026-12-10T15:00:20+00:00',
  steps: [],
};

export const sampleLastRun: ProcessLast = {
  last: sampleRun,
  running: false,
  requested: false,
  reprocessRequested: false,
  reprocessFailure: null,
  nextRun: 'The next run starts about 5 minutes after new positions arrive.',
  lateGpsFixes: 0,
};

// A made-up crowd for the people list: the same answers the server gives
// (counts for every role, a page of names), kept as plain data.
export const samplePeopleByRole: Record<string, string[]> = {
  owner: ['Owen Owner'],
  editor: [],
  crew: ['Cass Crew', 'Cleo Crew', 'Cody Crew'],
  lookout: ['Lou Lookout'],
  guest: [
    'José García',
    ...Array.from(
      { length: 24 },
      (_, guestIdx) => `Guest Visitor ${String(guestIdx + 1).padStart(2, '0')}`,
    ),
  ],
};

const foldName = (text: string) =>
  text.normalize('NFD').replace(/\p{M}/gu, '').toLowerCase();

// What GET /api/settings/people answers for these query parameters (the cursor
// here is just a row number).
export function samplePeopleAnswer(
  params: URLSearchParams,
  byRole: Record<string, string[]> = samplePeopleByRole,
): PeopleList {
  const roles = ['owner', 'editor', 'crew', 'lookout', 'guest'];
  const only = params.get('role');
  const search = foldName((params.get('q') ?? '').trim());
  const take = Number(params.get('take') ?? '10');
  const after = Number(params.get('after') ?? '0');
  const sorted = (role: string) =>
    [...(byRole[role] ?? [])].sort((a, b) =>
      foldName(a).localeCompare(foldName(b)),
    );
  const all = roles.reduce((sum, role) => sum + (byRole[role]?.length ?? 0), 0);
  const groups = roles
    .filter((role) => only === null || only === role)
    .map((role) => {
      const names = sorted(role);
      const matches = names.filter((name) => foldName(name).includes(search));
      const included = only !== null || role !== 'guest' || search !== '';
      const rows = included ? matches.slice(after, after + take) : [];
      const more = included && after + take < matches.length;
      return {
        role,
        total: names.length,
        matching: matches.length,
        included,
        people: rows.map((name) => ({
          name,
          roles: role === 'guest' ? [] : [role],
        })),
        next: more ? String(after + take) : null,
      };
    });
  return {
    total: all,
    matching: roles.reduce(
      (sum, role) =>
        sum +
        (byRole[role] ?? []).filter((name) => foldName(name).includes(search))
          .length,
      0,
    ),
    groups,
  };
}

export const sampleAdaAcknowledged: TestAlarmPersonView = {
  label: 'Ada',
  state: 'acknowledged',
  sentAt: '2026-12-11T17:00:01+00:00',
  acknowledgedAt: '2026-12-11T17:00:20+00:00',
  failure: null,
};

export const sampleBenRung: TestAlarmPersonView = {
  label: 'Ben',
  state: 'sent',
  sentAt: '2026-12-11T17:00:01+00:00',
  acknowledgedAt: null,
  failure: null,
};

export const sampleBenExpired: TestAlarmPersonView = {
  label: 'Ben',
  state: 'expired',
  sentAt: '2026-12-10T17:00:01+00:00',
  acknowledgedAt: null,
  failure: null,
};

// A test alarm in each state, made up: names only, as the server sends them
// (never a key, an email or a receipt).
export const sampleRunningTestAlarm: TestAlarmView = {
  id: 'testalarm1',
  status: 'running',
  outcome: null,
  message: 'Waiting for acknowledgements: 1 of 2 so far.',
  startedAt: '2026-12-11T17:00:00+00:00',
  expiresAt: '2026-12-11T17:10:00+00:00',
  finishedAt: null,
  cancelled: false,
  people: [sampleAdaAcknowledged, sampleBenRung],
  emails: [{ label: 'Ada', sent: true, failure: null }],
  clearedKeys: [],
  problems: [],
  emailOnly: [],
};

export const sampleFinishedTestAlarm: TestAlarmView = {
  ...sampleRunningTestAlarm,
  id: 'testalarm0',
  status: 'finished',
  outcome: 'someAcknowledged',
  message: '1 of 2 acknowledged. No acknowledgement from Ben.',
  startedAt: '2026-12-10T17:00:00+00:00',
  expiresAt: '2026-12-10T17:10:00+00:00',
  finishedAt: '2026-12-10T17:10:00+00:00',
  people: [sampleAdaAcknowledged, sampleBenExpired],
};

// Two listed people were rung and acknowledged; a third is listed but was never
// rung (the server's words, names only).
export const sampleFinishedWithNotRung: TestAlarmView = {
  ...sampleFinishedTestAlarm,
  id: 'testalarm2',
  outcome: 'someAcknowledged',
  message: '1 of 3 acknowledged. No acknowledgement from Ben. Not rung: Lars.',
  people: [
    sampleAdaAcknowledged,
    sampleBenExpired,
    {
      label: 'Lars',
      state: 'failed',
      sentAt: null,
      acknowledgedAt: null,
      failure: 'No longer on the team.',
    },
  ],
};

// Rung people all acknowledged; Lars is listed with an alert email and no
// Pushover key, so he is named and never counted.
export const sampleFinishedWithEmailOnly: TestAlarmView = {
  ...sampleFinishedTestAlarm,
  id: 'testalarm3',
  outcome: 'allAcknowledged',
  message: 'Everyone acknowledged the test alarm. Email only, not rung: Lars.',
  people: [sampleAdaAcknowledged],
  emailOnly: ['Lars'],
};

export const sampleTestAlarmIdle: TestAlarmResponse = {
  current: null,
  previous: [],
  cooldownSeconds: 120,
};

export const sampleTestAlarmWithHistory: TestAlarmResponse = {
  current: null,
  previous: [sampleFinishedTestAlarm],
  cooldownSeconds: 120,
};

export const sampleTestAlarmRunning: TestAlarmResponse = {
  current: sampleRunningTestAlarm,
  previous: [sampleFinishedTestAlarm],
  cooldownSeconds: 120,
};
