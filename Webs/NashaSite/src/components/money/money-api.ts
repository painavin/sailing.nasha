/*
 * Module Name
 *
 *      money-api.ts
 *
 * Reference
 *
 *      docs/architecture/logbook/money-card.md section 3
 *
 * Abstract
 *
 *      The one Money read: GET vessels/{vesselId}/money. Answers with the
 *      logbook's ApiResult, as the inventory calls do.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import { NASHA_VESSEL } from '../../api/client';
import { settle, type ApiResult } from '../logbook/data/logbook-api';
import type { MoneyAnswer, MoneyArea, MoneyGroup } from './money-types';

export interface MoneyApi {
  read: (
    area: MoneyArea,
    period: string,
    group: MoneyGroup,
  ) => Promise<ApiResult<MoneyAnswer>>;
}

export function moneyApi(): MoneyApi {
  return {
    read: (area, period, group) =>
      settle<MoneyAnswer>(async () => {
        const query = new URLSearchParams({
          area,
          period,
          group: group.toLowerCase(),
        });
        const response = await fetch(
          `/api/vessels/${NASHA_VESSEL}/money?${query.toString()}`,
          {
            credentials: 'same-origin',
            headers: { Accept: 'application/json' },
          },
        );
        const text = await response.text();
        let parsed: unknown = null;
        if (text !== '') {
          try {
            parsed = JSON.parse(text);
          } catch {
            parsed = text;
          }
        }
        return response.ok
          ? { data: parsed as MoneyAnswer, response }
          : { error: parsed, response };
      }),
  };
}
