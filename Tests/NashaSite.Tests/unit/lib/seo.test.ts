/*
 * Module Name
 *
 *      seo.test.ts
 *
 * Reference
 *
 *      docs/architecture/site/journal-design.md section 1
 *
 * Abstract
 *
 *      Tests: canonicalUrl; absoluteUrl; the pages kept out of the index.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import { describe, expect, it } from 'vitest';
import {
  SITE_URL,
  absoluteUrl,
  canonicalUrl,
  isKeptOutOfIndexPath,
  isNotFoundPath,
  isSitemapPage,
  serializeJsonLd,
  websiteJsonLd,
} from '@site/lib/seo';

describe('canonicalUrl', () => {
  it('uses the www host', () => {
    expect(canonicalUrl(SITE_URL, '/')).toBe('https://www.sailingnasha.com/');
  });

  it('adds the trailing slash Static Web Apps redirects to', () => {
    expect(canonicalUrl(SITE_URL, '/privacy')).toBe(
      'https://www.sailingnasha.com/privacy/',
    );
    expect(canonicalUrl(SITE_URL, '/privacy/')).toBe(
      'https://www.sailingnasha.com/privacy/',
    );
  });

  it('leaves file addresses alone', () => {
    expect(canonicalUrl(SITE_URL, '/feed.xml')).toBe(
      'https://www.sailingnasha.com/feed.xml',
    );
  });

  it('drops the query string and fragment', () => {
    expect(canonicalUrl(SITE_URL, '/blog/?utm_source=x#top')).toBe(
      'https://www.sailingnasha.com/blog/',
    );
  });
});

describe('absoluteUrl', () => {
  it('resolves site paths against the site', () => {
    expect(absoluteUrl(SITE_URL, '/og/default.png')).toBe(
      'https://www.sailingnasha.com/og/default.png',
    );
  });

  it('passes absolute URLs through', () => {
    expect(absoluteUrl(SITE_URL, 'https://cdn.example/a.jpg')).toBe(
      'https://cdn.example/a.jpg',
    );
  });
});

describe('isSitemapPage', () => {
  it.each(['/404', '/404/', '/404.html', '/500/'])(
    'drops the error page %s',
    (path) => {
      expect(isNotFoundPath(path)).toBe(true);
      expect(isSitemapPage(`${SITE_URL}${path}`)).toBe(false);
    },
  );

  it.each([
    '/account/',
    '/account',
    '/logbook/project/',
    '/admin/',
    '/alerts/subscribed/',
    '/journal/edit/',
  ])('drops the signed-in page %s', (path) => {
    expect(isSitemapPage(`${SITE_URL}${path}`)).toBe(false);
  });

  // Posts are not indexed; the Journal list itself is.
  it.each(['/journal/post/', '/journal/post'])(
    'drops the post page %s from the index',
    (path) => {
      expect(isKeptOutOfIndexPath(path)).toBe(true);
      expect(isSitemapPage(`${SITE_URL}${path}`)).toBe(false);
    },
  );

  it.each(['/locker/guide/', '/locker/guide'])(
    'drops the guide sheet %s from the index, and keeps the Locker list',
    (path) => {
      expect(isKeptOutOfIndexPath(path)).toBe(true);
      expect(isSitemapPage(`${SITE_URL}${path}`)).toBe(false);
      expect(isSitemapPage(`${SITE_URL}/locker/`)).toBe(true);
    },
  );

  it('keeps the Journal list in the index', () => {
    expect(isKeptOutOfIndexPath('/journal/')).toBe(false);
    expect(isSitemapPage(`${SITE_URL}/journal/`)).toBe(true);
  });

  it.each(['/', '/privacy/', '/blog/404-not-a-real-error/', '/accounting/'])(
    'keeps %s',
    (path) => {
      expect(isSitemapPage(`${SITE_URL}${path}`)).toBe(true);
    },
  );
});

describe('JSON-LD', () => {
  it('describes the site truthfully', () => {
    const data = websiteJsonLd(SITE_URL, 'A sailing catamaran.');
    expect(data).toMatchObject({
      '@type': 'WebSite',
      name: 'SV Nasha',
      url: 'https://www.sailingnasha.com/',
    });
  });

  it('cannot close its own script tag', () => {
    const text = serializeJsonLd({
      description: '</script><script>alert(1)</script>',
    });
    expect(text).not.toContain('<');
    expect(JSON.parse(text)).toEqual({
      description: '</script><script>alert(1)</script>',
    });
  });
});
