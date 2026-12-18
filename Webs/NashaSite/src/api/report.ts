/*
 * Module Name
 *
 *      report.ts
 *
 * Reference
 *
 *      docs/architecture/common/observability.md section 1
 *
 * Abstract
 *
 *      Reports API calls that end in a network error, a timeout or a 5xx,
 *      through openapi-fetch's own middleware, so no call site changes.
 *
 * Author
 *
 *      Navin Pai
 *
 */
// It sees the route template (never the real path), the status, the time taken
// and the server's reference, and nothing of the request or response body.
import type { Middleware } from 'openapi-fetch';
import {
  errorNameOf,
  reportClientEvent,
  type ClientEvent,
} from '../lib/client-log';
import { referenceOf } from '../lib/trace-reference';

const started = new Map<string, number>();
const installed = new WeakSet<object>();

// openapi-fetch gives the route template ("/api/vessels/{vesselId}/projects"),
// so no id or name can appear.
export function operationOf(method: string, schemaPath: string): string {
  return `${method.toUpperCase()} ${schemaPath}`;
}

export function stepFor(error: unknown): NonNullable<ClientEvent['step']> {
  const name = errorNameOf(error);
  if (name === 'TimeoutError') {
    return 'timeout';
  }
  return name === 'AbortError' ? 'aborted' : 'network';
}

export function reportingMiddleware(
  report: (event: ClientEvent) => void = reportClientEvent,
  now: () => number = Date.now,
): Middleware {
  const took = (id: string): number | undefined => {
    const begin = started.get(id);
    started.delete(id);
    return begin === undefined
      ? undefined
      : Math.max(0, Math.round(now() - begin));
  };
  return {
    onRequest({ id }) {
      started.set(id, now());
      return undefined;
    },
    onResponse({ request, response, id, schemaPath }) {
      const durationMs = took(id);
      if (response.status >= 500) {
        const timing = response.headers.get('Server-Timing');
        const reference = referenceOf(response);
        report({
          event: 'api.call-failed',
          step: 'server-error',
          operation: operationOf(request.method, schemaPath),
          status: response.status,
          // No reference means the answer didn't come from our code: the host
          // or the proxy failed first.
          ...(reference === null ? {} : { reference }),
          serverTiming: timing !== null,
          ...(timing === null
            ? {}
            : { coldStart: /(^|,\s*)coldstart;/.test(timing) }),
          ...(durationMs === undefined ? {} : { durationMs }),
        });
      }
      return undefined;
    },
    onError({ error, request, id, schemaPath }) {
      const durationMs = took(id);
      report({
        event: 'api.call-failed',
        step: stepFor(error),
        operation: operationOf(request.method, schemaPath),
        errorName: errorNameOf(error),
        ...(durationMs === undefined ? {} : { durationMs }),
      });
      return undefined;
    },
  };
}

// Once per client, however many times the logbook asks for its API.
export function installApiReporting(client: {
  use: (...middleware: Middleware[]) => void;
}): void {
  if (installed.has(client)) {
    return;
  }
  installed.add(client);
  client.use(reportingMiddleware());
}
