// Sample API answers for the settings page, shared by the unit tests and the e2e stubs (CI has no API). Made-up values only.
import type { SettingsResponse } from './settings-api';
import type { CategoryView, ChangeView, SettingView } from './model';
import type { ProcessLast } from './process-api';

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

type Overrides = Partial<SettingView> & Pick<SettingView, 'key' | 'category' | 'label'>;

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
    choiceList: null,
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
    key: 'Nasha:General:HailingPort',
    category: 'general',
    label: 'Hailing port',
    section: 'The boat',
    value: 'Seattle, WA',
    wired: false,
    provisional: true,
  }),
  sampleSetting({
    key: 'Nasha:Logbook:BoatTimeZone',
    category: 'general',
    label: 'Boat time zone',
    help: 'Times on the site are shown in this zone. Stored times stay in UTC.',
    section: 'The boat',
    type: 'choice',
    value: 'America/New_York',
    default: 'America/New_York',
    choiceList: 'time-zones',
    keywords: ['clock', 'timezone'],
  }),
  sampleSetting({
    key: 'Nasha:Public:DelayHours',
    category: 'public',
    label: 'Public delay after departure',
    section: 'When places become public',
    type: 'duration',
    value: 24,
    default: 24,
    min: 24,
    max: 720,
    unit: 'hours',
    confirmation: 'ondecrease',
    keywords: ['location'],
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
    help: 'Brings the legs and stays, the public passages and the lifetime stats up to date from the stored positions, right now. New positions are also processed on their own a few minutes after they arrive.',
    kind: 'action',
    value: 'Process positions',
    keywords: ['process', 'rebuild', 'recalculate'],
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
    key: 'Nasha:Public:DelayHours',
    label: 'Public delay after departure',
    at: '2026-12-09T15:00:00+00:00',
    kind: 'updated',
    summary: '48 hours to 24 hours',
  },
];

// A small stand-in for the server's list, in the order the server sends it; the real one has about 420.
export const sampleTimeZones: string[] = [
  'America/Los_Angeles',
  'America/New_York',
  'Asia/Kathmandu',
  'Asia/Kolkata',
  'Europe/London',
  'UTC',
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
  nextRun: 'The next run starts about 5 minutes after new positions arrive.',
};
