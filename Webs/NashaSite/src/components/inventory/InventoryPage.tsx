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
 *      All / Spares / Tools / Equipment switch, the sortable list with a
 *      minus and a plus on every row, and the To buy panel. Crew use the stock; Editors and the
 *      Owner add and edit items, and see what the tools cost.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import { useCallback, useEffect, useRef, useState } from 'react';
import { FailureNote } from '../logbook/project/Dialogs';
import { Icon } from '../logbook/project/Icons';
import { MoreControl, type MoreStatus } from '../logbook/project/MoreControl';
import { ScrollBox } from '../logbook/project/ScrollBox';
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
import type { ApiResult } from '../logbook/data/logbook-api';
import { inventoryApi, type InventoryApi } from './inventory-api';
import {
  KIND_LABELS,
  VIEW_LABELS,
  isOwned,
  mergeSpares,
  needsEveryRow,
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
const hasAmount = (amount: number | null | undefined): amount is number =>
  amount !== undefined && amount !== null;

const KINDS: readonly KindFilter[] = ['All', 'Spare', 'Tool', 'Equipment'];
const SEARCH_DELAY_MS = 300;
const NO_MORE: MoreStatus = { loading: false, failure: null };

// The first part, or after a change as many rows as were on screen, so the
// reader keeps their place; the server cuts a part to its own most.
async function fetchRows(
  api: InventoryApi,
  list: { view: InventoryView; q: string; kind: KindFilter },
  target: number,
): Promise<ApiResult<InventoryAnswer>> {
  let result = await api.list(
    list.view,
    list.q,
    list.kind,
    target > 0 ? { limit: target } : {},
  );
  while (
    result.ok &&
    result.data.nextCursor !== null &&
    result.data.nextCursor !== undefined &&
    result.data.items.length < target
  ) {
    const next = await api.list(list.view, list.q, list.kind, {
      cursor: result.data.nextCursor,
      limit: target - result.data.items.length,
    });
    result = next.ok
      ? {
          ok: true,
          data: {
            ...next.data,
            items: mergeSpares(result.data.items, next.data.items),
          },
        }
      : next;
  }
  return result;
}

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

  const [more, setMore] = useState<MoreStatus>(NO_MORE);
  // Rows on screen and the list they belong to, so a refresh reloads as many
  // and a new card, kind or search starts from the first part.
  const loaded = useRef(0);
  const listKey = useRef('');
  const generation = useRef(0);
  const loadingMore = useRef(false);
  const scroller = useRef<HTMLDivElement>(null);
  const focusAfter = useRef<string | null>(null);

  useEffect(() => {
    const live = { on: true };
    const key = `${view}|${kind}|${q}`;
    const target = listKey.current === key ? loaded.current : 0;
    listKey.current = key;
    generation.current += 1;
    loadingMore.current = false;
    const stillHere = () => live.on;
    void fetchRows(api, { view, q, kind }, target).then(async (result) => {
      if (!live.on) {
        return;
      }
      if (result.ok) {
        signInWorked();
        loaded.current = result.data.items.length;
        setMore(NO_MORE);
        setData(result.data);
        setFailure(null);
      } else {
        const shown = await readFailure(result);
        if (stillHere()) {
          setMore(NO_MORE);
          setFailure(shown);
        }
      }
    });
    return () => {
      live.on = false;
    };
  }, [api, view, q, kind, refresh]);

  // The next part. Only the latest list's answer counts.
  const loadMore = useCallback(
    (via: 'button' | 'scroll') => {
      const cursor = data?.nextCursor ?? null;
      if (cursor === null || loadingMore.current) {
        return;
      }
      loadingMore.current = true;
      setMore({ loading: true, failure: null });
      const started = generation.current;
      void api.list(view, q, kind, { cursor }).then(async (result) => {
        if (started !== generation.current) {
          return;
        }
        loadingMore.current = false;
        if (!result.ok) {
          setMore({ loading: false, failure: await readFailure(result) });
          return;
        }
        if (via === 'button') {
          focusAfter.current = result.data.items[0]?.id ?? null;
        }
        setData((current) => {
          const rows = mergeSpares(current?.items ?? [], result.data.items);
          loaded.current = rows.length;
          return { ...result.data, items: rows };
        });
        setSaid(
          `${String(result.data.items.length)} more loaded. ` +
            `${String(loaded.current)} of ${String(result.data.total)} shown.`,
        );
        setMore(NO_MORE);
      });
    },
    [api, data, view, q, kind],
  );

  // Focus the first new row after the button, never after the scroll.
  useEffect(() => {
    const id = focusAfter.current;
    if (id !== null) {
      focusAfter.current = null;
      document
        .querySelector<HTMLElement>(`tr[data-spare-id="${id}"] button`)
        ?.focus();
    }
  }, [data]);

  // A column order the server doesn't give needs every row: load the rest.
  const everyRow = needsEveryRow(sort, view);
  useEffect(() => {
    if (everyRow && more.failure === null && !more.loading) {
      loadMore('scroll');
    }
  }, [everyRow, more, loadMore]);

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
          <div className="inv-split">
            <section className="lb-panel lb-list" aria-labelledby="inv-list-h">
              <div className="lb-panel-head">
                <h2 id="inv-list-h">{shownView}</h2>
                <span className="lb-count">{data.total} shown</span>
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
                <ScrollBox boxRef={scroller} label={shownView}>
                  <SpareTable
                    rows={rows}
                    label={shownView}
                    sort={sort}
                    canEdit={canEdit}
                    timeZone={timeZone}
                    onSort={onSort}
                    onUse={(spare, delta) => void use(spare, { delta })}
                    onOpen={(spare) => {
                      setDialog({ kind: 'view', spare });
                    }}
                  />
                  {data.nextCursor != null && (
                    <MoreControl
                      loaded={rows.length}
                      text={`${String(rows.length)} of ${String(data.total)} shown`}
                      label={shownView}
                      noun="items"
                      status={more}
                      auto
                      root={scroller}
                      onMore={loadMore}
                    />
                  )}
                </ScrollBox>
              )}
            </section>
            <div className="inv-side">
              {(hasAmount(data.toolsSpent) ||
                hasAmount(data.equipmentSpent)) && (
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
                    {hasAmount(data.toolsSpent) && (
                      <span className="lb-row">
                        <span>
                          <span className="lb-n lb-num">
                            {formatMoney(data.toolsSpent, 'USD', 2)}
                          </span>{' '}
                          <span className="lb-s">Tools spent</span>
                        </span>
                      </span>
                    )}
                    {hasAmount(data.equipmentSpent) && (
                      <span className="lb-row">
                        <span>
                          <span className="lb-n lb-num">
                            {formatMoney(data.equipmentSpent, 'USD', 2)}
                          </span>{' '}
                          <span className="lb-s">Equipment</span>
                        </span>
                      </span>
                    )}
                  </div>
                </section>
              )}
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
          </div>
        </>
      )}
      {dialog?.kind === 'view' && (
        <SpareDetailsDialog
          api={api}
          spare={dialog.spare}
          timeZone={timeZone}
          onEdit={
            canEdit
              ? () => {
                  setDialog({ kind: 'edit', spare: dialog.spare });
                }
              : undefined
          }
          onChanged={
            canEdit
              ? (spare) => {
                  setDialog({ kind: 'view', spare });
                  reload();
                }
              : undefined
          }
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
  onOpen: (spare: Spare) => void;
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
  onOpen,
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
        </tr>
      </thead>
      <tbody>
        {rows.map((spare) => (
          <tr key={spare.id} data-spare-id={spare.id}>
            <td className="inv-c-name">
              <button
                type="button"
                className="inv-name-btn"
                aria-haspopup="dialog"
                onClick={() => {
                  onOpen(spare);
                }}
              >
                {spare.name}
              </button>
              {spare.kind !== undefined && spare.kind !== 'Spare' && (
                <span className="inv-kind-tag">{spare.kind}</span>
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
              {isOwned(spare) ? '-' : spare.minimum}
            </td>
            <td className="inv-c-fits" data-label="Fits">
              {isOwned(spare) ? '-' : (spare.fits ?? '')}
            </td>
            <td className="inv-c-when">
              {formatFullDay(spare.updatedAt, timeZone)}
            </td>
          </tr>
        ))}
      </tbody>
    </table>
  );
}
