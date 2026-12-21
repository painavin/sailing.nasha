/*
 * Module Name
 *
 *      our-story-fallback.test.ts
 *
 * Reference
 *
 *      docs/architecture/site/public-files-site.md section 3
 *
 * Abstract
 *
 *      The built Our story page holds the built-in photo and no storage
 *      address: the carousel's photos are asked for after load, never built
 *      into the page.
 *
 * Author
 *
 *      Navin Pai
 *
 */
// Run after `pnpm build`.
import { describe, expect, it } from 'vitest';
import { builtPages } from './dist-pages';

const page = builtPages().find(
  (built) => built.name === 'our-story/index.html',
);

describe('the built Our story page', () => {
  it('exists', () => {
    expect(page).toBeDefined();
  });

  it('draws the built-in photo with its description, so it is complete with no storage', () => {
    expect(page?.html).toContain(
      'Navin and Shannon smiling in a selfie by the water at sunset.',
    );
  });

  it('links Sailing with us to its Locker guide', () => {
    const card =
      /<section[^>]*aria-labelledby="sailing-with-us".*?<\/section>/s;
    const html = page?.html.match(card)?.[0] ?? '';
    expect(html).toContain('href="/locker/guide/?id=sailing-with-us"');
    expect(html).not.toContain('Coming soon');
  });

  it('carries no storage address, token or photo of the site container', () => {
    // The content security policy meta names the storage host on purpose;
    // nothing else may.
    const html = (page?.html ?? '').replace(
      /<meta[^>]*content-security-policy[^>]*>/gi,
      '',
    );
    expect(html).not.toContain('blob.core.windows.net');
    expect(html).not.toContain('site-files');
    expect(html).not.toMatch(/sig=[A-Za-z0-9%]+/);
  });
});
