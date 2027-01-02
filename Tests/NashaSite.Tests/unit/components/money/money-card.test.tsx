/*
 * Module Name
 *
 *      money-card.test.tsx
 *
 * Reference
 *
 *      docs/architecture/logbook/money-card.md section 3
 *
 * Abstract
 *
 *      Tests: the Money card as drawn for each role and group, and the
 *      request it sends.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import { renderToStaticMarkup } from 'react-dom/server';
import { afterEach, describe, expect, it, vi } from 'vitest';
import {
  MoneyAnswerView,
  MoneyCard,
  phaseFor,
  summary,
} from '@site/components/money/MoneyCard';
import { moneyApi } from '@site/components/money/money-api';
import {
  groupsFor,
  type MoneyAnswer,
} from '@site/components/money/money-types';

const answer = (overrides: Partial<MoneyAnswer> = {}): MoneyAnswer => ({
  area: 'Maintenance',
  period: 'last-12-months',
  group: 'Series',
  years: [2025, 2026],
  spent: 1840.5,
  rows: [
    { key: 'series:oil', label: 'Port engine oil', spent: 1420.5, count: 11 },
    { key: 'series:none', label: 'Not in a series', spent: 420, count: 1 },
  ],
  ...overrides,
});

afterEach(() => {
  vi.unstubAllGlobals();
});

describe('the Money card', () => {
  it('draws nothing for someone who cannot see Money', () => {
    const read = vi.fn();
    const html = renderToStaticMarkup(
      <MoneyCard area="Projects" canSeeMoney={false} api={{ read }} />,
    );
    expect(html).toBe('');
    expect(read).not.toHaveBeenCalled();
  });

  it('draws the controls and Last 12 months first for Money readers', () => {
    const html = renderToStaticMarkup(
      <MoneyCard
        area="Projects"
        canSeeMoney
        api={{ read: () => new Promise(() => undefined) }}
      />,
    );
    expect(html).toContain('aria-label="Money"');
    expect(html).toContain('<option value="last-12-months" selected');
    expect(html).toContain('>All time</option>');
    expect(html).toContain('Loading…');
  });

  it('offers Series on Maintenance and Kind on Inventory only', () => {
    expect(groupsFor('Projects')).toEqual([
      'Total',
      'Year',
      'Month',
      'Category',
    ]);
    expect(groupsFor('Maintenance')).toContain('Series');
    expect(groupsFor('Maintenance')).not.toContain('Kind');
    expect(groupsFor('Inventory')).toContain('Kind');
    expect(groupsFor('Inventory')).not.toContain('Series');
  });

  it('draws the total in dollars and a bar per row', () => {
    const html = renderToStaticMarkup(<MoneyAnswerView answer={answer()} />);
    expect(html).toContain('$1,840.50');
    expect(html).toContain('12 items');
    expect(html).toContain('Port engine oil');
    expect(html).toContain('$1,420.50');
    expect(html).toContain('1 item<');
    expect(html.match(/class="lb-bar"/g)?.length).toBe(2);
    expect(html).not.toMatch(/USD|EUR/);
  });

  it('draws the total alone when the group is Total', () => {
    const html = renderToStaticMarkup(
      <MoneyAnswerView
        answer={answer({
          group: 'Total',
          rows: [{ key: 'total', label: 'Total', spent: 1840.5, count: 12 }],
        })}
      />,
    );
    expect(html).toContain('$1,840.50');
    expect(html).not.toContain('lb-money-rows');
  });

  it('says so when nothing was spent', () => {
    const html = renderToStaticMarkup(
      <MoneyAnswerView answer={answer({ spent: 0, rows: [] })} />,
    );
    expect(html).toContain('Nothing spent in this period.');
  });
});

describe('what the card keeps on screen', () => {
  const ready = { state: 'ready' as const, answer: answer() };
  const old = { ask: 'Projects|last-12-months|Total', phase: ready };

  it('keeps the old figures while a refresh of the same question is out', () => {
    expect(phaseFor(old, 'Projects|last-12-months|Total')).toBe(ready);
  });

  it('says Loading for a new question, never the old figures', () => {
    expect(phaseFor(old, 'Projects|all|Total')).toEqual({ state: 'loading' });
    expect(phaseFor(null, 'Projects|all|Total')).toEqual({ state: 'loading' });
  });

  it('announces the total for the live region', () => {
    expect(summary(answer())).toBe('$1,840.50 spent in 12 items');
  });

  it('has one polite live region that is always drawn', () => {
    const html = renderToStaticMarkup(
      <MoneyCard
        area="Projects"
        canSeeMoney
        api={{ read: () => new Promise(() => undefined) }}
      />,
    );
    expect(html).toContain('role="status" aria-live="polite"');
  });
});

describe('the Money request', () => {
  it('sends area, period and the lower-case group', async () => {
    const fetched = vi.fn(() =>
      Promise.resolve(new Response(JSON.stringify(answer()), { status: 200 })),
    );
    vi.stubGlobal('fetch', fetched);
    const result = await moneyApi().read('Inventory', 'year:2026', 'Kind');
    expect(result.ok).toBe(true);
    const calls = fetched.mock.calls as unknown as [string][];
    expect(calls[0]?.[0]).toBe(
      '/api/vessels/nasha/money?area=Inventory&period=year%3A2026&group=kind',
    );
  });

  it('reports a 404 as a failure, never as data', async () => {
    vi.stubGlobal(
      'fetch',
      vi.fn(() => Promise.resolve(new Response('', { status: 404 }))),
    );
    const result = await moneyApi().read('Projects', 'all', 'Total');
    expect(result.ok).toBe(false);
  });
});
