/*
 * Module Name
 *
 *      trace-reference.ts
 *
 * Reference
 *
 *      docs/architecture/common/observability.md section 1
 *
 * Abstract
 *
 *      The short reference shown in error messages: the first characters of the
 *      server's trace id, which is the Application Insights operation id, so
 *      `OperationId startswith "<reference>"` finds the call. It identifies no
 *      person.
 *
 * Author
 *
 *      Navin Pai
 *
 */
export const TRACE_HEADER = 'X-Trace-Id';
export const REFERENCE_LENGTH = 12;

const TRACE_ID = /^[0-9a-f]{32}$/;

function shorten(traceId: unknown): string | null {
  return typeof traceId === 'string' && TRACE_ID.test(traceId.toLowerCase())
    ? traceId.toLowerCase().slice(0, REFERENCE_LENGTH)
    : null;
}

// From the response header, else the 500 problem body's traceId.
export function referenceOf(
  response: { headers?: { get: (name: string) => string | null } } | undefined,
  body?: unknown,
): string | null {
  const fromHeader = shorten(response?.headers?.get(TRACE_HEADER));
  if (fromHeader !== null) {
    return fromHeader;
  }
  return typeof body === 'object' && body !== null
    ? shorten((body as { traceId?: unknown }).traceId)
    : null;
}

// Plain text, so it reads the same in a live region and can be copied.
export function withReference(
  message: string,
  reference: string | null | undefined,
): string {
  return reference === null || reference === undefined || reference === ''
    ? message
    : `${message} Reference: ${reference}.`;
}
