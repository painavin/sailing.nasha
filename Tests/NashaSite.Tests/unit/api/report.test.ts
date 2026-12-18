/*
 * Module Name
 *
 *      report.test.ts
 *
 * Abstract
 *
 *      Tests: reportingMiddleware.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import { describe, expect, it, vi } from 'vitest';
import type { ClientEvent } from '@site/lib/client-log';
import {
  installApiReporting,
  operationOf,
  reportingMiddleware,
  stepFor,
} from '@site/api/report';

const TRACE = '4bf92f3577b34da6a3ce929d0e0e4736';

async function run(options: {
  status?: number;
  headers?: Record<string, string>;
  id?: string;
}) {
  const reports: ClientEvent[] = [];
  const ticks = [1000, 1250];
  const middleware = reportingMiddleware(
    (event) => reports.push(event),
    () => ticks.shift() ?? 0,
  );
  const request = new Request(
    'https://sailingnasha.com/api/vessels/nasha/projects?cursor=secret',
    {
      method: 'get',
    },
  );
  const context = {
    request,
    id: options.id ?? 'a',
    schemaPath: '/api/vessels/{vesselId}/projects',
  };
  await middleware.onRequest?.(context as never);
  await middleware.onResponse?.({
    ...context,
    response: new Response(null, {
      status: options.status ?? 200,
      headers: options.headers ?? {},
    }),
  } as never);
  return reports;
}

describe('reportingMiddleware', () => {
  it('names the route template, never the real path or query', () => {
    expect(operationOf('get', '/api/vessels/{vesselId}/projects')).toBe(
      'GET /api/vessels/{vesselId}/projects',
    );
  });

  it('reports a 5xx with status, reference, duration and whether Server-Timing was there', async () => {
    const reports = await run({
      status: 500,
      headers: {
        'X-Trace-Id': TRACE,
        'Server-Timing': 'coldstart;dur=812, total;dur=951',
      },
    });

    expect(reports).toEqual([
      {
        event: 'api.call-failed',
        step: 'server-error',
        operation: 'GET /api/vessels/{vesselId}/projects',
        status: 500,
        reference: TRACE.slice(0, 12),
        serverTiming: true,
        coldStart: true,
        durationMs: 250,
      },
    ]);
  });

  it('reports a 5xx with no reference so a failure before our code is visible', async () => {
    const [event] = await run({ status: 502 });

    expect(event).toMatchObject({ status: 502, serverTiming: false });
    expect(event?.reference).toBeUndefined();
    expect(event?.coldStart).toBeUndefined();
  });

  it('does not report successes or 4xx answers (the server logged those)', async () => {
    expect(await run({ status: 200 })).toEqual([]);
    expect(await run({ status: 404 })).toEqual([]);
    expect(await run({ status: 412 })).toEqual([]);
  });

  it('reports a network failure by the error class, with no message', () => {
    const reports: ClientEvent[] = [];
    const middleware = reportingMiddleware(
      (event) => reports.push(event),
      () => 2000,
    );
    const request = new Request('https://sailingnasha.com/api/x', {
      method: 'post',
    });

    void middleware.onError?.({
      error: new TypeError('Failed to fetch https://x/?sig=1'),
      request,
      id: 'zzz',
      schemaPath: '/api/x',
    } as never);

    expect(reports).toEqual([
      {
        event: 'api.call-failed',
        step: 'network',
        operation: 'POST /api/x',
        errorName: 'TypeError',
      },
    ]);
    expect(JSON.stringify(reports)).not.toContain('sig=');
  });

  it('tells timeouts and aborts from a lost connection', () => {
    expect(stepFor(new DOMException('slow', 'TimeoutError'))).toBe('timeout');
    expect(stepFor(new DOMException('gone', 'AbortError'))).toBe('aborted');
    expect(stepFor(new TypeError('Failed to fetch'))).toBe('network');
  });

  it('installs once per client', () => {
    const client = { use: vi.fn() };

    installApiReporting(client);
    installApiReporting(client);

    expect(client.use).toHaveBeenCalledOnce();
  });
});
