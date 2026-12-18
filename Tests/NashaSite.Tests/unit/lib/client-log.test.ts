/*
 * Module Name
 *
 *      client-log.test.ts
 *
 * Abstract
 *
 *      Tests: createClientLog; scrub.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import { describe, expect, it, vi } from 'vitest';
import {
  CLIENT_LOG_PATH,
  MAX_EVENTS_PER_PAGE,
  browserFamily,
  createClientLog,
  errorNameOf,
  fingerprint,
  installGlobalErrorReporting,
  osFamily,
  scrub,
  type ClientEvent,
  type ClientLogEnv,
} from '@site/lib/client-log';

const SAFARI_IOS =
  'Mozilla/5.0 (iPhone; CPU iPhone OS 17_2 like Mac OS X) AppleWebKit/605.1.15 (KHTML, like Gecko) Version/17.2 Mobile/15E148 Safari/604.1';

function setup(patch: Partial<ClientLogEnv> = {}) {
  const sent: { url: string; body: string }[] = [];
  const env: ClientLogEnv = {
    path: () => '/logbook/project',
    userAgent: () => SAFARI_IOS,
    saveData: () => false,
    online: () => true,
    sendBeacon: (url, data) => {
      void data.text().then((body) => sent.push({ url, body }));
      return true;
    },
    ...patch,
  };
  const log = createClientLog(env);
  log.enable();
  return { log, env, sent };
}

const flush = () => new Promise((resolve) => setTimeout(resolve, 0));
const bodies = (sent: { body: string }[]) =>
  sent.map((item) => JSON.parse(item.body) as Record<string, unknown>);

const blockFailure = (patch: Partial<ClientEvent> = {}): ClientEvent => ({
  event: 'upload.failed',
  step: 'block',
  status: 403,
  errorCode: 'AuthorizationPermissionMismatch',
  blockIndex: 1,
  ...patch,
});

describe('createClientLog', () => {
  it('sends nothing until it is enabled', async () => {
    const sent: string[] = [];
    const log = createClientLog({
      ...setup().env,
      sendBeacon: (_url, data) => {
        void data.text().then((body) => sent.push(body));
        return true;
      },
    });

    log.report(blockFailure());
    await flush();

    expect(sent).toEqual([]);
  });

  it('posts a scrubbed JSON body to the one endpoint with sendBeacon', async () => {
    const { log, sent } = setup();

    log.report(blockFailure());
    await flush();

    expect(sent).toHaveLength(1);
    expect(sent[0]?.url).toBe(CLIENT_LOG_PATH);
    expect(bodies(sent)[0]).toEqual({
      event: 'upload.failed',
      step: 'block',
      status: 403,
      errorCode: 'AuthorizationPermissionMismatch',
      blockIndex: 1,
      page: '/logbook/project',
      browser: 'safari',
      os: 'ios',
      online: true,
    });
  });

  it('falls back to a keepalive fetch when sendBeacon is missing or refuses', () => {
    const fetchSpy = vi.fn(() => Promise.resolve({}));
    const refusing = setup({ sendBeacon: () => false, fetch: fetchSpy });
    const base = setup().env;
    const missing = createClientLog({
      path: base.path,
      userAgent: base.userAgent,
      saveData: base.saveData,
      online: base.online,
      fetch: fetchSpy,
    });
    missing.enable();

    refusing.log.report(blockFailure());
    missing.report(blockFailure());

    expect(fetchSpy).toHaveBeenCalledTimes(2);
    const [url, init] = fetchSpy.mock.calls[0] as unknown as [
      string,
      RequestInit,
    ];
    expect(url).toBe(CLIENT_LOG_PATH);
    expect(init).toMatchObject({
      method: 'POST',
      keepalive: true,
      credentials: 'same-origin',
    });
  });

  it('never throws, whatever the transport does', async () => {
    const throwingBeacon = setup({
      sendBeacon: () => {
        throw new Error('beacon exploded');
      },
    });
    const rejectingFetch = setup({
      sendBeacon: () => false,
      fetch: () => Promise.reject(new Error('offline')),
    });
    const throwingFetch = setup({
      sendBeacon: () => false,
      fetch: () => {
        throw new Error('sync boom');
      },
    });
    const brokenEnv = setup({
      path: () => {
        throw new Error('no location');
      },
    });

    expect(() => {
      throwingBeacon.log.report(blockFailure());
      rejectingFetch.log.report(blockFailure());
      throwingFetch.log.report(blockFailure());
      brokenEnv.log.report(blockFailure());
    }).not.toThrow();
    await flush();
  });

  it('sends the same failure once per page load', async () => {
    const { log, sent } = setup();

    log.report(blockFailure());
    log.report(blockFailure());
    log.report(blockFailure({ blockIndex: 2 }));
    log.report(blockFailure({ errorCode: 'ServerBusy' }));
    await flush();

    expect(sent).toHaveLength(3);
  });

  it('stops at the cap per page load', async () => {
    const { log, sent } = setup();

    for (let blockIdx = 0; blockIdx < MAX_EVENTS_PER_PAGE + 10; blockIdx += 1) {
      log.report(blockFailure({ blockIndex: blockIdx }));
    }
    await flush();

    expect(sent).toHaveLength(MAX_EVENTS_PER_PAGE);
  });

  it('is off for a visitor with data-saver on', async () => {
    const { log, sent } = setup({ saveData: () => true });

    log.report(blockFailure());
    await flush();

    expect(sent).toEqual([]);
  });

  it('drops an event the server would refuse instead of sending it', async () => {
    const { log, sent } = setup();

    log.report({ event: 'made.up' as ClientEvent['event'] });
    await flush();

    expect(sent).toEqual([]);
  });
});

describe('scrub', () => {
  const env = setup().env;

  it('drops every field that does not fit its rule', () => {
    const wire = scrub(
      {
        event: 'api.call-failed',
        step: 'a free text step' as NonNullable<ClientEvent['step']>,
        operation: 'POST /api/vessels/nasha?token=secret',
        status: 700,
        errorCode: 'navin@example.com',
        errorName: 'TypeError',
        blockIndex: -1,
        bytes: 1.5,
        reference: 'XYZ',
        fingerprint: 'nothex',
        contentType: 'image/heic' as NonNullable<ClientEvent['contentType']>,
      },
      env,
    );

    expect(wire).toEqual({
      event: 'api.call-failed',
      errorCode: 'navinexamplecom',
      errorName: 'TypeError',
      page: '/logbook/project',
      browser: 'safari',
      os: 'ios',
      online: true,
    });
  });

  it('turns SDK codes into plain tokens', () => {
    expect(
      scrub({ event: 'upload.failed', errorCode: 'REQUEST_SEND_ERROR' }, env)
        ?.errorCode,
    ).toBe('REQUESTSENDERROR');
  });

  it('never sends a query string, a fragment or an address as the page', () => {
    for (const path of [
      '/logbook?id=1',
      '/logbook#x',
      'https://evil.example/',
      '/a b',
      '/' + 'a'.repeat(200),
    ]) {
      const wire = scrub({ event: 'page.error' }, { ...env, path: () => path });
      expect(wire?.page, path).toBeUndefined();
    }
    expect(
      scrub({ event: 'page.error' }, { ...env, path: () => '/logbook/project' })
        ?.page,
    ).toBe('/logbook/project');
  });

  it('keeps route templates and drops real paths with ids and query', () => {
    expect(
      scrub(
        {
          event: 'api.call-failed',
          operation: 'GET /api/vessels/{vesselId}/projects',
        },
        env,
      )?.operation,
    ).toBe('GET /api/vessels/{vesselId}/projects');
    expect(
      scrub(
        {
          event: 'api.call-failed',
          operation: 'GET /api/vessels/nasha/projects?x=1',
        },
        env,
      )?.operation,
    ).toBeUndefined();
  });

  it('accepts numbers sitting on their limits', () => {
    const wire = scrub(
      {
        event: 'upload.failed',
        status: 599,
        bytes: 10_000_000_000,
        attempt: 100,
      },
      env,
    );

    expect(wire).toMatchObject({
      status: 599,
      bytes: 10_000_000_000,
      attempt: 100,
    });
    expect(
      scrub({ event: 'upload.failed', status: 600 }, env)?.status,
    ).toBeUndefined();
  });

  it('never carries a field it was not told about, so a file name or note text cannot ride along', () => {
    const sneaky = {
      event: 'upload.failed',
      fileName: 'passport.pdf',
      text: 'private',
      url: 'https://x/?sig=1',
    } as ClientEvent;

    const wire = JSON.stringify(scrub(sneaky, env));

    expect(wire).not.toMatch(/passport|private|sig=|fileName|https/);
  });
});

describe('helpers', () => {
  it('fingerprints are 8 hex characters and stable', () => {
    expect(fingerprint('Failed to fetch')).toMatch(/^[0-9a-f]{8}$/);
    expect(fingerprint('Failed to fetch')).toBe(fingerprint('Failed to fetch'));
    expect(fingerprint('a')).not.toBe(fingerprint('b'));
    expect(fingerprint('')).toMatch(/^[0-9a-f]{8}$/);
  });

  it('error names are plain tokens or just Error', () => {
    expect(errorNameOf(new TypeError('x'))).toBe('TypeError');
    expect(errorNameOf('a string')).toBe('Error');
    expect(
      errorNameOf(Object.assign(new Error('x'), { name: 'with spaces!' })),
    ).toBe('Error');
  });

  it('names the browser and the system by family only', () => {
    expect(browserFamily(SAFARI_IOS)).toBe('safari');
    expect(
      browserFamily('Mozilla/5.0 Chrome/120.0 Safari/537.36 Edg/120.0'),
    ).toBe('edge');
    expect(browserFamily('Mozilla/5.0 Chrome/120.0 Safari/537.36')).toBe(
      'chrome',
    );
    expect(browserFamily('Mozilla/5.0 Gecko/20100101 Firefox/121.0')).toBe(
      'firefox',
    );
    expect(browserFamily('curl/8')).toBe('other');
    expect(osFamily(SAFARI_IOS)).toBe('ios');
    expect(osFamily('Mozilla/5.0 (Linux; Android 14)')).toBe('android');
    expect(osFamily('Mozilla/5.0 (Macintosh; Intel Mac OS X 10_15_7)')).toBe(
      'macos',
    );
    expect(osFamily('Mozilla/5.0 (Windows NT 10.0)')).toBe('windows');
  });
});

describe('installGlobalErrorReporting', () => {
  function fakeWindow() {
    const handlers = new Map<string, (event: unknown) => void>();
    const target = {
      addEventListener: (type: string, listener: (event: unknown) => void) => {
        handlers.set(type, listener);
      },
    };
    return {
      target: target as unknown as Parameters<
        typeof installGlobalErrorReporting
      >[0],
      handlers,
    };
  }

  it('reports the error class and a hash of the message, never the message, file or stack', () => {
    const { target, handlers } = fakeWindow();
    const report = vi.fn();
    installGlobalErrorReporting(target, report);

    handlers.get('error')?.({
      error: new RangeError('secret note text'),
      message: 'Uncaught RangeError: secret note text',
      filename: 'https://sailingnasha.com/_astro/app.js',
    });

    expect(report).toHaveBeenCalledOnce();
    const event = report.mock.calls[0]?.[0] as ClientEvent;
    expect(event).toMatchObject({
      event: 'page.error',
      step: 'error',
      errorName: 'RangeError',
    });
    expect(event.fingerprint).toMatch(/^[0-9a-f]{8}$/);
    expect(JSON.stringify(event)).not.toMatch(/secret|_astro/);
  });

  it('reports a rejected promise by its class, and a non-error reason as Error', () => {
    const { target, handlers } = fakeWindow();
    const report = vi.fn();
    installGlobalErrorReporting(target, report);
    const rejection = handlers.get('unhandledrejection');

    rejection?.({ reason: new TypeError('Failed to fetch') });
    rejection?.({ reason: 'plain string with text' });

    expect(report.mock.calls[0]?.[0]).toMatchObject({
      step: 'unhandledrejection',
      errorName: 'TypeError',
    });
    expect(report.mock.calls[1]?.[0]).toMatchObject({
      step: 'unhandledrejection',
      errorName: 'Error',
    });
    expect(JSON.stringify(report.mock.calls)).not.toContain('plain string');
  });
});
