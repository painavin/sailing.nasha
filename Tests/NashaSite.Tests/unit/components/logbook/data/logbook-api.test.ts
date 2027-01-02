/*
 * Module Name
 *
 *      logbook-api.test.ts
 *
 * Abstract
 *
 *      Tests: logbook API calls; refusals, in words.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import createClient from 'openapi-fetch';
import { describe, expect, it } from 'vitest';
import type { paths } from '@site/api/schema';
import {
  sampleDashboard,
  sampleList,
  sampleSettings,
  sampleViewPage,
} from './fixtures';
import {
  describeFailure,
  PROJECT_FIELDS,
} from '@site/components/logbook/data/forms';
import { restoreLimit } from '@site/components/logbook/data/logbook-cache';
import {
  createLogbookApi,
  paneOf,
  parseProblem,
  type ApiFailure,
} from '@site/components/logbook/data/logbook-api';

interface Call {
  method: string;
  path: string;
  search: string;
  ifMatch: string | null;
  body: unknown;
}

interface Reply {
  status: number;
  body?: unknown;
}

// A fake /api behind the real generated client, so the routes, headers and
// status handling are the real ones.
function fakeApi(route: (call: Call) => Reply) {
  const calls: Call[] = [];
  const fetch = async (request: Request): Promise<Response> => {
    const text = await request.text();
    const call: Call = {
      method: request.method,
      path: new URL(request.url).pathname,
      search: new URL(request.url).search,
      ifMatch: request.headers.get('If-Match'),
      body: text === '' ? null : (JSON.parse(text) as unknown),
    };
    calls.push(call);
    const reply = route(call);
    if (reply.body === undefined) {
      return new Response(null, { status: reply.status });
    }
    const type =
      reply.status >= 400 ? 'application/problem+json' : 'application/json';
    return new Response(JSON.stringify(reply.body), {
      status: reply.status,
      headers: { 'Content-Type': type },
    });
  };
  const client = createClient<paths>({ baseUrl: 'http://nasha.test', fetch });
  return { api: createLogbookApi(client, 'nasha'), calls };
}

function completedFirstPage() {
  return paneOf(sampleViewPage('crew', 'Completed', { extraCompleted: 49 }));
}

const problem = (status: number, detail: string) => ({
  status,
  title: 'x',
  detail,
});

describe('logbook API calls', () => {
  it('sends If-Match with the record’s etag on every change', async () => {
    const { api, calls } = fakeApi(() => ({ status: 204 }));
    await api.deleteProject('watermaker', '"project-watermaker"');
    await api.updateNote('watermaker', 'n1', '"note-1"', 'New text');
    await api.deleteTask('watermaker', 't1', '"task-1"');
    expect(calls.map((call) => [call.method, call.path, call.ifMatch])).toEqual(
      [
        [
          'DELETE',
          '/api/vessels/nasha/projects/watermaker',
          '"project-watermaker"',
        ],
        ['PUT', '/api/vessels/nasha/projects/watermaker/notes/n1', '"note-1"'],
        [
          'DELETE',
          '/api/vessels/nasha/projects/watermaker/tasks/t1',
          '"task-1"',
        ],
      ],
    );
    expect(calls[1]?.body).toEqual({ text: 'New text' });
  });

  it('creates notes with the text and the cost only', async () => {
    const { api, calls } = fakeApi(() => ({ status: 200, body: {} }));
    await api.createNote('watermaker', 'Tee fitted.');
    await api.createNote('watermaker', 'See this.', 12.5);
    expect(calls[0]?.body).toEqual({
      text: 'Tee fitted.',
    });
    expect(calls[1]?.body).toEqual({
      text: 'See this.',
      cost: 12.5,
    });
  });

  it('tells the server when a text-less note’s attachments follow', async () => {
    const { api, calls } = fakeApi(() => ({ status: 200, body: {} }));
    await api.createNote('watermaker', '', null, true);
    expect(calls[0]?.body).toEqual({
      text: '',
      filesFollow: true,
    });
  });

  it('changes a caption or a title with a PUT to the attachment', async () => {
    const { api, calls } = fakeApi(() => ({ status: 200, body: {} }));
    await api.updateAttachment('watermaker', 'n1', 'a1', { caption: 'Bow' });
    await api.updateAttachment('watermaker', 'n1', 'a2', { title: 'Guide' });
    expect(calls.map((call) => [call.method, call.path])).toEqual([
      ['PUT', '/api/vessels/nasha/projects/watermaker/notes/n1/attachments/a1'],
      ['PUT', '/api/vessels/nasha/projects/watermaker/notes/n1/attachments/a2'],
    ]);
    expect(calls[0]?.body).toEqual({ caption: 'Bow' });
    expect(calls[1]?.body).toEqual({ title: 'Guide' });
  });

  it('sends only the text and the cost on an edit', async () => {
    const { api, calls } = fakeApi(() => ({ status: 200, body: {} }));
    await api.updateNote('p', 'n', '"e"', 'text', 3);
    expect(calls[0]?.body).toEqual({ text: 'text', cost: 3 });
  });

  it('sends the spent-on day with the cost, none leaving it out or clearing it', async () => {
    const { api, calls } = fakeApi(() => ({ status: 200, body: {} }));
    await api.createNote('p', 'See.', 12.5, false, '2026-03-10T16:00:00Z');
    await api.updateNote('p', 'n', '"e"', 'text', 3, '2026-03-10T16:00:00Z');
    await api.updateNote('p', 'n', '"e"', 'text', 3, null);
    await api.updateNote('p', 'n', '"e"', 'text');
    expect(calls[0]?.body).toEqual({
      text: 'See.',
      cost: 12.5,
      spentOn: '2026-03-10T16:00:00Z',
    });
    expect(calls[1]?.body).toEqual({
      text: 'text',
      cost: 3,
      spentOn: '2026-03-10T16:00:00Z',
    });
    expect(calls[2]?.body).toEqual({ text: 'text', cost: 3, spentOn: null });
    expect(calls[3]?.body).toEqual({ text: 'text' });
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
    const result = await api.updateProject(
      'watermaker',
      '"stale"',
      {} as never,
    );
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

  it('builds the landing page from the settings, the dashboard and the first page of the view', async () => {
    const { api, calls } = fakeApi((call) => {
      if (call.path.endsWith('/logbook/settings')) {
        return { status: 200, body: sampleSettings('crew') };
      }
      if (call.path.endsWith('/logbook/dashboard')) {
        return {
          status: 200,
          body: sampleDashboard('crew', { extraCompleted: 86 }),
        };
      }
      return {
        status: 200,
        body: sampleList('crew', { view: 'Completed', extraCompleted: 86 }),
      };
    });
    const result = await api.overview('Completed');
    expect(result.ok).toBe(true);
    if (result.ok) {
      expect(result.data.pane).toMatchObject({
        view: 'Completed',
        total: 87,
        nextCursor: 'cur-10',
      });
      expect(result.data.pane.items).toHaveLength(10);
      expect(
        result.data.pane.items.every(
          (summary) => summary.project.money === null,
        ),
      ).toBe(true);
    }
    expect(calls).toHaveLength(3);
    expect(calls.filter((call) => call.method !== 'GET')).toHaveLength(0);
    expect(calls.find((call) => call.path.endsWith('/projects'))?.search).toBe(
      '?view=Completed',
    );
  });

  it('keeps the watermaker’s note count in the open pane', async () => {
    const { api } = fakeApi((call) =>
      call.path.endsWith('/projects')
        ? { status: 200, body: sampleList('owner', { view: 'Active' }) }
        : { status: 200, body: {} },
    );

    const result = await api.loadPane({ view: 'Active' });

    expect(
      result.ok &&
        result.data.items.find((item) => item.project.id === 'watermaker')
          ?.notesTotal,
    ).toBe(7);
  });

  it('asks for one view with its cursor and limit', async () => {
    const { api, calls } = fakeApi((call) => ({
      status: 200,
      body: {
        sections: [],
        pane: sampleViewPage('owner', 'Completed', {
          extraCompleted: 30,
          cursor: new URL(`http://x${call.search}`).searchParams.get('cursor'),
          limit: 10,
        }),
      },
    }));

    const result = await api.loadPane({
      view: 'Completed',
      cursor: 'cur-10',
      limit: 10,
    });

    expect(calls).toHaveLength(1);
    expect(calls[0]?.path).toBe('/api/vessels/nasha/projects');
    expect(
      new URL(`http://x${calls[0]?.search ?? ''}`).searchParams.toString(),
    ).toBe('view=Completed&cursor=cur-10&limit=10');
    expect(result.ok && result.data.items[0]?.project.id).toBe('old-10');
    expect(result.ok && result.data.nextCursor).toBe('cur-20');
  });

  it('fails when the answer has no pane', async () => {
    const { api } = fakeApi(() => ({ status: 200, body: { sections: [] } }));

    expect(await api.loadPane({ view: 'Open' })).toMatchObject({
      ok: false,
      kind: 'failed',
    });
  });

  it('loads up to a number already seen, in as many requests as the server allows', async () => {
    const { api, calls } = fakeApi((call) => {
      const query = new URL(`http://x${call.search}`).searchParams;
      return {
        status: 200,
        body: {
          sections: [],
          pane: sampleViewPage('crew', 'Completed', {
            extraCompleted: 49,
            cursor: query.get('cursor'),
            // The server cuts a limit to its maximum; here, 15.
            limit: Math.min(Number(query.get('limit')), 15),
          }),
        },
      };
    });
    const first = completedFirstPage();

    const result = await api.loadUpTo(first, 40);

    expect(result.ok && result.data.items).toHaveLength(40);
    expect(result.ok && result.data.nextCursor).toBe('cur-40');
    expect(
      calls.map((call) =>
        new URL(`http://x${call.search}`).searchParams.get('limit'),
      ),
    ).toEqual(['30', '15']);
    // Nothing to load: no request at all.
    expect((await api.loadUpTo(first, 5)).ok).toBe(true);
    expect(calls).toHaveLength(2);
  });

  it('fails the whole landing page when the list can’t be read', async () => {
    const { api } = fakeApi((call) =>
      call.path.endsWith('/logbook/settings')
        ? { status: 200, body: sampleSettings('owner') }
        : { status: 500, body: problem(500, 'Cosmos is down') },
    );
    expect(await api.overview('Open')).toMatchObject({
      ok: false,
      kind: 'failed',
      status: 500,
    });
  });

  it('stops at sign-in when the session has ended', async () => {
    const { api } = fakeApi(() => ({
      status: 401,
      body: problem(401, 'Sign in'),
    }));
    expect(await api.overview('Open')).toMatchObject({
      ok: false,
      kind: 'unauthorized',
    });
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
      detail === null && Object.keys(errors).length === 0
        ? null
        : { title: null, detail, errors },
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
    expect(read.message).toBe(
      'Your sign-in has ended. Sign in again to see the logbook.',
    );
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
    expect(describeFailure(failure('notFound', 404), WRITE).action).toBe(
      'reload',
    );
    const read = describeFailure(failure('notFound', 404), READ);
    expect(read.action).toBe('none');
    expect(read.message).not.toMatch(/Reload/);
  });

  it('a failed read offers Reload; a failed write says nothing was saved', () => {
    expect(describeFailure(failure('failed', 500), READ).action).toBe('reload');
    expect(describeFailure(failure('failed', 500), WRITE).message).toMatch(
      /Nothing was saved/,
    );
  });

  it('400: puts per-field errors next to their fields', () => {
    const view = describeFailure(
      failure('validation', 400, 'One or more validation errors occurred.', {
        Title: ['Title is too long.'],
        'project.BlockedReason': ['Say why.'],
      }),
      { operation: 'write', fields: PROJECT_FIELDS },
    );
    expect(view.fieldErrors).toEqual({
      title: 'Title is too long.',
      blockedReason: 'Say why.',
    });
  });

  it('400: places a lone detail by the field it names first', () => {
    const view = describeFailure(
      failure(
        'validation',
        400,
        'BlockedReason is required when the status is Blocked.',
      ),
      { operation: 'write', fields: PROJECT_FIELDS },
    );
    expect(view.fieldErrors).toEqual({
      blockedReason: 'BlockedReason is required when the status is Blocked.',
    });
    expect(view.message).toBe(
      'BlockedReason is required when the status is Blocked.',
    );
  });

  it('400: keeps a detail that names no single field as a message for the form', () => {
    const view = describeFailure(
      failure('validation', 400, 'Attachments arrive in slice 2.'),
      {
        operation: 'write',
        fields: PROJECT_FIELDS,
      },
    );
    expect(view.fieldErrors).toEqual({});
    expect(view.message).toBe('Attachments arrive in slice 2.');
  });

  it('reads problem details defensively', () => {
    expect(parseProblem(null)).toBeNull();
    expect(parseProblem('plain text')).toEqual({
      title: null,
      detail: 'plain text',
      errors: {},
    });
    expect(
      parseProblem({ errors: { name: 'one', other: [1, 'two'] } })?.errors,
    ).toEqual({
      name: ['one'],
      other: ['two'],
    });
  });
});

describe('coming back to the list', () => {
  function pagedApi(maxPage: number) {
    return fakeApi((call) => {
      if (call.path.endsWith('/logbook/settings')) {
        return { status: 200, body: sampleSettings('crew') };
      }
      if (call.path.endsWith('/logbook/dashboard')) {
        return {
          status: 200,
          body: sampleDashboard('crew', { extraCompleted: 149 }),
        };
      }
      const query = new URL(`http://x${call.search}`).searchParams;
      return {
        status: 200,
        body: {
          sections: [],
          pane: sampleViewPage('crew', 'Completed', {
            extraCompleted: 149,
            cursor: query.get('cursor'),
            limit: Math.min(Number(query.get('limit') ?? 10), maxPage),
          }),
        },
      };
    });
  }
  const limits = (calls: { search: string }[]) =>
    calls
      .filter((call) => call.search.includes('view='))
      .map((call) =>
        new URL(`http://x${call.search}`).searchParams.get('limit'),
      );

  it('asks for the saved count in the first request, and skips settings it already holds', async () => {
    const { api, calls } = pagedApi(100);

    const result = await api.overview('Completed', {
      settings: sampleSettings('crew'),
      limit: 60,
    });

    expect(result.ok && result.data.pane.items).toHaveLength(60);
    expect(limits(calls)).toEqual(['60']);
    expect(calls.some((call) => call.path.endsWith('/logbook/settings'))).toBe(
      false,
    );
    expect(calls).toHaveLength(2);
  });

  it('fetches the settings when none are held', async () => {
    const { api, calls } = pagedApi(100);

    await api.overview('Completed');

    expect(calls.some((call) => call.path.endsWith('/logbook/settings'))).toBe(
      true,
    );
    expect(limits(calls)).toEqual([null]);
  });

  it('falls back to the cap and then loads the rest in as few calls as possible', async () => {
    const { api, calls } = pagedApi(100);
    const target = 150;

    const first = await api.overview('Completed', {
      limit: restoreLimit(target) ?? 0,
    });
    expect(first.ok && first.data.pane.items).toHaveLength(100);
    const rest = await api.loadUpTo(
      (first as { data: { pane: ReturnType<typeof paneOf> } }).data.pane,
      target,
    );

    expect(rest.ok && rest.data.items).toHaveLength(150);
    expect(limits(calls)).toEqual(['100', '50']);
  });
});

describe('search', () => {
  it('asks the search route with the words as q, and passes a 429 on', async () => {
    const { api, calls } = fakeApi((call) =>
      call.search.includes('q=slow')
        ? { status: 429, body: { status: 429, title: 'Too Many Requests' } }
        : { status: 200, body: { results: [], total: 0, truncated: false } },
    );

    const found = await api.search('winch service');
    const limited = await api.search('slow');

    expect(calls[0]?.path).toBe('/api/vessels/nasha/logbook/search');
    expect(new URLSearchParams(calls[0]?.search).get('q')).toBe(
      'winch service',
    );
    expect(found.ok).toBe(true);
    expect(!limited.ok && limited.status).toBe(429);
  });
});

describe('remembering changes', () => {
  it('tells the page after every create, change and delete, done or refused', async () => {
    let written = 0;
    const calls: number[] = [];
    const client = createClient<paths>({
      baseUrl: 'http://nasha.test',
      fetch: () =>
        Promise.resolve(
          new Response(null, { status: calls.length % 2 === 0 ? 204 : 412 }),
        ),
    });
    const api = createLogbookApi(client, 'nasha', {
      onWrite: () => {
        written += 1;
      },
    });

    for (const write of [
      () => api.deleteProject('p', '"e"'),
      () => api.deleteTask('p', 't', '"e"'),
      () => api.deleteNote('p', 'n', '"e"'),
      () => api.updateNote('p', 'n', '"e"', 'text'),
    ]) {
      await write();
      calls.push(written);
    }

    expect(written).toBe(4);
  });

  it('does not tell the page about reads', async () => {
    let written = 0;
    const client = createClient<paths>({
      baseUrl: 'http://nasha.test',
      fetch: () =>
        Promise.resolve(
          Response.json({ sections: [], pane: sampleViewPage('crew', 'Open') }),
        ),
    });
    const api = createLogbookApi(client, 'nasha', {
      onWrite: () => {
        written += 1;
      },
    });

    await api.loadPane({ view: 'Open' });
    await api.listNotes('p');

    expect(written).toBe(0);
  });
});
