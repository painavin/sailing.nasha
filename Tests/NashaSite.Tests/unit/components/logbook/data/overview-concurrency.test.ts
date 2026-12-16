/*
 * Module Name
 *
 *      overview-concurrency.test.ts
 *
 * Abstract
 *
 *      Tests: logbook overview concurrency.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import createClient from 'openapi-fetch';
import { describe, expect, it } from 'vitest';
import type { paths } from '@site/api/schema';
import { sampleDashboard, sampleList, sampleSettings } from './fixtures';
import { createLogbookApi } from '@site/components/logbook/data/logbook-api';

// The header's /api/me is in flight too, so the overview may use at most two (site-design, API calls).
describe('logbook overview concurrency', () => {
  it('has at most two calls in flight, the dashboard following the first answer', async () => {
    let active = 0;
    let peak = 0;
    const order: string[] = [];
    const fetch = async (request: Request): Promise<Response> => {
      const path = new URL(request.url).pathname;
      active += 1;
      peak = Math.max(peak, active);
      order.push(path);
      await new Promise((resolve) => setTimeout(resolve, 20));
      active -= 1;
      const body = path.endsWith('/logbook/settings')
        ? sampleSettings('crew')
        : path.endsWith('/logbook/dashboard')
          ? sampleDashboard('crew')
          : sampleList('crew', { view: 'Open' });
      return new Response(JSON.stringify(body), {
        status: 200,
        headers: { 'Content-Type': 'application/json' },
      });
    };
    const client = createClient<paths>({ baseUrl: 'http://nasha.test', fetch });
    const api = createLogbookApi(client, 'nasha');
    const result = await api.overview('Open');
    expect(result.ok).toBe(true);
    expect(peak).toBeLessThanOrEqual(2);
    expect(order).toHaveLength(3);
    expect(order[2]).toMatch(/dashboard$/);

    peak = 0;
    await api.overview('Open', { settings: sampleSettings('crew') });
    expect(peak).toBeLessThanOrEqual(2);
  });
});
