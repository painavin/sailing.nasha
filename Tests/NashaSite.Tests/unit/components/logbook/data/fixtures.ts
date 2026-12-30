/*
 * Module Name
 *
 *      fixtures.ts
 *
 * Reference
 *
 *      docs/architecture/common/security.md section 1
 *      docs/architecture/logbook/logbook.md section 5
 *      docs/architecture/logbook/logbook.md section 6
 *
 * Abstract
 *
 *      Sample logbook data for tests and the e2e API mock only: fictional
 *      projects from prototype D, around a fixed "today" (Tuesday 8 December
 *      2026 on the boat). Never imported by the islands.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import type { Schemas } from '@site/api/client';
import type {
  Note,
  Project,
  ProjectDetail,
  ProjectView,
  Settings,
  Task,
} from '@site/components/logbook/data/logbook-api';
import {
  isActive,
  isOpen,
  makeContext,
  overdueTasks,
} from '@site/components/logbook/data/model';
import { BOAT_TIME_ZONE_FALLBACK } from '@site/components/logbook/data/time';

export const SAMPLE_NOW = new Date('2026-12-08T15:00:00Z');

// Made-up people with opaque keys, as the API sends them from the people list.
export const SAMPLE_PEOPLE = [
  { key: 'u-3f9a', name: 'Alex Sample' },
  { key: 'u-81c2', name: 'Sam Example' },
];

export const MORE_PEOPLE = [
  { key: 'u-c47e', name: 'Jordan Test' },
  { key: 'u-90d1', name: 'Riley Placeholder' },
  { key: 'u-5be3', name: 'Casey Demo' },
];

export function sampleSettings(
  role: 'owner' | 'crew',
  people: readonly { key: string; name: string }[] = SAMPLE_PEOPLE,
): Settings {
  return {
    categories: ['Electrical', 'Engines', 'Plumbing', 'Rigging', 'Safety'],
    assignees: people.map((person) => ({ ...person })),
    projectStatuses: ['Planned', 'Active', 'Blocked', 'Complete', 'Cancelled'],
    priorities: ['High', 'Normal', 'Low'],
    taskStatuses: ['ToDo', 'InProgress', 'Blocked', 'Done'],
    canEdit: role === 'owner',
    canSeeMoney: role === 'owner',
    boatTimeZone: BOAT_TIME_ZONE_FALLBACK,
    media: {
      maxPhotoBytes: 1_000_000,
      maxPdfBytes: 50 * 1024 * 1024,
      photoLongEdgePx: 2048,
    },
    // The owner is the first person in the list; Crew aren't assignable.
    currentAssignee:
      role === 'owner' && people[0] !== undefined ? { ...people[0] } : null,
  };
}

// Dates at noon Florida time (17:00 UTC), as the forms store them.
const day = (date: string) => `${date}T17:00:00Z`;

let seq = 0;
function task(
  projectId: string,
  name: string,
  status: Task['status'],
  due: string | null,
  who: string | null,
  notes: string | null = null,
): Task {
  seq += 1;
  return {
    id: `t${String(seq)}`,
    projectId,
    name,
    status,
    dueDate: due === null ? null : day(due),
    assignedTo: who,
    assignedToName: null,
    notes,
    updatedAt: '2026-12-01T12:00:00Z',
    etag: `"task-${String(seq)}"`,
  };
}

function note(
  projectId: string,
  at: string,
  author: string,
  text: string,
  extra: Partial<Note> = {},
): Note {
  seq += 1;
  return {
    id: `n${String(seq)}`,
    projectId,
    text,
    recordedAt: at,
    authorName: author,
    attachments: [],
    updatedAt: at,
    etag: `"note-${String(seq)}"`,
    ...extra,
  };
}

interface Seed {
  id: string;
  title: string;
  category: string;
  priority: Project['priority'];
  status: Project['status'];
  blockedReason?: string;
  start: string | null;
  done?: string;
  due?: string;
  budget?: number;
  cost?: number;
  // A person key from SAMPLE_PEOPLE.
  assigned?: string;
  updated: string;
}

function project(seed: Seed, role: 'owner' | 'crew'): Project {
  return {
    id: seed.id,
    vesselId: 'nasha',
    title: seed.title,
    description: `Sample description for ${seed.title.toLowerCase()}.`,
    category: seed.category,
    priority: seed.priority,
    status: seed.status,
    blockedReason: seed.blockedReason ?? null,
    startDate: seed.start === null ? null : day(seed.start),
    completedDate: seed.done === undefined ? null : day(seed.done),
    dueDate: seed.due === undefined ? null : day(seed.due),
    // The API sends money only to Editor and Owner.
    money:
      role === 'owner' && seed.budget !== undefined
        ? { budget: seed.budget, spent: seed.cost ?? null, currency: 'USD' }
        : null,
    assignedTo: seed.assigned ?? null,
    assignedToName:
      SAMPLE_PEOPLE.find((person) => person.key === seed.assigned)?.name ??
      null,
    createdAt: '2026-11-01T14:00:00Z',
    updatedAt: seed.updated,
    etag: `"project-${seed.id}"`,
  };
}

const SEEDS: Seed[] = [
  {
    id: 'watermaker',
    title: 'Watermaker install',
    category: 'Plumbing',
    priority: 'High',
    status: 'Active',
    start: '2026-11-10',
    due: '2026-12-20',
    budget: 6800,
    cost: 5420,
    assigned: 'u-81c2',
    updated: '2026-12-07T22:40:00Z',
  },
  {
    id: 'lifepo4',
    title: 'LiFePO4 house battery upgrade',
    category: 'Electrical',
    priority: 'High',
    status: 'Blocked',
    blockedReason: 'Waiting for the Lynx Smart BMS; ships 15 Dec.',
    start: '2026-10-28',
    due: '2026-12-05',
    budget: 9500,
    cost: 7180,
    updated: '2026-12-06T16:05:00Z',
  },
  {
    id: 'bilge',
    title: 'Port bilge pump replacement',
    category: 'Safety',
    priority: 'High',
    status: 'Active',
    start: '2026-11-26',
    due: '2026-12-06',
    budget: 450,
    cost: 389,
    updated: '2026-12-08T00:10:00Z',
  },
  {
    id: 'rigging',
    title: 'Standing rigging inspection',
    category: 'Rigging',
    priority: 'High',
    status: 'Blocked',
    blockedReason: 'Rigger booked for 6 January.',
    start: '2027-01-06',
    due: '2027-01-31',
    budget: 1200,
    cost: 0,
    updated: '2026-12-05T15:00:00Z',
  },
  {
    id: 'solar',
    title: 'Solar arch: two more panels',
    category: 'Electrical',
    priority: 'Normal',
    status: 'Planned',
    start: null,
    updated: '2026-11-21T19:25:00Z',
  },
  {
    id: 'faucet',
    title: 'Galley faucet leak',
    category: 'Plumbing',
    priority: 'Low',
    status: 'Complete',
    start: '2026-11-14',
    done: '2026-11-15',
    budget: 90,
    cost: 64,
    updated: '2026-11-15T15:00:00Z',
  },
];

export function sampleDetails(role: 'owner' | 'crew'): ProjectDetail[] {
  seq = 0;
  const tasks: Record<string, Task[]> = {
    watermaker: [
      task(
        'watermaker',
        'Mount pump and membrane housing',
        'Done',
        '2026-11-22',
        'u-3f9a',
      ),
      task(
        'watermaker',
        'Tee feed water off the starboard sea chest',
        'InProgress',
        '2026-12-10',
        'u-3f9a',
        'Spare 3/4 in bronze tee is in the port forward locker.',
      ),
      task(
        'watermaker',
        'Plumb product line to the port tank',
        'ToDo',
        '2026-12-16',
        'u-81c2',
      ),
    ],
    lifepo4: [
      task(
        'lifepo4',
        'Fit busbars and the Class T fuse',
        'Done',
        '2026-11-15',
        'u-3f9a',
      ),
      task(
        'lifepo4',
        'Install the Lynx Smart BMS',
        'Blocked',
        '2026-12-18',
        'u-3f9a',
        'Part on order.',
      ),
    ],
    bilge: [
      task(
        'bilge',
        'Fit the new pump and float switch',
        'Done',
        '2026-11-29',
        'u-3f9a',
      ),
      task(
        'bilge',
        'Run a 30-minute bucket test',
        'ToDo',
        '2026-12-06',
        'u-81c2',
      ),
    ],
    rigging: [
      task(
        'rigging',
        'Photograph every chainplate',
        'ToDo',
        '2027-01-03',
        'u-3f9a',
      ),
    ],
    solar: [
      task(
        'solar',
        'Measure the arch and choose panels',
        'InProgress',
        '2026-12-12',
        'u-81c2',
      ),
    ],
    faucet: [
      task('faucet', 'Replace the cartridge', 'Done', '2026-11-14', 'u-81c2'),
    ],
  };
  const watermakerNotes = [
    note(
      'watermaker',
      '2026-12-07T22:40:00Z',
      'Alex Sample',
      'Feed line run to the sea chest. The tee goes in tomorrow.',
      {
        // The notes' costs add up to the project's spent total; Crew are sent
        // none.
        cost: role === 'owner' ? 4800 : null,
        attachments: [
          {
            id: 'a1',
            kind: 'Document',
            fileName: 'Watermaker install guide.pdf',
            contentType: 'application/pdf',
            sizeBytes: 6_800_000,
            isMoney: false,
            status: 'Ready',
          },
          ...(role === 'owner'
            ? [
                {
                  id: 'a2',
                  kind: 'Document' as const,
                  fileName: 'Receipt – Marine Supply.pdf',
                  contentType: 'application/pdf',
                  sizeBytes: 96_000,
                  isMoney: true,
                  status: 'Ready' as const,
                },
              ]
            : []),
        ],
      },
    ),
    note(
      'watermaker',
      '2026-12-06T19:20:00Z',
      'Alex Sample',
      'The sea chest has a spare port, but it is 1/2 in.',
      {
        attachments: [
          {
            id: 'a3',
            kind: 'Photo',
            fileName: 'Starboard sea chest.jpg',
            contentType: 'image/jpeg',
            sizeBytes: 2_400_000,
            isMoney: false,
            status: 'Ready',
          },
          {
            id: 'a4',
            kind: 'Photo',
            fileName: 'Spare port.jpg',
            contentType: 'image/jpeg',
            sizeBytes: 2_100_000,
            isMoney: false,
            status: 'Ready',
          },
        ],
      },
    ),
    note(
      'watermaker',
      '2026-12-02T16:45:00Z',
      'Sam Example',
      'Agreed: product water goes to the port tank first.',
      { updatedAt: '2026-12-03T10:00:00Z' },
    ),
    note(
      'watermaker',
      '2026-11-22T21:10:00Z',
      'Alex Sample',
      'Pump and membrane housing mounted on rubber feet.',
    ),
    note(
      'watermaker',
      '2026-11-15T14:30:00Z',
      'Alex Sample',
      'Membrane housing dry-fitted under the berth.',
    ),
  ];
  return SEEDS.map((seed) => {
    const latestNotes = seed.id === 'watermaker' ? watermakerNotes : [];
    return {
      project: project(seed, role),
      tasks: tasks[seed.id] ?? [],
      latestNotes,
      notesTotal: seed.id === 'watermaker' ? 7 : latestNotes.length,
    };
  });
}

// The list endpoint's items: each project with task summaries and counts, as
// ProjectListItemResponse.
export function sampleListItems(
  role: 'owner' | 'crew',
): Schemas['ProjectListItemResponse'][] {
  return sampleDetails(role).map((detail) => {
    const attachments = detail.latestNotes.flatMap((item) => item.attachments);
    return {
      project: detail.project,
      tasks: detail.tasks.map(
        ({ id, name, status, assignedTo, assignedToName, dueDate }) => ({
          id,
          name,
          status,
          assignedTo,
          assignedToName,
          dueDate,
        }),
      ),
      tasksTotal: detail.tasks.length,
      noteCount: detail.notesTotal,
      photoCount: attachments.filter((item) => item.kind === 'Photo').length,
      documentCount: attachments.filter((item) => item.kind === 'Document')
        .length,
    };
  });
}

// The full log for the watermaker: the five latest plus two older ones.
export function sampleAllNotes(role: 'owner' | 'crew'): Note[] {
  const detail = sampleDetails(role).find(
    (item) => item.project.id === 'watermaker',
  );
  return [
    ...(detail?.latestNotes ?? []),
    note(
      'watermaker',
      '2026-11-12T13:00:00Z',
      'Sam Example',
      'Ordered the 30 L/h unit.',
      {
        cost: role === 'owner' ? 620 : null,
      },
    ),
    note(
      'watermaker',
      '2026-11-10T14:30:00Z',
      'Alex Sample',
      'Unit delivered.',
    ),
  ];
}

// ---- views, as the API pages them ----

type ListItem = Schemas['ProjectListItemResponse'];

// Extra finished projects ("Old job 1" ...), newest completed first, to make
// the Completed list long.
function oldJobs(
  role: 'owner' | 'crew',
  count: number,
  status: 'Complete' | 'Cancelled' = 'Complete',
): ListItem[] {
  return Array.from({ length: count }, (_, index) => {
    const number = index + 1;
    const doneDay = new Date(Date.UTC(2026, 10, 14) - number * 86_400_000);
    const done = doneDay.toISOString().slice(0, 10);
    const base = project(
      {
        id: `${status === 'Complete' ? 'old' : 'dropped'}-${String(number)}`,
        title: `${status === 'Complete' ? 'Old job' : 'Dropped job'} ${String(number)}`,
        category: 'Plumbing',
        priority: 'Normal',
        status,
        start: null,
        done,
        updated: `${done}T15:00:00Z`,
      },
      role,
    );
    return {
      project: base,
      tasks: [],
      tasksTotal: 0,
      noteCount: 0,
      photoCount: 0,
      documentCount: 0,
    };
  });
}

function allListItems(
  role: 'owner' | 'crew',
  extraCompleted: number,
  extraCancelled = 0,
): ListItem[] {
  return [
    ...sampleListItems(role),
    ...oldJobs(role, extraCompleted),
    ...oldJobs(role, extraCancelled, 'Cancelled'),
  ];
}

const isClosed = (item: Project) =>
  item.status === 'Complete' || item.status === 'Cancelled';

// The same sets the server's views hold (ProjectViews.FilterOf); Overdue is
// worked out from the tasks.
function inView(view: ProjectView, item: ListItem): boolean {
  const { project: found } = item;
  switch (view) {
    case 'Open':
      return isOpen(found);
    case 'All':
      return true;
    case 'Active':
      return isActive(found);
    case 'Planned':
      return found.status === 'Planned';
    case 'Blocked':
      return found.status === 'Blocked';
    case 'HighPriority':
      return isOpen(found) && found.priority === 'High';
    case 'Completed':
      return found.status === 'Complete';
    case 'Cancelled':
      return found.status === 'Cancelled';
    case 'Overdue': {
      const ctx = makeContext(SAMPLE_NOW, BOAT_TIME_ZONE_FALLBACK, null);
      return (
        overdueTasks(
          {
            project: found,
            tasks: item.tasks,
            notesTotal: 0,
            photoCount: 0,
            documentCount: 0,
            lastActivity: found.updatedAt,
          },
          ctx,
        ).length > 0
      );
    }
  }
}

// Open first (Blocked, Active, Planned High, Normal, Low), newest update first
// within each; closed work after, newest completed first. Other views: the
// dashboard panel's order, here newest update first.
function openFirstRank(item: Project): number {
  if (isClosed(item)) {
    return 0;
  }
  if (item.status === 'Blocked') {
    return 5;
  }
  if (isActive(item)) {
    return 4;
  }
  return item.priority === 'High' ? 3 : item.priority === 'Normal' ? 2 : 1;
}

function viewStamp(item: Project): number {
  return Date.parse(
    isClosed(item) ? (item.completedDate ?? item.updatedAt) : item.updatedAt,
  );
}

function orderedIn(view: ProjectView, items: ListItem[]): ListItem[] {
  const byRank = view === 'Open' || view === 'All';
  return [...items].sort((left, right) =>
    byRank
      ? openFirstRank(right.project) - openFirstRank(left.project) ||
        viewStamp(right.project) - viewStamp(left.project)
      : view === 'Completed' || view === 'Cancelled'
        ? viewStamp(right.project) - viewStamp(left.project)
        : Date.parse(right.project.updatedAt) -
          Date.parse(left.project.updatedAt),
  );
}

// How many a view shows first, as the server decides: open work whole plus a
// page of Planned, else its page.
function firstCount(
  view: ProjectView,
  items: ListItem[],
  firstPage: number,
): number {
  if (view === 'Open' || view === 'All') {
    return (
      items.filter((item) => openFirstRank(item.project) >= 3).length +
      firstPage
    );
  }
  return view === 'Planned' || view === 'Completed' || view === 'Cancelled'
    ? firstPage
    : 1000;
}

// One page of one view: `limit` items from the cursor `cur-<offset>` (null is
// the start).
export function sampleViewPage(
  role: 'owner' | 'crew',
  view: ProjectView,
  options: {
    cursor?: string | null;
    limit?: number | null;
    extraCompleted?: number;
    extraCancelled?: number;
    firstPage?: number;
  } = {},
): Schemas['ProjectPaneResponse'] {
  const {
    cursor = null,
    limit = null,
    extraCompleted = 0,
    extraCancelled = 0,
    firstPage = 10,
  } = options;
  const members = orderedIn(
    view,
    allListItems(role, extraCompleted, extraCancelled).filter((item) =>
      inView(view, item),
    ),
  );
  const offset = cursor === null ? 0 : Number(cursor.replace('cur-', ''));
  const size =
    limit ??
    (cursor === null ? firstCount(view, members, firstPage) : firstPage);
  const items = members.slice(offset, offset + size);
  const next = offset + items.length;
  return {
    view,
    items,
    total: members.length,
    nextCursor: next < members.length ? `cur-${String(next)}` : null,
  };
}

// The list's answer for a view: the pane alone, as the API sends it.
export function sampleList(
  role: 'owner' | 'crew',
  options: {
    view?: ProjectView;
    extraCompleted?: number;
    extraCancelled?: number;
    firstPage?: number;
  } = {},
): Schemas['ProjectListResponse'] {
  const { view = 'Open', ...rest } = options;
  return { sections: [], pane: sampleViewPage(role, view, rest) };
}

// The dashboard's counts, as the server works them out from every project (not
// just the ones loaded).
export function sampleDashboard(
  role: 'owner' | 'crew',
  options: { extraCompleted?: number; extraCancelled?: number } = {},
): Schemas['DashboardResponse'] {
  const items = allListItems(
    role,
    options.extraCompleted ?? 0,
    options.extraCancelled ?? 0,
  );
  const ctx = makeContext(SAMPLE_NOW, BOAT_TIME_ZONE_FALLBACK, null);
  const summaries = items.map((item) => ({
    project: item.project,
    tasks: item.tasks,
    notesTotal: Number(item.noteCount),
    photoCount: 0,
    documentCount: 0,
    lastActivity: item.project.updatedAt,
  }));
  const panel = (name: Schemas['DashboardPanel'], matching: Project[]) => ({
    panel: name,
    total: matching.length,
    projects: matching.slice(0, 10),
  });
  const projects = items.map((item) => item.project);
  const overdue = summaries.filter(
    (summary) => overdueTasks(summary, ctx).length > 0,
  );
  const open = projects.filter((item) => isOpen(item) && item.money !== null);
  return {
    panels: [
      panel('Active', projects.filter(isActive)),
      panel(
        'Planned',
        projects.filter((item) => item.status === 'Planned'),
      ),
      panel(
        'Blocked',
        projects.filter((item) => item.status === 'Blocked'),
      ),
      panel(
        'HighPriority',
        projects.filter((item) => isOpen(item) && item.priority === 'High'),
      ),
      panel(
        'Completed',
        projects.filter((item) => item.status === 'Complete'),
      ),
      panel(
        'OverdueTasks',
        overdue.map((summary) => summary.project),
      ),
      panel(
        'RecentlyUpdated',
        [...projects].sort(
          (left, right) =>
            Date.parse(right.updatedAt) - Date.parse(left.updatedAt),
        ),
      ),
      // A count only, as the server sends it.
      {
        ...panel(
          'Cancelled',
          projects.filter((item) => item.status === 'Cancelled'),
        ),
        projects: [],
      },
    ],
    overdueTaskCount: overdue.reduce(
      (sum, summary) => sum + overdueTasks(summary, ctx).length,
      0,
    ),
    money:
      role === 'owner' && open.length > 0
        ? [
            {
              currency: 'USD',
              budget: open.reduce(
                (sum, item) => sum + Number(item.money?.budget ?? 0),
                0,
              ),
              spent: open.reduce(
                (sum, item) => sum + Number(item.money?.spent ?? 0),
                0,
              ),
              projectCount: open.length,
              spentWithoutBudget: 0,
            },
          ]
        : null,
  };
}
