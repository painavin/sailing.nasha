/*
 * Module Name
 *
 *      MoneyCard.tsx
 *
 * Reference
 *
 *      docs/architecture/logbook/money-card.md section 3
 *      docs/architecture/site/site-design.md
 *
 * Abstract
 *
 *      The one Money card of Projects, Maintenance and Inventory: a period
 *      and a group control, the total and the rows. The server adds up; the
 *      card only draws, and only for Money readers.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import { useEffect, useId, useState } from 'react';
import { toNumber } from '../logbook/data/logbook-api';
import { readFailure } from '../logbook/data/session';
import type { FailureView } from '../logbook/data/forms';
import { formatMoney } from '../logbook/data/model';
import { FailureNote } from '../logbook/project/Dialogs';
import { Icon } from '../logbook/project/Icons';
import { Bar } from '../logbook/project/Parts';
import { moneyApi, type MoneyApi } from './money-api';
import {
  DEFAULT_PERIOD,
  groupsFor,
  type MoneyAnswer,
  type MoneyArea,
  type MoneyGroup,
} from './money-types';

interface Props {
  area: MoneyArea;
  // settings.canSeeMoney: anyone else gets no card and no request.
  canSeeMoney: boolean;
  api?: MoneyApi;
  // Bump to ask again after a change that moves money.
  refresh?: number;
}

const GROUP_LABELS: Record<MoneyGroup, string> = {
  Total: 'Total',
  Year: 'Year',
  Month: 'Month',
  Category: 'Category',
  Series: 'Series',
  Kind: 'Kind',
};

export type Phase =
  | { state: 'loading' }
  | { state: 'failed'; failure: FailureView }
  | { state: 'ready'; answer: MoneyAnswer };

const dollars = (amount: number | string) => formatMoney(toNumber(amount), 2);

export interface Got {
  ask: string;
  phase: Phase;
}

// What to draw for the question asked now: the kept answer if it answers this
// question (also while a refresh is in flight), else Loading.
export function phaseFor(got: Got | null, ask: string): Phase {
  return got?.ask === ask ? got.phase : { state: 'loading' };
}

export function summary(answer: MoneyAnswer): string {
  const count = answer.rows.reduce((sum, row) => sum + toNumber(row.count), 0);
  return `${dollars(answer.spent)} spent in ${String(count)} ${count === 1 ? 'item' : 'items'}`;
}

export function MoneyCard({ area, canSeeMoney, api, refresh = 0 }: Props) {
  if (!canSeeMoney) {
    return null;
  }
  return <Card area={area} api={api} refresh={refresh} />;
}

function Card({
  area,
  api: injected,
  refresh,
}: {
  area: MoneyArea;
  api: MoneyApi | undefined;
  refresh: number;
}) {
  const [api] = useState<MoneyApi>(() => injected ?? moneyApi());
  const [period, setPeriod] = useState(DEFAULT_PERIOD);
  const [group, setGroup] = useState<MoneyGroup>('Total');
  const [years, setYears] = useState<number[]>([]);
  // The answer is kept with the question it answers: a refresh of the same
  // question keeps the figures on screen, a new question shows Loading.
  const [got, setGot] = useState<Got | null>(null);
  const [attempt, setAttempt] = useState(0);
  const periodId = useId();
  const groupId = useId();
  const ask = `${area}|${period}|${group}`;

  useEffect(() => {
    let current = true;
    void api.read(area, period, group).then(async (result) => {
      if (result.ok) {
        if (current) {
          setYears(result.data.years.map(Number));
          setGot({ ask, phase: { state: 'ready', answer: result.data } });
        }
        return;
      }
      const failure = await readFailure(result);
      if (current) {
        setGot({ ask, phase: { state: 'failed', failure } });
      }
    });
    // A later question or refresh makes this answer stale.
    return () => {
      current = false;
    };
  }, [api, area, period, group, ask, refresh, attempt]);

  const phase = phaseFor(got, ask);
  const announce =
    phase.state === 'loading'
      ? 'Loading…'
      : phase.state === 'ready'
        ? summary(phase.answer)
        : '';

  // A chosen year that is not in the list any more stays selectable.
  const yearList =
    period.startsWith('year:') && !years.includes(Number(period.slice(5)))
      ? [...years, Number(period.slice(5))].sort((a, b) => a - b)
      : years;

  return (
    <section
      className="lb-panel lb-money lb-money-card"
      role="group"
      aria-label="Money"
      data-money="true"
    >
      <div className="lb-panel-head">
        <h2>
          <Icon name="lock" /> Money
        </h2>
      </div>
      <div className="lb-money-body">
        <div className="lb-money-controls">
          <label htmlFor={periodId}>Period</label>
          <select
            id={periodId}
            value={period}
            onChange={(event) => {
              setPeriod(event.target.value);
            }}
          >
            <option value="last-12-months">Last 12 months</option>
            <option value="this-year">This year</option>
            {yearList.map((year) => (
              <option key={year} value={`year:${String(year)}`}>
                {String(year)}
              </option>
            ))}
            <option value="all">All time</option>
          </select>
          <label htmlFor={groupId}>Group by</label>
          <select
            id={groupId}
            value={group}
            onChange={(event) => {
              setGroup(event.target.value as MoneyGroup);
            }}
          >
            {groupsFor(area).map((option) => (
              <option key={option} value={option}>
                {GROUP_LABELS[option]}
              </option>
            ))}
          </select>
        </div>
        <p className="sr-only" role="status" aria-live="polite">
          {announce}
        </p>
        {phase.state === 'loading' && (
          <p className="lb-muted" aria-hidden="true">
            Loading…
          </p>
        )}
        {phase.state === 'failed' && (
          <FailureNote
            failure={phase.failure}
            onReload={() => {
              setGot(null);
              setAttempt((count) => count + 1);
            }}
          />
        )}
        {phase.state === 'ready' && <MoneyAnswerView answer={phase.answer} />}
      </div>
    </section>
  );
}

export function MoneyAnswerView({ answer }: { answer: MoneyAnswer }) {
  const spent = toNumber(answer.spent);
  const count = answer.rows.reduce((sum, row) => sum + Number(row.count), 0);
  const largest = Math.max(0, ...answer.rows.map((row) => toNumber(row.spent)));
  if (answer.rows.length === 0 && spent === 0) {
    return <p className="lb-muted">Nothing spent in this period.</p>;
  }
  return (
    <>
      <span className="lb-row lb-money-total">
        <span>
          <span className="lb-n lb-num">{dollars(spent)}</span>{' '}
          <span className="lb-s">
            spent · {String(count)} {count === 1 ? 'item' : 'items'}
          </span>
        </span>
      </span>
      {answer.group !== 'Total' && (
        <ul className="lb-money-rows">
          {answer.rows.map((row) => {
            const amount = toNumber(row.spent);
            return (
              <li key={row.key}>
                <span className="lb-row">
                  <span>{row.label}</span>
                  <span className="lb-num">{dollars(amount)}</span>
                  <span className="lb-s">
                    {String(row.count)} {row.count === 1 ? 'item' : 'items'}
                  </span>
                </span>
                <Bar percent={largest > 0 ? (amount / largest) * 100 : 0} />
              </li>
            );
          })}
        </ul>
      )}
    </>
  );
}
