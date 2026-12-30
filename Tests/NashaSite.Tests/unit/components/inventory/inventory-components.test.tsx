/*
 * Module Name
 *
 *      inventory-components.test.tsx
 *
 * Reference
 *
 *      docs/architecture/inventory/inventory.md section 7
 *
 * Abstract
 *
 *      Tests: the To buy panel and the Add and Edit dialog as drawn, and the
 *      API client's requests.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import { renderToStaticMarkup } from 'react-dom/server';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { inventoryApi } from '@site/components/inventory/inventory-api';
import type { InventoryApi } from '@site/components/inventory/inventory-api';
import {
  SpareDetailsDialog,
  SpareFormDialog,
} from '@site/components/inventory/SpareForm';
import { ToBuyPanel } from '@site/components/inventory/ToBuyPanel';
import { FLAGGED, IMPELLER } from './inventory-fixtures';

const api = {} as InventoryApi;

describe('ToBuyPanel', () => {
  const draw = (items: (typeof IMPELLER)[], canEdit = true) =>
    renderToStaticMarkup(
      <ToBuyPanel
        api={api}
        items={items}
        canEdit={canEdit}
        onBought={() => Promise.resolve(null)}
        onFlagged={() => Promise.resolve(null)}
        onAddNew={() => undefined}
      />,
    );

  it('shows how many are short and a Bought button per item', () => {
    const html = draw([IMPELLER, FLAGGED]);
    expect(html).toContain('1 short (1 of 2)');
    expect(html).toContain('Flagged by hand');
    expect(html).toContain('aria-label="Bought Impeller"');
    expect(html).toContain('Add by hand');
  });

  it('lists what to buy with no buttons for a reader', () => {
    const html = draw([IMPELLER, FLAGGED], false);
    expect(html).toContain('1 short (1 of 2)');
    expect(html).not.toContain('Bought');
    expect(html).not.toContain('Add by hand');
  });

  it('says so when there is nothing to buy', () => {
    expect(draw([])).toContain('Nothing to buy.');
  });
});

describe('SpareFormDialog', () => {
  const draw = (spare: typeof IMPELLER | null) =>
    renderToStaticMarkup(
      <SpareFormDialog
        api={api}
        categories={['Engines', 'Rigging']}
        locations={['Lazarette']}
        timeZone="UTC"
        spare={spare}
        onSaved={() => undefined}
        onDeleted={() => undefined}
        onClose={() => undefined}
      />,
    );

  it('adds with On hand, and keeps the rest under More details', () => {
    const html = draw(null);
    expect(html).toContain('Add item');
    expect(html).toContain('On hand');
    expect(html).toContain('aria-expanded="false"');
    expect(html).toContain('Part number');
    expect(html).toContain('Critical spare');
    expect(html).not.toContain('Recent changes');
    expect(html).not.toContain('>Delete<');
  });

  it('edits without On hand, with the history and Delete', () => {
    const html = draw(IMPELLER);
    expect(html).toContain('Edit item');
    expect(html).not.toContain('id="sp-onHand"');
    expect(html).toContain('Recent changes');
    expect(html).toContain('-1 by Navin');
    expect(html).toContain('>Delete<');
  });
});

describe('SpareDetailsDialog', () => {
  it('shows the details and the history without any form', () => {
    const html = renderToStaticMarkup(
      <SpareDetailsDialog
        spare={IMPELLER}
        timeZone="UTC"
        onClose={() => undefined}
      />,
    );
    expect(html).toContain('Recent changes');
    expect(html).toContain('-1 by Navin');
    expect(html).not.toContain('<form');
    expect(html).not.toContain('>Delete<');
  });
});

describe('inventoryApi', () => {
  afterEach(() => {
    vi.unstubAllGlobals();
  });

  it('asks with the view and the trimmed search, and posts an amount', async () => {
    const fetchMock = vi.fn(() =>
      Promise.resolve(new Response('{}', { status: 200 })),
    );
    vi.stubGlobal('fetch', fetchMock);
    const client = inventoryApi();
    await client.list('LowStock', ' filter ');
    await client.use('s-imp', { delta: -1 });
    const calls = fetchMock.mock.calls as unknown as [string, RequestInit][];
    expect(calls[0]?.[0]).toBe(
      '/api/vessels/nasha/inventory?view=LowStock&q=filter',
    );
    expect(calls[1]?.[0]).toBe('/api/vessels/nasha/inventory/s-imp/use');
    expect(calls[1]?.[1].method).toBe('POST');
    expect(calls[1]?.[1].body).toBe('{"delta":-1}');
  });

  it('turns a 404 into a notFound failure', async () => {
    vi.stubGlobal(
      'fetch',
      vi.fn(() => Promise.resolve(new Response('', { status: 404 }))),
    );
    const result = await inventoryApi().remove('gone');
    expect(result).toMatchObject({ ok: false, kind: 'notFound' });
  });
});
