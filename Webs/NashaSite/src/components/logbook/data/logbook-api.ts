/*
 * Module Name
 *
 *      logbook-api.ts
 *
 * Reference
 *
 *      docs/architecture/logbook/logbook.md section 2
 *      docs/architecture/common/observability.md section 1
 *      docs/architecture/logbook/logbook.md section 6
 *      docs/architecture/logbook/logbook.md section 7
 *      docs/architecture/logbook/logbook.md section 5
 *      docs/architecture/logbook/photos-and-attachments.md section 1
 *
 * Abstract
 *
 *      The logbook's calls to NashaApi, over the generated client. Every call
 *      answers with an ApiResult, so each page handles 401, 403, 404, 412 and
 *      400 the same way.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import type { Client } from 'openapi-fetch';
import type { paths } from '../../../api/schema';
import type { Schemas } from '../../../api/client';
import { isTimeoutError } from '../../../api/resilient-fetch';
import { referenceOf } from '../../../lib/trace-reference';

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
export type ProjectKind = Schemas['ProjectKind'];

export type LogbookClient = Client<paths>;

export type ApiFailureKind =
  | 'unauthorized'
  | 'forbidden'
  | 'notFound'
  | 'conflict'
  | 'validation'
  | 'failed';

export interface Problem {
  title: string | null;
  detail: string | null;
  // RFC 9457 extension: field name → messages, when the API sends them
  // (ASP.NET's ValidationProblemDetails).
  errors: Record<string, string[]>;
}

export interface ApiFailure {
  ok: false;
  kind: ApiFailureKind;
  status: number;
  problem: Problem | null;
  // A read that got no answer within its time, even after the retry.
  timedOut?: true;
  // The page cancelled it (left, or asked again); not a failure to show or to
  // clean up after.
  aborted?: true;
  // The server's short trace reference, when it answered.
  reference?: string;
}

export type ApiResult<T> = { ok: true; data: T } | ApiFailure;

// What the landing page needs of a task; the list sends this much, the detail
// sends the full task.
export type TaskSummary = Schemas['ProjectTaskSummaryResponse'];

// A project with everything the landing page counts: its tasks and how many
// notes it has.
export interface ProjectSummary {
  project: Project;
  tasks: TaskSummary[];
  notesTotal: number;
  // Null until the list response carries them.
  photoCount: number | null;
  documentCount: number | null;
  lastActivity: string;
}

export type ProjectView = Schemas['ProjectView'];
export type Dashboard = Schemas['DashboardResponse'];

// The one list pane: the view's projects loaded so far, the server's exact
// total for the view, and the cursor for the next page (null when everything is
// loaded).
export interface Pane {
  view: ProjectView;
  total: number;
  items: ProjectSummary[];
  nextCursor: string | null;
}

export interface Overview {
  settings: Settings;
  pane: Pane;
  dashboard: Dashboard;
}

export interface OverviewOptions {
  // Projects (the default) or Maintenance jobs.
  kind?: ProjectKind;
  // One series of jobs.
  series?: string | null;
  // Settings the page already holds (logbook-cache.ts), so they aren't fetched
  // again.
  settings?: Settings;
  // How many projects the first page asks for.
  limit?: number;
}

// One page of a view: the cursor the last answer sent, and optionally how many.
export interface ViewQuery {
  view: ProjectView;
  kind?: ProjectKind;
  series?: string | null;
  cursor?: string | null;
  limit?: number;
}

// int32 and double fields arrive typed as `number | string` (OpenAPI 3.1 from
// .NET).
// `kind` and `series` are sent only for jobs, so every project request stays
// as it was.
export function kindQuery(
  kind: ProjectKind | undefined,
  series?: string | null,
): { kind?: ProjectKind; series?: string } {
  return {
    ...(kind === 'Maintenance' ? { kind } : {}),
    ...(kind === 'Maintenance' && series ? { series } : {}),
  };
}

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
      const texts = list.filter(
        (message): message is string => typeof message === 'string',
      );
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
export async function settle<T>(
  call: () => Promise<FetchOutcome<T>>,
): Promise<ApiResult<T>> {
  let outcome: FetchOutcome<T>;
  try {
    outcome = await call();
  } catch (error) {
    const detail = error instanceof Error ? error.message : String(error);
    const problem = { title: null, detail, errors: {} };
    const name = error instanceof Error ? error.name : '';
    return {
      ok: false,
      kind: 'failed',
      status: 0,
      problem,
      ...(isTimeoutError(error) ? { timedOut: true as const } : {}),
      ...(name === 'AbortError' ? { aborted: true as const } : {}),
    };
  }
  const { response } = outcome;
  if (response.ok) {
    return { ok: true, data: outcome.data as T };
  }
  const reference = referenceOf(response, outcome.error);
  return {
    ok: false,
    kind: failureKind(response.status),
    status: response.status,
    problem: parseProblem(outcome.error),
    ...(reference === null ? {} : { reference }),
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

// The list's items carry each project with its task summaries and counts, so
// one request draws the page.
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

export function paneOf(response: Schemas['ProjectPaneResponse']): Pane {
  return {
    view: response.view,
    total: toNumber(response.total),
    items: summariesOf(response.items),
    nextCursor: response.nextCursor,
  };
}

// Everything after this one is loaded into the pane, so a list that was open
// comes back as it was.
export function mergePane(current: Pane, more: Pane): Pane {
  const known = new Set(current.items.map((item) => item.project.id));
  return {
    view: current.view,
    // The newest total: projects may have come or gone since the first page.
    total: more.total,
    items: [
      ...current.items,
      ...more.items.filter((item) => !known.has(item.project.id)),
    ],
    nextCursor: more.nextCursor,
  };
}

export interface LogbookApiOptions {
  // Runs after every create, change or delete has settled (done or refused), so
  // what the page remembered of the list is dropped and the next visit asks
  // again.
  onWrite?: () => void;
  // Cancels the reads still on their way (the page is going).
  abortReads?: () => void;
}

export function createLogbookApi(
  client: LogbookClient,
  vesselId: string,
  options: LogbookApiOptions = {},
) {
  const { onWrite, abortReads } = options;
  const vessel = { vesselId };
  const written = async <T>(
    call: () => Promise<ApiResult<T>>,
  ): Promise<ApiResult<T>> => {
    try {
      return await call();
    } finally {
      onWrite?.();
    }
  };
  const project = (projectId: string) => ({ vesselId, projectId });

  const api = {
    abortReads: () => {
      abortReads?.();
    },

    settings: () =>
      settle(() =>
        client.GET('/api/vessels/{vesselId}/logbook/settings', {
          params: { path: vessel },
        }),
      ),

    // One page of one view, from the cursor when there is one.
    listView: (query: ViewQuery) => {
      const asked = {
        view: query.view,
        ...(query.cursor ? { cursor: query.cursor } : {}),
        ...(query.limit === undefined ? {} : { limit: String(query.limit) }),
        ...kindQuery(query.kind, query.series),
      };
      return settle(() =>
        client.GET('/api/vessels/{vesselId}/projects', {
          params: { path: vessel, query: asked },
        }),
      );
    },

    // Projects whose project, task and note text holds every word; Crew, Editor
    // and Owner.
    search: (q: string, kind?: ProjectKind) => {
      const asked = { q, ...kindQuery(kind) };
      return settle(() =>
        client.GET('/api/vessels/{vesselId}/logbook/search', {
          params: { path: vessel, query: asked },
        }),
      );
    },

    dashboard: (kind?: ProjectKind) => {
      const asked = kindQuery(kind);
      return settle(() =>
        client.GET('/api/vessels/{vesselId}/logbook/dashboard', {
          params: { path: vessel, query: asked },
        }),
      );
    },

    // One page of a view as a Pane: the first page, or the next one to merge
    // in.
    loadPane: async (query: ViewQuery): Promise<ApiResult<Pane>> => {
      const result = await api.listView(query);
      if (!result.ok) {
        return result;
      }
      return result.data.pane === null || result.data.pane === undefined
        ? {
            ok: false,
            kind: 'failed',
            status: 200,
            problem: {
              title: null,
              detail: 'The list was missing from the answer.',
              errors: {},
            },
          }
        : { ok: true, data: paneOf(result.data.pane) };
    },

    // Load more until `target` projects are in, for coming back to where the
    // list was.
    loadUpTo: async (
      pane: Pane,
      target: number,
      scope: Pick<ViewQuery, 'kind' | 'series'> = {},
    ): Promise<ApiResult<Pane>> => {
      let current = pane;
      while (current.items.length < target && current.nextCursor !== null) {
        const more = await api.loadPane({
          ...scope,
          view: current.view,
          cursor: current.nextCursor,
          limit: target - current.items.length,
        });
        if (!more.ok) {
          return more;
        }
        current = mergePane(current, more.data);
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
      written(() =>
        settle(() =>
          client.POST('/api/vessels/{vesselId}/projects', {
            params: { path: vessel },
            body,
          }),
        ),
      ),

    updateProject: (projectId: string, etag: string, body: ProjectRequest) =>
      written(() =>
        settle(() =>
          client.PUT('/api/vessels/{vesselId}/projects/{projectId}', {
            params: { path: project(projectId), header: { 'If-Match': etag } },
            body,
          }),
        ),
      ),

    deleteProject: (projectId: string, etag: string) =>
      written(() =>
        settle(() =>
          client.DELETE('/api/vessels/{vesselId}/projects/{projectId}', {
            params: { path: project(projectId), header: { 'If-Match': etag } },
          }),
        ),
      ),

    createTask: (projectId: string, body: TaskRequest) =>
      written(() =>
        settle(() =>
          client.POST('/api/vessels/{vesselId}/projects/{projectId}/tasks', {
            params: { path: project(projectId) },
            body,
          }),
        ),
      ),

    updateTask: (
      projectId: string,
      taskId: string,
      etag: string,
      body: TaskRequest,
    ) =>
      written(() =>
        settle(() =>
          client.PUT(
            '/api/vessels/{vesselId}/projects/{projectId}/tasks/{taskId}',
            {
              params: {
                path: { ...project(projectId), taskId },
                header: { 'If-Match': etag },
              },
              body,
            },
          ),
        ),
      ),

    deleteTask: (projectId: string, taskId: string, etag: string) =>
      written(() =>
        settle(() =>
          client.DELETE(
            '/api/vessels/{vesselId}/projects/{projectId}/tasks/{taskId}',
            {
              params: {
                path: { ...project(projectId), taskId },
                header: { 'If-Match': etag },
              },
            },
          ),
        ),
      ),

    listNotes: (projectId: string) =>
      settle(() =>
        client.GET('/api/vessels/{vesselId}/projects/{projectId}/notes', {
          params: { path: project(projectId) },
        }),
      ),

    // A new note is text and an optional cost; its files, photos and links are
    // added afterwards (requestUpload, logbook section 2).
    createNote: (
      projectId: string,
      text: string,
      cost: number | null = null,
      filesFollow = false,
      spentOn: string | null = null,
    ) =>
      written(() =>
        settle(() =>
          client.POST('/api/vessels/{vesselId}/projects/{projectId}/notes', {
            params: { path: project(projectId) },
            body: {
              text,
              ...(cost === null ? {} : { cost }),
              ...(spentOn === null ? {} : { spentOn }),
              ...(filesFollow ? { filesFollow } : {}),
            },
          }),
        ),
      ),

    // An edit changes the text, the cost and its spent-on day (none clears
    // each, logbook section 5); the attachments are never touched.
    updateNote: (
      projectId: string,
      noteId: string,
      etag: string,
      text: string,
      cost?: number | null,
      spentOn?: string | null,
    ) =>
      written(() =>
        settle(() =>
          client.PUT(
            '/api/vessels/{vesselId}/projects/{projectId}/notes/{noteId}',
            {
              params: {
                path: { ...project(projectId), noteId },
                header: { 'If-Match': etag },
              },
              body: {
                text,
                ...(cost === undefined ? {} : { cost }),
                ...(spentOn === undefined ? {} : { spentOn }),
              },
            },
          ),
        ),
      ),

    // Files, photos and links: add one (a file asks for a slot), renew a
    // slot's address, say the file is uploaded, read it, remove it. A note's files are added after the note
    // exists; these change the note, so each drops what the page remembered.
    requestUpload: (
      projectId: string,
      noteId: string,
      body: Schemas['UploadAttachmentRequest'],
    ) =>
      written(() =>
        settle(() =>
          client.POST(
            '/api/vessels/{vesselId}/projects/{projectId}/notes/{noteId}/attachments',
            {
              params: { path: { ...project(projectId), noteId } },
              body,
            },
          ),
        ),
      ),

    renewUpload: (projectId: string, noteId: string, attachmentId: string) =>
      written(() =>
        settle(() =>
          client.POST(
            '/api/vessels/{vesselId}/projects/{projectId}/notes/{noteId}/attachments/{attachmentId}/upload',
            {
              params: { path: { ...project(projectId), noteId, attachmentId } },
            },
          ),
        ),
      ),

    completeUpload: (projectId: string, noteId: string, attachmentId: string) =>
      written(() =>
        settle(() =>
          client.POST(
            '/api/vessels/{vesselId}/projects/{projectId}/notes/{noteId}/attachments/{attachmentId}/complete',
            {
              params: { path: { ...project(projectId), noteId, attachmentId } },
            },
          ),
        ),
      ),

    // A file's caption or a link's title; the answer is the note.
    updateAttachment: (
      projectId: string,
      noteId: string,
      attachmentId: string,
      body: Schemas['UpdateAttachmentRequest'],
    ) =>
      written(() =>
        settle(() =>
          client.PUT(
            '/api/vessels/{vesselId}/projects/{projectId}/notes/{noteId}/attachments/{attachmentId}',
            {
              params: { path: { ...project(projectId), noteId, attachmentId } },
              body,
            },
          ),
        ),
      ),

    deleteAttachment: (
      projectId: string,
      noteId: string,
      attachmentId: string,
    ) =>
      written(() =>
        settle(() =>
          client.DELETE(
            '/api/vessels/{vesselId}/projects/{projectId}/notes/{noteId}/attachments/{attachmentId}',
            {
              params: { path: { ...project(projectId), noteId, attachmentId } },
            },
          ),
        ),
      ),

    // A short-lived read link for one Ready file; asked for when a thumbnail or
    // a PDF row is about to be seen.
    readLink: (projectId: string, noteId: string, attachmentId: string) =>
      settle(() =>
        client.GET(
          '/api/vessels/{vesselId}/projects/{projectId}/notes/{noteId}/attachments/{attachmentId}',
          { params: { path: { ...project(projectId), noteId, attachmentId } } },
        ),
      ),

    deleteNote: (projectId: string, noteId: string, etag: string) =>
      written(() =>
        settle(() =>
          client.DELETE(
            '/api/vessels/{vesselId}/projects/{projectId}/notes/{noteId}',
            {
              params: {
                path: { ...project(projectId), noteId },
                header: { 'If-Match': etag },
              },
            },
          ),
        ),
      ),

    // The landing page: the settings (unless the caller already has fresh
    // ones), the dashboard's counts and the first page of the view the URL asks
    // for, `limit` long when coming back to a list that was longer.
    overview: async (
      view: ProjectView,
      options: OverviewOptions = {},
    ): Promise<ApiResult<Overview>> => {
      // The dashboard starts when the settings or the list answers, whichever
      // is first: the list and the dashboard are what people wait for.
      const settingsAsked =
        options.settings === undefined
          ? api.settings()
          : Promise.resolve<ApiResult<Settings>>({
              ok: true,
              data: options.settings,
            });
      const { kind, series } = options;
      const paneAsked = api.loadPane({
        view,
        ...(kind === undefined ? {} : { kind }),
        ...(series === undefined ? {} : { series }),
        ...(options.limit === undefined ? {} : { limit: options.limit }),
      });
      const dashboardAsked = Promise.race([settingsAsked, paneAsked]).then(() =>
        api.dashboard(kind),
      );
      const [settings, pane, dashboard] = await Promise.all([
        settingsAsked,
        paneAsked,
        dashboardAsked,
      ]);
      if (!settings.ok) {
        return settings;
      }
      if (!pane.ok) {
        return pane;
      }
      if (!dashboard.ok) {
        return dashboard;
      }
      return {
        ok: true,
        data: {
          settings: settings.data,
          pane: pane.data,
          dashboard: dashboard.data,
        },
      };
    },
  };
  return api;
}

export type LogbookApi = ReturnType<typeof createLogbookApi>;
