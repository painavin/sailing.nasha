// The logbook's calls to NashaApi (architecture §8), over the generated client. Every call answers
// with an ApiResult, so each page handles 401, 403, 404, 412 and 400 the same way.
import type { Client } from 'openapi-fetch';
import type { paths } from '../../api/schema';
import type { Schemas } from '../../api/client';

export type Settings = Schemas['LogbookSettingsResponse'];
export type Project = Schemas['ProjectResponse'];
export type ProjectDetail = Schemas['ProjectDetailResponse'];
export type ProjectRequest = Schemas['ProjectRequest'];
export type Task = Schemas['ProjectTaskResponse'];
export type TaskRequest = Schemas['ProjectTaskRequest'];
export type Note = Schemas['ProjectNoteResponse'];
export type Attachment = Schemas['NoteAttachmentResponse'];
export type ProjectStatus = Schemas['ProjectStatus'];
export type ProjectPriority = Schemas['ProjectPriority'];
export type TaskStatus = Schemas['ProjectTaskStatus'];

export type LogbookClient = Client<paths>;

export type ApiFailureKind =
  'unauthorized' | 'forbidden' | 'notFound' | 'conflict' | 'validation' | 'failed';

export interface Problem {
  title: string | null;
  detail: string | null;
  // RFC 9457 extension: field name → messages, when the API sends them (ASP.NET's ValidationProblemDetails).
  errors: Record<string, string[]>;
}

export interface ApiFailure {
  ok: false;
  kind: ApiFailureKind;
  status: number;
  problem: Problem | null;
}

export type ApiResult<T> = { ok: true; data: T } | ApiFailure;

// What the landing page needs of a task; the list sends this much, the detail sends the full task.
export type TaskSummary = Schemas['ProjectTaskSummaryResponse'];

// A project with everything the landing page counts: its tasks and how many notes it has.
export interface ProjectSummary {
  project: Project;
  tasks: TaskSummary[];
  notesTotal: number;
  // Null until the list response carries them.
  photoCount: number | null;
  documentCount: number | null;
  lastActivity: string;
}

export type SectionId = Schemas['ProjectSection'];
export type Dashboard = Schemas['DashboardResponse'];

// One section of the landing page (decision #44): the projects loaded so far, the server's accurate total,
// and the cursor for the next page (null when everything is loaded).
export interface Section {
  id: SectionId;
  total: number;
  items: ProjectSummary[];
  nextCursor: string | null;
}

export interface Overview {
  settings: Settings;
  sections: Section[];
  dashboard: Dashboard;
}

// "Load more" of one section: the cursor the last answer sent, and optionally how many.
export interface SectionQuery {
  section: SectionId;
  cursor?: string | null;
  limit?: number;
}

// int32 and double fields arrive typed as `number | string` (OpenAPI 3.1 from .NET).
export function toNumber(value: number | string | null | undefined): number {
  if (value === null || value === undefined) {
    return 0;
  }
  const parsed = typeof value === 'number' ? value : Number(value);
  return Number.isFinite(parsed) ? parsed : 0;
}

function isRecord(value: unknown): value is Record<string, unknown> {
  return typeof value === 'object' && value !== null && !Array.isArray(value);
}

export function parseProblem(body: unknown): Problem | null {
  if (!isRecord(body)) {
    return typeof body === 'string' && body.trim() !== ''
      ? { title: null, detail: body.trim(), errors: {} }
      : null;
  }
  const { errors: rawErrors, title, detail } = body;
  const errors: Record<string, string[]> = {};
  if (isRecord(rawErrors)) {
    for (const [field, messages] of Object.entries(rawErrors)) {
      const list: unknown[] = Array.isArray(messages) ? messages : [messages];
      const texts = list.filter((message): message is string => typeof message === 'string');
      if (texts.length > 0) {
        errors[field] = texts;
      }
    }
  }
  return {
    title: typeof title === 'string' ? title : null,
    detail: typeof detail === 'string' ? detail : null,
    errors,
  };
}

export function failureKind(status: number): ApiFailureKind {
  switch (status) {
    case 400:
      return 'validation';
    case 401:
      return 'unauthorized';
    case 403:
      return 'forbidden';
    case 404:
      return 'notFound';
    case 412:
      return 'conflict';
    default:
      return 'failed';
  }
}

interface FetchOutcome<T> {
  data?: T;
  error?: unknown;
  response: Response;
}

// A network failure is reported as `failed` with status 0, never swallowed.
async function settle<T>(call: () => Promise<FetchOutcome<T>>): Promise<ApiResult<T>> {
  let outcome: FetchOutcome<T>;
  try {
    outcome = await call();
  } catch (error) {
    const detail = error instanceof Error ? error.message : String(error);
    return { ok: false, kind: 'failed', status: 0, problem: { title: null, detail, errors: {} } };
  }
  const { response } = outcome;
  if (response.ok) {
    return { ok: true, data: outcome.data as T };
  }
  return {
    ok: false,
    kind: failureKind(response.status),
    status: response.status,
    problem: parseProblem(outcome.error),
  };
}

export function lastActivity(detail: ProjectDetail): string {
  const stamps = [
    detail.project.updatedAt,
    ...detail.tasks.map((task) => task.updatedAt),
    ...detail.latestNotes.map((note) => note.updatedAt),
  ];
  return stamps.reduce((latest, stamp) =>
    Date.parse(stamp) > Date.parse(latest) ? stamp : latest,
  );
}

export function summarise(detail: ProjectDetail): ProjectSummary {
  return {
    project: detail.project,
    tasks: detail.tasks,
    notesTotal: toNumber(detail.notesTotal),
    photoCount: null,
    documentCount: null,
    lastActivity: lastActivity(detail),
  };
}

// The list's items carry each project with its task summaries and counts, so one request draws the page.
export function summariesOf(
  items: readonly Schemas['ProjectListItemResponse'][],
): ProjectSummary[] {
  return items.map((item) => ({
    project: item.project,
    tasks: item.tasks,
    notesTotal: toNumber(item.noteCount),
    photoCount: toNumber(item.photoCount),
    documentCount: toNumber(item.documentCount),
    lastActivity: item.project.updatedAt,
  }));
}

export function sectionOf(response: Schemas['ProjectSectionResponse']): Section {
  return {
    id: response.section,
    total: toNumber(response.total),
    items: summariesOf(response.items),
    nextCursor: response.nextCursor,
  };
}

export function sectionsOf(list: Schemas['ProjectListResponse']): Section[] {
  return list.sections.map(sectionOf);
}

// Everything after this one is loaded into the section, so a page that was open comes back as it was.
export function mergeSection(current: Section, more: Section): Section {
  const known = new Set(current.items.map((item) => item.project.id));
  return {
    id: current.id,
    // The newest total: projects may have come or gone since the first page.
    total: more.total,
    items: [...current.items, ...more.items.filter((item) => !known.has(item.project.id))],
    nextCursor: more.nextCursor,
  };
}

export function createLogbookApi(client: LogbookClient, vesselId: string) {
  const vessel = { vesselId };
  const project = (projectId: string) => ({ vesselId, projectId });

  const api = {
    settings: () =>
      settle(() =>
        client.GET('/api/vessels/{vesselId}/logbook/settings', { params: { path: vessel } }),
      ),

    // No query: every section's first page. With a section: that section only, from the cursor.
    listProjects: (query?: SectionQuery) =>
      settle(() =>
        client.GET('/api/vessels/{vesselId}/projects', {
          params: {
            path: vessel,
            query:
              query === undefined
                ? {}
                : {
                    section: query.section,
                    ...(query.cursor ? { cursor: query.cursor } : {}),
                    ...(query.limit === undefined ? {} : { limit: String(query.limit) }),
                  },
          },
        }),
      ),

    dashboard: () =>
      settle(() =>
        client.GET('/api/vessels/{vesselId}/logbook/dashboard', { params: { path: vessel } }),
      ),

    // One more page of one section, as a Section to merge in.
    loadSection: async (query: SectionQuery): Promise<ApiResult<Section>> => {
      const result = await api.listProjects(query);
      if (!result.ok) {
        return result;
      }
      const found = result.data.sections.find((section) => section.section === query.section);
      return found === undefined
        ? {
            ok: false,
            kind: 'failed',
            status: 200,
            problem: {
              title: null,
              detail: 'The section was missing from the answer.',
              errors: {},
            },
          }
        : { ok: true, data: sectionOf(found) };
    },

    // Load more until `target` projects of the section are in, for coming back to where the list was.
    loadUpTo: async (section: Section, target: number): Promise<ApiResult<Section>> => {
      let current = section;
      while (current.items.length < target && current.nextCursor !== null) {
        const more = await api.loadSection({
          section: current.id,
          cursor: current.nextCursor,
          limit: target - current.items.length,
        });
        if (!more.ok) {
          return more;
        }
        current = mergeSection(current, more.data);
      }
      return { ok: true, data: current };
    },

    getProject: (projectId: string) =>
      settle(() =>
        client.GET('/api/vessels/{vesselId}/projects/{projectId}', {
          params: { path: project(projectId) },
        }),
      ),

    createProject: (body: ProjectRequest) =>
      settle(() =>
        client.POST('/api/vessels/{vesselId}/projects', { params: { path: vessel }, body }),
      ),

    updateProject: (projectId: string, etag: string, body: ProjectRequest) =>
      settle(() =>
        client.PUT('/api/vessels/{vesselId}/projects/{projectId}', {
          params: { path: project(projectId), header: { 'If-Match': etag } },
          body,
        }),
      ),

    deleteProject: (projectId: string, etag: string) =>
      settle(() =>
        client.DELETE('/api/vessels/{vesselId}/projects/{projectId}', {
          params: { path: project(projectId), header: { 'If-Match': etag } },
        }),
      ),

    createTask: (projectId: string, body: TaskRequest) =>
      settle(() =>
        client.POST('/api/vessels/{vesselId}/projects/{projectId}/tasks', {
          params: { path: project(projectId) },
          body,
        }),
      ),

    updateTask: (projectId: string, taskId: string, etag: string, body: TaskRequest) =>
      settle(() =>
        client.PUT('/api/vessels/{vesselId}/projects/{projectId}/tasks/{taskId}', {
          params: { path: { ...project(projectId), taskId }, header: { 'If-Match': etag } },
          body,
        }),
      ),

    deleteTask: (projectId: string, taskId: string, etag: string) =>
      settle(() =>
        client.DELETE('/api/vessels/{vesselId}/projects/{projectId}/tasks/{taskId}', {
          params: { path: { ...project(projectId), taskId }, header: { 'If-Match': etag } },
        }),
      ),

    listNotes: (projectId: string) =>
      settle(() =>
        client.GET('/api/vessels/{vesselId}/projects/{projectId}/notes', {
          params: { path: project(projectId) },
        }),
      ),

    // Slice 1 refuses attachments (architecture §8), so a new note is text only.
    createNote: (projectId: string, text: string) =>
      settle(() =>
        client.POST('/api/vessels/{vesselId}/projects/{projectId}/notes', {
          params: { path: project(projectId) },
          body: { text, attachments: null },
        }),
      ),

    updateNote: (projectId: string, noteId: string, etag: string, text: string) =>
      settle(() =>
        client.PUT('/api/vessels/{vesselId}/projects/{projectId}/notes/{noteId}', {
          params: { path: { ...project(projectId), noteId }, header: { 'If-Match': etag } },
          body: { text },
        }),
      ),

    deleteNote: (projectId: string, noteId: string, etag: string) =>
      settle(() =>
        client.DELETE('/api/vessels/{vesselId}/projects/{projectId}/notes/{noteId}', {
          params: { path: { ...project(projectId), noteId }, header: { 'If-Match': etag } },
        }),
      ),

    overview: async (): Promise<ApiResult<Overview>> => {
      const [settings, list, dashboard] = await Promise.all([
        api.settings(),
        api.listProjects(),
        api.dashboard(),
      ]);
      if (!settings.ok) {
        return settings;
      }
      if (!list.ok) {
        return list;
      }
      if (!dashboard.ok) {
        return dashboard;
      }
      return {
        ok: true,
        data: {
          settings: settings.data,
          sections: sectionsOf(list.data),
          dashboard: dashboard.data,
        },
      };
    },
  };
  return api;
}

export type LogbookApi = ReturnType<typeof createLogbookApi>;
