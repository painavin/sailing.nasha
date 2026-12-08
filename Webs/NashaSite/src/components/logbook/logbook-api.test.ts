import createClient from 'openapi-fetch';
import { describe, expect, it } from 'vitest';
import type { paths } from '../../api/schema';
import { sampleDetails, sampleSettings } from './fixtures';
import { describeFailure, PROJECT_FIELDS } from './forms';
import { createLogbookApi, parseProblem, type ApiFailure } from './logbook-api';

interface Call {
  method: string;
  path: string;
  ifMatch: string | null;
  body: unknown;
}

interface Reply {
  status: number;
  body?: unknown;
}

// A fake /api behind the real generated client, so the routes, headers and status handling are the real ones.
function fakeApi(route: (call: Call) => Reply) {
  const calls: Call[] = [];
  const fetch = async (request: Request): Promise<Response> => {
    const text = await request.text();
    const call: Call = {
      method: request.method,
      path: new URL(request.url).pathname,
      ifMatch: request.headers.get('If-Match'),
      body: text === '' ? null : (JSON.parse(text) as unknown),
    };
    calls.push(call);
    const reply = route(call);
    if (reply.body === undefined) {
      return new Response(null, { status: reply.status });
    }
    const type = reply.status >= 400 ? 'application/problem+json' : 'application/json';
    return new Response(JSON.stringify(reply.body), {
      status: reply.status,
      headers: { 'Content-Type': type },
    });
  };
  const client = createClient<paths>({ baseUrl: 'http://nasha.test', fetch });
  return { api: createLogbookApi(client, 'nasha'), calls };
}

const problem = (status: number, detail: string) => ({ status, title: 'x', detail });

describe('logbook API calls', () => {
  it('sends If-Match with the record’s etag on every change', async () => {
    const { api, calls } = fakeApi(() => ({ status: 204 }));
    await api.deleteProject('watermaker', '"project-watermaker"');
    await api.updateNote('watermaker', 'n1', '"note-1"', 'New text');
    await api.deleteTask('watermaker', 't1', '"task-1"');
    expect(calls.map((call) => [call.method, call.path, call.ifMatch])).toEqual([
      ['DELETE', '/api/vessels/nasha/projects/watermaker', '"project-watermaker"'],
      ['PUT', '/api/vessels/nasha/projects/watermaker/notes/n1', '"note-1"'],
      ['DELETE', '/api/vessels/nasha/projects/watermaker/tasks/t1', '"task-1"'],
    ]);
    expect(calls[1]?.body).toEqual({ text: 'New text' });
  });

  it('creates notes as text only while attachments wait for slice 2', async () => {
    const { api, calls } = fakeApi(() => ({ status: 200, body: {} }));
    await api.createNote('watermaker', 'Tee fitted.');
    expect(calls[0]?.body).toEqual({ text: 'Tee fitted.', attachments: null });
  });

  it.each([
    [400, 'validation'],
    [401, 'unauthorized'],
    [403, 'forbidden'],
    [404, 'notFound'],
    [412, 'conflict'],
    [500, 'failed'],
    [503, 'failed'],
  ] as const)('reads HTTP %i as %s', async (status, kind) => {
    const { api } = fakeApi(() => ({ status, body: problem(status, 'Nope.') }));
    const result = await api.updateProject('watermaker', '"stale"', {} as never);
    expect(result).toMatchObject({ ok: false, kind, status });
    if (!result.ok) {
      expect(result.problem?.detail).toBe('Nope.');
    }
  });

  it('reports a network failure instead of hiding it', async () => {
    const client = createClient<paths>({
      baseUrl: 'http://nasha.test',
      fetch: () => Promise.reject(new TypeError('Failed to fetch')),
    });
    const result = await createLogbookApi(client, 'nasha').settings();
    expect(result).toMatchObject({ ok: false, kind: 'failed', status: 0 });
    if (!result.ok) {
      expect(describeFailure(result, READ).message).toContain(
        'couldn’t be reached (Failed to fetch)',
      );
    }
  });

  it('builds the landing page from the list alone', async () => {
    const details = sampleDetails('crew');
    const { api, calls } = fakeApi((call) => {
      if (call.path.endsWith('/logbook/settings')) {
        return { status: 200, body: sampleSettings('crew') };
      }
      return {
        status: 200,
        body: {
          projects: details.map((detail) => ({
            project: detail.project,
            tasks: detail.tasks,
            tasksTotal: detail.tasks.length,
            noteCount: detail.notesTotal,
            photoCount: 0,
            documentCount: 0,
          })),
        },
      };
    });
    const result = await api.overview();
    expect(result.ok).toBe(true);
    if (result.ok) {
      expect(result.data.projects).toHaveLength(details.length);
      const watermaker = result.data.projects.find(
        (summary) => summary.project.id === 'watermaker',
      );
      expect(watermaker?.notesTotal).toBe(7);
      expect(result.data.projects.every((summary) => summary.project.money === null)).toBe(true);
    }
    expect(calls).toHaveLength(2);
    expect(calls.filter((call) => call.method !== 'GET')).toHaveLength(0);
  });

  it('fails the whole landing page when the list can’t be read', async () => {
    const { api } = fakeApi((call) =>
      call.path.endsWith('/logbook/settings')
        ? { status: 200, body: sampleSettings('owner') }
        : { status: 500, body: problem(500, 'Cosmos is down') },
    );
    expect(await api.overview()).toMatchObject({ ok: false, kind: 'failed', status: 500 });
  });

  it('stops at sign-in when the session has ended', async () => {
    const { api } = fakeApi(() => ({ status: 401, body: problem(401, 'Sign in') }));
    expect(await api.overview()).toMatchObject({ ok: false, kind: 'unauthorized' });
  });
});

const READ = { operation: 'read' } as const;
const WRITE = { operation: 'write' } as const;

describe('refusals, in words', () => {
  const failure = (
    kind: ApiFailure['kind'],
    status: number,
    detail: string | null = null,
    errors = {},
  ): ApiFailure => ({
    ok: false,
    kind,
    status,
    problem:
      detail === null && Object.keys(errors).length === 0 ? null : { title: null, detail, errors },
  });

  it('412: someone else changed it, so reload', () => {
    const view = describeFailure(failure('conflict', 412), WRITE);
    expect(view.action).toBe('reload');
    expect(view.message).toMatch(/Someone else changed this/);
  });

  it('401: offers sign-in, and says a refused save wasn’t saved but the text is kept', () => {
    const read = describeFailure(failure('unauthorized', 401), READ);
    const write = describeFailure(failure('unauthorized', 401), WRITE);
    expect([read.action, write.action]).toEqual(['signIn', 'signIn']);
    expect(read.message).toBe('Your sign-in has ended. Sign in again to see the logbook.');
    expect(write.message).toMatch(/wasn’t saved\. What you typed is kept/);
    expect(write.message).not.toMatch(/nothing was changed/i);
  });

  it('403: a clear message that tells a read from a write, no retry', () => {
    const write = describeFailure(failure('forbidden', 403), WRITE);
    const read = describeFailure(failure('forbidden', 403), READ);
    expect([write.action, read.action]).toEqual(['none', 'none']);
    expect(write.message).toMatch(/can’t make changes/);
    expect(read.message).toMatch(/can’t see the logbook/);
  });

  it('404: a write offers Reload; a read says it isn’t there', () => {
    expect(describeFailure(failure('notFound', 404), WRITE).action).toBe('reload');
    const read = describeFailure(failure('notFound', 404), READ);
    expect(read.action).toBe('none');
    expect(read.message).not.toMatch(/Reload/);
  });

  it('a failed read offers Reload; a failed write says nothing was saved', () => {
    expect(describeFailure(failure('failed', 500), READ).action).toBe('reload');
    expect(describeFailure(failure('failed', 500), WRITE).message).toMatch(/Nothing was saved/);
  });

  it('400: puts per-field errors next to their fields', () => {
    const view = describeFailure(
      failure('validation', 400, 'One or more validation errors occurred.', {
        Title: ['Title is too long.'],
        'project.BlockedReason': ['Say why.'],
      }),
      { operation: 'write', fields: PROJECT_FIELDS },
    );
    expect(view.fieldErrors).toEqual({ title: 'Title is too long.', blockedReason: 'Say why.' });
  });

  it('400: places a lone detail by the field it names first', () => {
    const view = describeFailure(
      failure('validation', 400, 'BlockedReason is required when the status is Blocked.'),
      { operation: 'write', fields: PROJECT_FIELDS },
    );
    expect(view.fieldErrors).toEqual({
      blockedReason: 'BlockedReason is required when the status is Blocked.',
    });
    expect(view.message).toBe('BlockedReason is required when the status is Blocked.');
  });

  it('400: keeps a detail that names no single field as a message for the form', () => {
    const view = describeFailure(failure('validation', 400, 'Attachments arrive in slice 2.'), {
      operation: 'write',
      fields: PROJECT_FIELDS,
    });
    expect(view.fieldErrors).toEqual({});
    expect(view.message).toBe('Attachments arrive in slice 2.');
  });

  it('reads problem details defensively', () => {
    expect(parseProblem(null)).toBeNull();
    expect(parseProblem('plain text')).toEqual({ title: null, detail: 'plain text', errors: {} });
    expect(parseProblem({ errors: { name: 'one', other: [1, 'two'] } })?.errors).toEqual({
      name: ['one'],
      other: ['two'],
    });
  });
});
