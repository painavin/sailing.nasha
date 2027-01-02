/*
 * Module Name
 *
 *      InventoryPage.tsx
 *
 * Reference
 *
 *      docs/architecture/inventory/inventory.md section 7
 *      docs/architecture/inventory/inventory.md section 4
 *
 * Abstract
 *
 *      The Inventory tab of the logbook: the four cards, the search and the
 *      All / Spares / Tools switch, the sortable list with a minus and a plus
 *      on every row, and the To buy panel. Crew use the stock; Editors and the
 *      Owner add and edit items, and see what the tools cost.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import { useEffect, useState } from 'react';
import { FailureNote } from '../logbook/project/Dialogs';
import { Icon } from '../logbook/project/Icons';
import { SlowNotice } from '../logbook/project/SlowNotice';
import type { FailureView } from '../logbook/data/forms';
import { JOBS_HREF } from '../logbook/data/kind';
import type { Settings } from '../logbook/data/logbook-api';
import {
  logbookApi,
  readFailure,
  signInWorked,
  writeFailure,
} from '../logbook/data/session';
import { formatMoney } from '../logbook/data/model';
import { formatFullDay } from '../logbook/data/time';
import { inventoryApi, type InventoryApi } from './inventory-api';
import {
  KIND_LABELS,
  VIEW_LABELS,
  replaceSpare,
  sortSpares,
  type Sort,
  type SortKey,
} from './inventory-rules';
import type {
  InventoryAnswer,
  InventoryView,
  KindFilter,
  Spare,
  UseSpareBody,
} from './inventory-types';
import { SpareDetailsDialog, SpareFormDialog } from './SpareForm';
import { ToBuyPanel } from './ToBuyPanel';

const VIEWS: readonly InventoryView[] = [
  'All',
  'LowStock',
  'ToBuy',
  'RecentlyUsed',
];
const COUNT_KEY: Record<InventoryView, keyof InventoryAnswer['counts']> = {
  All: 'all',
  LowStock: 'lowStock',
  ToBuy: 'toBuy',
  RecentlyUsed: 'recentlyUsed',
};
const KINDS: readonly KindFilter[] = ['All', 'Spare', 'Tool'];
const SEARCH_DELAY_MS = 300;

type Dialog =
  | null
  | { kind: 'add'; toBuy: boolean }
  | { kind: 'edit'; spare: Spare }
  | { kind: 'view'; spare: Spare };

interface Props {
  api?: InventoryApi;
  // Settings the page was given (tests); otherwise fetched with the list.
  settings?: Settings;
}

export default function InventoryPage({
  api: injected,
  settings: given,
}: Props) {
  const [api] = useState<InventoryApi>(() => injected ?? inventoryApi());
  const [settings, setSettings] = useState<Settings | null>(given ?? null);
  const [view, setView] = useState<InventoryView>('All');
  const [kind, setKind] = useState<KindFilter>('All');
  const [query, setQuery] = useState('');
  const [q, setQ] = useState('');
  const [sort, setSort] = useState<Sort>({ key: 'name', descending: false });
  const [data, setData] = useState<InventoryAnswer | null>(null);
  const [failure, setFailure] = useState<FailureView | null>(null);
  const [dialog, setDialog] = useState<Dialog>(null);
  const [said, setSaid] = useState('');

  useEffect(() => {
    const timer = setTimeout(() => {
      setQ(query);
    }, SEARCH_DELAY_MS);
    return () => {
      clearTimeout(timer);
    };
  }, [query]);

  useEffect(() => {
    if (given !== undefined) {
      return;
    }
    let current = true;
    void logbookApi()
      .settings()
      .then(async (result) => {
        if (!current) {
          return;
        }
        if (result.ok) {
          setSettings(result.data);
        } else {
          setFailure(await readFailure(result));
        }
      });
    return () => {
      current = false;
    };
  }, [given]);

  // Asking again after a change keeps the cards and the panel true.
  const [refresh, setRefresh] = useState(0);
  const reload = () => {
    setRefresh((count) => count + 1);
  };

  useEffect(() => {
    const live = { on: true };
    const stillHere = () => live.on;
    void api.list(view, q, kind).then(async (result) => {
      if (!live.on) {
        return;
      }
      if (result.ok) {
        signInWorked();
        setData(result.data);
        setFailure(null);
      } else {
        const shown = await readFailure(result);
        if (stillHere()) {
          setFailure(shown);
        }
      }
    });
    return () => {
      live.on = false;
    };
  }, [api, view, q, kind, refresh]);

  const canEdit = settings?.canEdit === true;

  // Changes the count by an amount, so two phones pressing minus both count.
  const use = async (
    spare: Spare,
    body: UseSpareBody,
  ): Promise<FailureView | null> => {
    const result = await api.use(spare.id, body);
    if (!result.ok) {
      const refused = writeFailure(result, [
        { name: 'delta', pattern: /\bon hand\b|\bdelta\b/i },
      ]);
      setFailure(refused);
      return refused;
    }
    const next = result.data;
    setData((current) =>
      current === null
        ? current
        : {
            ...current,
            items: replaceSpare(current.items, next),
            toBuy: replaceSpare(current.toBuy, next),
          },
    );
    setSaid(`${next.name}: ${String(next.onHand)} on hand`);
    setFailure(null);
    reload();
    return null;
  };

  const onSort = (key: SortKey) => {
    setSort((current) => ({
      key,
      descending: current.key === key && !current.descending,
    }));
  };

  const saved = () => {
    setDialog(null);
    reload();
  };

  const rows = data === null ? [] : sortSpares(data.items, sort, view);
  const timeZone = settings?.boatTimeZone ?? 'UTC';
  const shownView = VIEW_LABELS[view];

  return (
    <div className="lb-root lb-wrap">
      <SlowNotice />
      <div className="lb-head">
        <div>
          <h1 className="sr-only">Logbook</h1>
          <fieldset className="lb-seg lb-big lb-seg-tabs">
            <legend>Logbook</legend>
            <a href="/logbook/">Projects</a>
            <a href={JOBS_HREF}>Maintenance</a>
            <a href="/logbook/inventory/" aria-current="page">
              Inventory
            </a>
          </fieldset>
        </div>
        <div className="lb-head-right">
          <p className="lb-date">
            {data === null
              ? '\u00a0'
              : `${formatFullDay(new Date().toISOString(), timeZone)} · ${String(data.counts.all)} items`}
          </p>
          <fieldset className="lb-seg lb-big inv-kinds">
            <legend className="sr-only">Show</legend>
            {KINDS.map((id) => (
              <label key={id}>
                <input
                  type="radio"
                  name="inv-kind"
                  value={id}
                  checked={kind === id}
                  onChange={() => {
                    setKind(id);
                  }}
                />
                {KIND_LABELS[id]}
              </label>
            ))}
          </fieldset>
        </div>
      </div>
      <FailureNote failure={failure} onReload={reload} />
      <p role="status" className="sr-only">
        {said}
      </p>
      {data === null ? (
        <p role="status" className="inv-empty">
          {failure === null ? 'Loading the inventory…' : ''}
        </p>
      ) : (
        <>
          <section aria-labelledby="inv-glance-h">
            <h2 id="inv-glance-h" className="sr-only">
              At a glance
            </h2>
            <div className="lb-tiles inv-tiles">
              {VIEWS.map((id) => (
                <button
                  key={id}
                  type="button"
                  className={
                    id === 'LowStock' && data.counts.lowStock > 0
                      ? 'lb-tile lb-alert'
                      : 'lb-tile'
                  }
                  aria-pressed={view === id}
                  onClick={() => {
                    setView(id);
                  }}
                >
                  <span className="lb-n">{data.counts[COUNT_KEY[id]]}</span>
                  <span className="lb-l">{VIEW_LABELS[id]}</span>
                </button>
              ))}
            </div>
          </section>
          {data.toolsSpent !== undefined && data.toolsSpent !== null && (
            <section
              className="lb-panel lb-money inv-money"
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
                <span className="lb-row">
                  <span>
                    <span className="lb-n lb-num">
                      {formatMoney(data.toolsSpent, 'USD', 2)}
                    </span>{' '}
                    <span className="lb-s">Tools spent</span>
                  </span>
                </span>
              </div>
            </section>
          )}
          <div className="inv-split">
            <section className="lb-panel lb-list" aria-labelledby="inv-list-h">
              <div className="lb-panel-head">
                <h2 id="inv-list-h">{shownView}</h2>
                <span className="lb-count">{rows.length} shown</span>
                <div className="lb-search">
                  <input
                    type="search"
                    aria-label="Search inventory"
                    placeholder="Name, part number, fits or location"
                    value={query}
                    onChange={(event) => {
                      setQuery(event.target.value);
                    }}
                  />
                </div>
                {canEdit && (
                  <button
                    type="button"
                    className="lb-btn lb-primary"
                    onClick={() => {
                      setDialog({ kind: 'add', toBuy: false });
                    }}
                  >
                    Add item
                  </button>
                )}
              </div>
              {rows.length === 0 ? (
                <p className="inv-empty">
                  {q.trim() === ''
                    ? 'Nothing here.'
                    : `Nothing matches “${q.trim()}”.`}
                </p>
              ) : (
                <SpareTable
                  rows={rows}
                  label={shownView}
                  sort={sort}
                  canEdit={canEdit}
                  timeZone={timeZone}
                  onSort={onSort}
                  onUse={(spare, delta) => void use(spare, { delta })}
                  onEdit={(spare) => {
                    setDialog({ kind: canEdit ? 'edit' : 'view', spare });
                  }}
                />
              )}
            </section>
            <ToBuyPanel
              api={api}
              items={data.toBuy}
              canEdit={canEdit}
              onBought={(spare, quantity) =>
                use(spare, { delta: quantity, toBuy: false })
              }
              onFlagged={(spare) => use(spare, { toBuy: true })}
              onAddNew={() => {
                setDialog({ kind: 'add', toBuy: true });
              }}
            />
          </div>
        </>
      )}
      {dialog?.kind === 'view' && (
        <SpareDetailsDialog
          api={api}
          spare={dialog.spare}
          timeZone={timeZone}
          onClose={() => {
            setDialog(null);
          }}
        />
      )}
      {dialog !== null && dialog.kind !== 'view' && settings !== null && (
        <SpareFormDialog
          key={dialog.kind === 'edit' ? dialog.spare.id : 'add'}
          api={api}
          settings={settings}
          categories={settings.categories}
          locations={data?.locations ?? []}
          timeZone={timeZone}
          spare={dialog.kind === 'edit' ? dialog.spare : null}
          toBuy={dialog.kind === 'add' && dialog.toBuy}
          onSaved={saved}
          onDeleted={saved}
          onFilesChanged={reload}
          onClose={() => {
            setDialog(null);
          }}
        />
      )}
    </div>
  );
}

interface TableProps {
  rows: readonly Spare[];
  label: string;
  sort: Sort;
  canEdit: boolean;
  timeZone: string;
  onSort: (key: SortKey) => void;
  onUse: (spare: Spare, delta: number) => void;
  onEdit: (spare: Spare) => void;
}

const COLUMNS: readonly { key: SortKey; label: string; cell: string }[] = [
  { key: 'name', label: 'Item', cell: 'inv-c-name' },
  { key: 'location', label: 'Location', cell: 'inv-c-where' },
  { key: 'onHand', label: 'On hand', cell: 'inv-c-stock' },
  { key: 'minimum', label: 'Minimum', cell: 'inv-c-min' },
  { key: 'fits', label: 'Fits', cell: 'inv-c-fits' },
  { key: 'updatedAt', label: 'Updated', cell: 'inv-c-when' },
];

function SpareTable({
  rows,
  label,
  sort,
  canEdit,
  timeZone,
  onSort,
  onUse,
  onEdit,
}: TableProps) {
  return (
    <table className="lb-table inv-table" aria-label={label}>
      <thead>
        <tr>
          {COLUMNS.map((column) => (
            <th
              key={column.key}
              scope="col"
              className={column.cell}
              {...(sort.key === column.key
                ? {
                    'aria-sort': sort.descending
                      ? ('descending' as const)
                      : ('ascending' as const),
                  }
                : {})}
            >
              <button
                type="button"
                onClick={() => {
                  onSort(column.key);
                }}
              >
                {column.label}
              </button>
            </th>
          ))}
          <th scope="col" className="inv-c-edit">
            <span className="sr-only">{canEdit ? 'Edit' : 'Details'}</span>
          </th>
        </tr>
      </thead>
      <tbody>
        {rows.map((spare) => (
          <tr key={spare.id}>
            <td className="inv-c-name">
              <strong>{spare.name}</strong>
              {spare.kind === 'Tool' && (
                <span className="inv-kind-tag">Tool</span>
              )}
              {spare.critical && (
                <span className="inv-critical" title="Critical spare">
                  <span aria-hidden="true">★ </span>Critical
                </span>
              )}
              {spare.partNumber !== undefined && spare.partNumber !== null && (
                <span className="lb-help inv-part">{spare.partNumber}</span>
              )}
            </td>
            <td className="inv-c-where" data-label="Location">
              {spare.location ?? ''}
            </td>
            <td className="inv-c-stock">
              {canEdit ? (
                <span className="inv-stepper">
                  <button
                    type="button"
                    className="lb-btn inv-step"
                    aria-label={`Take one ${spare.name}`}
                    disabled={spare.onHand <= 0}
                    onClick={() => {
                      onUse(spare, -1);
                    }}
                  >
                    <span aria-hidden="true">−</span>
                  </button>
                  <span className="inv-n">{spare.onHand}</span>
                  <button
                    type="button"
                    className="lb-btn inv-step"
                    aria-label={`Add one ${spare.name}`}
                    onClick={() => {
                      onUse(spare, 1);
                    }}
                  >
                    <span aria-hidden="true">+</span>
                  </button>
                </span>
              ) : (
                <span className="inv-n">{spare.onHand}</span>
              )}
              {spare.low && <span className="inv-low">Low</span>}
            </td>
            <td className="inv-c-min" data-label="Minimum">
              {spare.kind === 'Tool' ? '-' : spare.minimum}
            </td>
            <td className="inv-c-fits" data-label="Fits">
              {spare.kind === 'Tool' ? '-' : (spare.fits ?? '')}
            </td>
            <td className="inv-c-when">
              {formatFullDay(spare.updatedAt, timeZone)}
            </td>
            <td className="inv-c-edit">
              <button
                type="button"
                className="lb-btn lb-small"
                aria-label={`${canEdit ? 'Edit' : 'Details of'} ${spare.name}`}
                onClick={() => {
                  onEdit(spare);
                }}
              >
                {canEdit ? 'Edit' : 'Details'}
              </button>
            </td>
          </tr>
        ))}
      </tbody>
    </table>
  );
}
