/*
 * Module Name
 *
 *      seo.ts
 *
 * Reference
 *
 *      docs/architecture/site/site-plumbing.md section 2
 *      docs/architecture/site/domain-and-email.md section 1
 *      docs/architecture/people/people.md section 5
 *
 * Abstract
 *
 *      Canonical addresses, link previews and structured data for public pages
 *      (site-plumbing section 2 and docs/features.md#blog-and-journal).
 *
 * Author
 *
 *      Navin Pai
 *
 */

// svnasha.com serves the same pages, so every canonical URL and sitemap entry
// uses this host, not the request host.
export const SITE_URL = 'https://www.sailingnasha.com';
export const SITE_NAME = 'SV Nasha';

export const DEFAULT_SHARE_IMAGE = {
  path: '/og/default.png',
  width: 1200,
  height: 630,
  alt: 'SV Nasha, Lagoon 42 sailing catamaran: a sailboat emblem and white lettering on navy, above a teal wave.',
} as const;

// Static Web Apps redirects /privacy to /privacy/ (trailingSlash "auto"), so
// canonicals match that.
export function canonicalUrl(site: URL | string, path: string): string {
  const url = new URL(path, site);
  url.search = '';
  url.hash = '';
  const lastSegment = url.pathname.split('/').pop() ?? '';
  if (!url.pathname.endsWith('/') && !lastSegment.includes('.')) {
    url.pathname += '/';
  }
  return url.href;
}

// Link-preview crawlers need absolute image URLs; already-absolute ones (a CDN)
// pass through.
export function absoluteUrl(site: URL | string, pathOrUrl: string): string {
  return new URL(pathOrUrl, site).href;
}

export function isNotFoundPath(path: string): boolean {
  return /^\/(404|500)(\.html|\/)?$/.test(path);
}

// Only public pages are ever built (CLAUDE.md), so this only drops the error
// pages. Signed-in areas: gated by route rules, so search engines have nothing
// to index there.
const SIGNED_IN_PREFIXES = [
  '/account',
  '/alerts',
  '/logbook',
  '/admin',
  '/journal/edit',
];

// Posts and a guide's sheet are not indexed, though anyone may read the public
// ones. The Captain's Locker list itself is.
const NOT_INDEXED_PREFIXES = ['/journal/post', '/locker/guide'];

function underPrefix(pathname: string, prefixes: readonly string[]): boolean {
  return prefixes.some(
    (prefix) => pathname === prefix || pathname.startsWith(`${prefix}/`),
  );
}

export function isSignedInPath(pathname: string): boolean {
  return underPrefix(pathname, SIGNED_IN_PREFIXES);
}

// Pages that get noindex and no canonical: the signed-in pages and the post
// pages.
export function isKeptOutOfIndexPath(pathname: string): boolean {
  return (
    isSignedInPath(pathname) || underPrefix(pathname, NOT_INDEXED_PREFIXES)
  );
}

export function isSitemapPage(page: string): boolean {
  const { pathname } = new URL(page);
  return !isNotFoundPath(pathname) && !isKeptOutOfIndexPath(pathname);
}

export function websiteJsonLd(
  site: URL | string,
  description: string,
): Record<string, unknown> {
  const url = canonicalUrl(site, '/');
  return {
    '@context': 'https://schema.org',
    '@type': 'WebSite',
    name: SITE_NAME,
    alternateName: 'Sailing Nasha',
    url,
    description,
    inLanguage: 'en',
    about: {
      '@type': 'Vehicle',
      name: SITE_NAME,
      model: 'Lagoon 42',
      manufacturer: { '@type': 'Organization', name: 'Lagoon' },
      vehicleModelDate: '2020',
    },
  };
}

// "<" is escaped so that text like "</script>" in a description can't end the
// tag early.
export function serializeJsonLd(data: Record<string, unknown>): string {
  return JSON.stringify(data).replace(/</g, '\\u003c');
}
