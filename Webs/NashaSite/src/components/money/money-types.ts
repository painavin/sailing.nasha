/*
 * Module Name
 *
 *      money-types.ts
 *
 * Reference
 *
 *      docs/architecture/logbook/money-card.md section 3
 *
 * Abstract
 *
 *      The Money card's answer (the generated MoneyResponse), and the
 *      period and group choices the card offers.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import type { components } from '../../api/schema';

type Schemas = components['schemas'];

export type MoneyArea = Schemas['MoneyArea'];
export type MoneyGroup = Schemas['MoneyGroup'];
export type MoneyRow = Schemas['MoneyRowResponse'];
// period: last-12-months, this-year, year:2026 or all.
export type MoneyAnswer = Schemas['MoneyResponse'];

export const DEFAULT_PERIOD = 'last-12-months';

// The groups a tab offers: Series only on Maintenance, Kind only on Inventory.
export function groupsFor(area: MoneyArea): MoneyGroup[] {
  const common: MoneyGroup[] = ['Total', 'Year', 'Month', 'Category'];
  if (area === 'Maintenance') {
    return [...common, 'Series'];
  }
  return area === 'Inventory' ? [...common, 'Kind'] : common;
}
