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

describe('logbook overview concurrency', () => {
  it('starts the dashboard after the first answer', async () => {
    const order: string[] = [];
    const fetch = async (request: Request): Promise<Response> => {
      const path = new URL(request.url).pathname;
      order.push(path);
      await new Promise((resolve) => setTimeout(resolve, 20));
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
    expect(order).toHaveLength(3);
    expect(order[2]).toMatch(/dashboard$/);

    order.length = 0;
    await api.overview('Open', { settings: sampleSettings('crew') });
    expect(order).toHaveLength(2);
  });
});
