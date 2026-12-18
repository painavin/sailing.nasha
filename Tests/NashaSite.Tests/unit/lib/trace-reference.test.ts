/*
 * Module Name
 *
 *      trace-reference.test.ts
 *
 * Abstract
 *
 *      Tests: referenceOf; withReference.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import { describe, expect, it } from 'vitest';
import {
  REFERENCE_LENGTH,
  TRACE_HEADER,
  referenceOf,
  withReference,
} from '@site/lib/trace-reference';

const TRACE = '4bf92f3577b34da6a3ce929d0e0e4736';
const headers = (value: string | null) => ({
  headers: { get: (name: string) => (name === TRACE_HEADER ? value : null) },
});

describe('referenceOf', () => {
  it('shortens the trace id header', () => {
    expect(referenceOf(headers(TRACE))).toBe(TRACE.slice(0, REFERENCE_LENGTH));
    expect(referenceOf(headers(TRACE.toUpperCase()))).toBe(
      TRACE.slice(0, REFERENCE_LENGTH),
    );
  });

  it('falls back to the problem body traceId when the header is missing', () => {
    expect(referenceOf(headers(null), { traceId: TRACE })).toBe(
      TRACE.slice(0, REFERENCE_LENGTH),
    );
  });

  it('prefers the header', () => {
    expect(referenceOf(headers(TRACE), { traceId: 'f'.repeat(32) })).toBe(
      TRACE.slice(0, REFERENCE_LENGTH),
    );
  });

  it('is null for anything that is not a 32-character hex trace id', () => {
    expect(referenceOf(headers('0HN7SOMEKESTREL'))).toBeNull();
    expect(referenceOf(headers(''), { traceId: 'x' })).toBeNull();
    expect(referenceOf(undefined)).toBeNull();
    expect(referenceOf(headers(null), 'a string')).toBeNull();
    expect(referenceOf(headers(null), null)).toBeNull();
  });
});

describe('withReference', () => {
  it('adds a plain, copyable sentence', () => {
    expect(
      withReference(
        'The logbook answered with an error (HTTP 500).',
        'abc123def456',
      ),
    ).toBe(
      'The logbook answered with an error (HTTP 500). Reference: abc123def456.',
    );
  });

  it('leaves the message alone without a reference', () => {
    expect(withReference('Hello.', null)).toBe('Hello.');
    expect(withReference('Hello.', undefined)).toBe('Hello.');
    expect(withReference('Hello.', '')).toBe('Hello.');
  });
});
