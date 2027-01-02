/*
 * Module Name
 *
 *      money-stub.ts
 *
 * Reference
 *
 *      docs/architecture/logbook/money-card.md section 3
 *
 * Abstract
 *
 *      A stand-in for GET vessels/{vesselId}/money, shared by the e2e specs
 *      that draw the Money card. The figures move with the period and the
 *      group so a spec can see a change. Not a spec.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import type { MoneyAnswer } from '@site/components/money/money-types';

export const MONEY_PATH = '/api/vessels/nasha/money';

type Rows = MoneyAnswer['rows'];

const SCALE: Record<string, number> = {
  'last-12-months': 1,
  'this-year': 0.5,
  all: 2,
};

const ROWS: Record<string, Rows> = {
  total: [{ key: 'total', label: 'Total', spent: 1000, count: 4 }],
  year: [
    { key: 'year:2025', label: '2025', spent: 400, count: 2 },
    { key: 'year:2026', label: '2026', spent: 600, count: 2 },
  ],
  month: [
    { key: 'month:2026-01', label: 'Jan 2026', spent: 250, count: 1 },
    { key: 'month:2026-02', label: 'Feb 2026', spent: 750, count: 3 },
  ],
  category: [
    { key: 'category:Engines', label: 'Engines', spent: 700, count: 3 },
    { key: 'category:Rigging', label: 'Rigging', spent: 300, count: 1 },
  ],
  series: [
    { key: 'series:oil', label: 'Port engine oil', spent: 800, count: 3 },
    { key: 'series:none', label: 'Not in a series', spent: 200, count: 1 },
  ],
  kind: [
    { key: 'kind:Tool', label: 'Tools', spent: 250, count: 1 },
    { key: 'kind:Equipment', label: 'Equipment', spent: 750, count: 2 },
  ],
};

export function moneyAnswerFor(query: URLSearchParams): MoneyAnswer {
  const period = query.get('period') ?? 'last-12-months';
  const group = query.get('group') ?? 'total';
  const scale = period.startsWith('year:') ? 0.25 : (SCALE[period] ?? 1);
  const rows = (ROWS[group] ?? ROWS.total ?? []).map((row) => ({
    ...row,
    spent: Number(row.spent) * scale,
  }));
  return {
    area: (query.get('area') ?? 'Projects') as MoneyAnswer['area'],
    period,
    group: (group.charAt(0).toUpperCase() +
      group.slice(1)) as MoneyAnswer['group'],
    years: [2025, 2026],
    spent: rows.reduce((sum, row) => sum + row.spent, 0),
    rows,
  };
}
