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
import { createRef } from 'react';
import { renderToStaticMarkup } from 'react-dom/server';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { inventoryApi } from '@site/components/inventory/inventory-api';
import type { InventoryApi } from '@site/components/inventory/inventory-api';
import {
  SpareDetailsDialog,
  SpareFormDialog,
} from '@site/components/inventory/SpareForm';
import { MoreControl } from '@site/components/logbook/project/MoreControl';
import { ToBuyPanel } from '@site/components/inventory/ToBuyPanel';
import type { Settings } from '@site/components/logbook/data/logbook-api';
import { DRILL, FLAGGED, IMPELLER, VHF } from './inventory-fixtures';

const api = {} as InventoryApi;
const settings = (canSeeMoney: boolean) =>
  ({ canEdit: true, canSeeMoney, media: {} }) as unknown as Settings;

describe('MoreControl inside a scrolling box', () => {
  it('draws the count, the button and the marker with a root given', () => {
    const html = renderToStaticMarkup(
      <MoreControl
        loaded={50}
        text="50 of 64 shown"
        label="All items"
        noun="items"
        status={{ loading: false, failure: null }}
        auto
        root={createRef<HTMLDivElement>()}
        onMore={() => undefined}
      />,
    );
    expect(html).toContain('50 of 64 shown');
    expect(html).toContain('Load more');
    expect(html).toContain('lb-sentinel');
  });
});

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
  const draw = (spare: typeof IMPELLER | null, canSeeMoney = true) =>
    renderToStaticMarkup(
      <SpareFormDialog
        api={api}
        settings={settings(canSeeMoney)}
        onFilesChanged={() => undefined}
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

describe('SpareFormDialog for a Tool', () => {
  const draw = (canSeeMoney: boolean) =>
    renderToStaticMarkup(
      <SpareFormDialog
        api={api}
        settings={settings(canSeeMoney)}
        onFilesChanged={() => undefined}
        categories={['Engines']}
        locations={[]}
        timeZone="UTC"
        spare={DRILL}
        onSaved={() => undefined}
        onDeleted={() => undefined}
        onClose={() => undefined}
      />,
    );

  it('starts with the Spare or Tool choice, Tool chosen', () => {
    const html = draw(true);
    expect(html).toContain('<legend>Kind</legend>');
    expect(html).toMatch(/value="Tool"[^>]*checked|checked[^>]*value="Tool"/);
  });

  it('has no Minimum and no Critical spare, and a price for Money readers', () => {
    const html = draw(true);
    expect(html).not.toContain('id="sp-minimum"');
    expect(html).not.toContain('Critical spare');
    expect(html).toContain('Paid (USD)');
    expect(html).toContain('value="129.99"');
    expect(html).toContain('value="2026-11-03"');
  });

  it('never shows the price fields to someone who cannot see Money', () => {
    const html = draw(false);
    expect(html).not.toContain('Paid (USD)');
    expect(html).not.toContain('Purchase date');
    expect(html).not.toContain('129.99');
  });

  it('has the Files area with Attach', () => {
    const html = draw(true);
    expect(html).toContain('Files');
    expect(html).toContain('Attach');
    expect(html).toContain('drill-manual.pdf');
  });
});

describe('SpareDetailsDialog', () => {
  it('shows the details and the history without any form', () => {
    const html = renderToStaticMarkup(
      <SpareDetailsDialog
        api={api}
        spare={IMPELLER}
        timeZone="UTC"
        onClose={() => undefined}
      />,
    );
    expect(html).toContain('Recent changes');
    expect(html).toContain('-1 by Navin');
    expect(html).not.toContain('<form');
    expect(html).not.toContain('>Delete<');
    expect(html).toContain('Spare');
    expect(html).not.toContain('Paid');
  });

  it('draws Details, Files and Recent changes as cards, Money only with a price', () => {
    const draw = (item: typeof DRILL) =>
      renderToStaticMarkup(
        <SpareDetailsDialog
          api={api}
          spare={item}
          timeZone="UTC"
          onClose={() => undefined}
        />,
      );
    const owner = draw(DRILL);
    for (const heading of ['Details', 'Money', 'Files', 'Recent changes']) {
      expect(owner).toMatch(
        new RegExp(`<h3[^>]*>(?:<svg.*</svg> )?${heading}</h3>`),
      );
    }
    expect(owner).toContain('lb-panel');
    expect(owner).toContain('No changes yet.');
    const crewView = { ...DRILL };
    delete crewView.paid;
    delete crewView.purchasedAt;
    expect(draw(crewView)).not.toContain('sp-money-h');
  });

  it('has an Edit button only when it is given a way to edit', () => {
    const draw = (onEdit?: () => void) =>
      renderToStaticMarkup(
        <SpareDetailsDialog
          api={api}
          spare={IMPELLER}
          timeZone="UTC"
          onEdit={onEdit}
          onClose={() => undefined}
        />,
      );
    expect(draw(() => undefined)).toContain('Edit</button>');
    expect(draw()).not.toContain('Edit</button>');
  });

  it('shows a Tool with its price and date, no Minimum, and its files', () => {
    const html = renderToStaticMarkup(
      <SpareDetailsDialog
        api={api}
        spare={DRILL}
        timeZone="UTC"
        onClose={() => undefined}
      />,
    );
    expect(html).toContain('Tool');
    expect(html).toContain('$129.99');
    expect(html).toContain('Purchased');
    expect(html).not.toContain('<dt>Minimum</dt>');
    expect(html).toContain('drill-manual.pdf');
    expect(html).toContain('Drill support page');
    expect(html).not.toContain('>Attach<');
  });

  it('shows no price for a Tool when the server left it out', () => {
    const crewView = { ...DRILL };
    delete crewView.paid;
    delete crewView.purchasedAt;
    const html = renderToStaticMarkup(
      <SpareDetailsDialog
        api={api}
        spare={crewView}
        timeZone="UTC"
        onClose={() => undefined}
      />,
    );
    expect(html).not.toContain('Paid');
    expect(html).not.toContain('Purchased');
  });
});

describe('SpareFormDialog for Equipment', () => {
  const draw = (spare: typeof VHF | null) =>
    renderToStaticMarkup(
      <SpareFormDialog
        api={api}
        settings={settings(true)}
        onFilesChanged={() => undefined}
        categories={['Engines']}
        locations={[]}
        timeZone="UTC"
        spare={spare}
        onSaved={() => undefined}
        onDeleted={() => undefined}
        onClose={() => undefined}
      />,
    );

  it('offers the three kinds and hints at the notes for Equipment', () => {
    const html = draw(VHF);
    expect(html).toContain('value="Equipment"');
    expect(html).toMatch(
      /value="Equipment"[^>]*checked|checked[^>]*value="Equipment"/,
    );
    expect(html).toContain('serial number, install date, warranty');
    expect(html).not.toContain('id="sp-minimum"');
    expect(html).toContain('Paid (USD)');
  });

  it('gives no serial-number hint for a Tool', () => {
    expect(draw(DRILL)).not.toContain('serial number');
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

  it('sends the kind unless it is All', async () => {
    const fetchMock = vi.fn(() =>
      Promise.resolve(new Response('{}', { status: 200 })),
    );
    vi.stubGlobal('fetch', fetchMock);
    const client = inventoryApi();
    await client.list('All', '', 'Tool');
    await client.list('All', '', 'All');
    const calls = fetchMock.mock.calls as unknown as [string, RequestInit][];
    expect(calls[0]?.[0]).toBe(
      '/api/vessels/nasha/inventory?view=All&kind=Tool',
    );
    expect(calls[1]?.[0]).toBe('/api/vessels/nasha/inventory?view=All');
  });

  it('sends the cursor and the limit of a part', async () => {
    const fetchMock = vi.fn(() =>
      Promise.resolve(new Response('{}', { status: 200 })),
    );
    vi.stubGlobal('fetch', fetchMock);
    await inventoryApi().list('All', 'saw', 'All', {
      cursor: 'abc',
      limit: 20,
    });
    const calls = fetchMock.mock.calls as unknown as [string, RequestInit][];
    expect(calls[0]?.[0]).toBe(
      '/api/vessels/nasha/inventory?view=All&cursor=abc&limit=20&q=saw',
    );
  });

  it('calls the six file routes of an item', async () => {
    const fetchMock = vi.fn(() =>
      Promise.resolve(new Response('{}', { status: 200 })),
    );
    vi.stubGlobal('fetch', fetchMock);
    const client = inventoryApi();
    await client.requestUpload('s-drill', {
      kind: 'Document',
      fileName: 'a.pdf',
      contentType: 'application/pdf',
      sizeBytes: 5,
      isMoney: false,
      caption: null,
      capture: null,
    });
    await client.renewUpload('s-drill', 'a1');
    await client.completeUpload('s-drill', 'a1');
    await client.readLink('s-drill', 'a1');
    await client.updateAttachment('s-drill', 'a1', { caption: 'Blade' });
    await client.deleteAttachment('s-drill', 'a1');
    const calls = fetchMock.mock.calls as unknown as [string, RequestInit][];
    const base = '/api/vessels/nasha/inventory/s-drill/attachments';
    expect(calls[4]?.[1].body).toBe(JSON.stringify({ caption: 'Blade' }));
    expect(calls.map(([url, init]) => `${String(init.method)} ${url}`)).toEqual(
      [
        `POST ${base}`,
        `POST ${base}/a1/upload`,
        `POST ${base}/a1/complete`,
        `GET ${base}/a1`,
        `PUT ${base}/a1`,
        `DELETE ${base}/a1`,
      ],
    );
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
