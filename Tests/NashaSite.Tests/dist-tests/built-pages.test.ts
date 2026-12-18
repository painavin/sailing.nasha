/*
 * Module Name
 *
 *      built-pages.test.ts
 *
 * Abstract
 *
 *      Checks every page in the built dist/ without a browser, so the local
 *      check catches what e2e would. Runs after `pnpm build` (pnpm test:dist),
 *      not in `pnpm test`, which runs before the build in CI.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import { createHash } from 'node:crypto';
import { describe, expect, it } from 'vitest';
import { builtPages } from './dist-pages';

// Script types the browser runs, so the CSP has to allow them; JSON-LD is data,
// not code.
const EXECUTABLE_SCRIPT_TYPES = new Set([
  '',
  'module',
  'text/javascript',
  'application/javascript',
]);

function count(html: string, pattern: RegExp): number {
  return html.match(pattern)?.length ?? 0;
}

// Directive name → its sources, from the per-page meta policy that Astro
// writes.
function metaPolicy(head: string): Map<string, string[]> {
  const content =
    /<meta http-equiv="content-security-policy" content="([^"]*)"/i.exec(
      head,
    )?.[1];
  const policy = new Map<string, string[]>();
  for (const directive of (content ?? '').split(';')) {
    const [name, ...sources] = directive.trim().split(/\s+/);
    if (name) {
      policy.set(name.toLowerCase(), sources);
    }
  }
  return policy;
}

function sha256Source(body: string): string {
  return `'sha256-${createHash('sha256').update(body).digest('base64')}'`;
}

function inlineBlocks(html: string, tag: 'script' | 'style') {
  const pattern = new RegExp(`<${tag}(\\s[^>]*)?>([\\s\\S]*?)</${tag}>`, 'gi');
  return [...html.matchAll(pattern)].map((match) => ({
    attributes: match[1] ?? '',
    body: match[2] ?? '',
  }));
}

function scriptType(attributes: string): string {
  return (/\stype="([^"]*)"/i.exec(attributes)?.[1] ?? '').trim().toLowerCase();
}

const pages = builtPages();

describe('built pages', () => {
  it('found pages to check', () => {
    expect(pages.length).toBeGreaterThan(0);
  });

  describe.each(pages.map((page) => [page.name, page.html]))(
    '%s',
    (_name, html) => {
      const head = /<head[^>]*>([\s\S]*?)<\/head>/i.exec(html)?.[1] ?? '';
      const body = html.slice(html.search(/<body[\s>]/i));

      it('declares its language', () => {
        expect(html).toMatch(/<html[^>]*\slang="[a-z]{2}/i);
      });

      it('has exactly one non-empty <title> in the head (WCAG 2.4.2)', () => {
        const titles = [...head.matchAll(/<title>([\s\S]*?)<\/title>/gi)].map(
          (m) => m[1]?.trim(),
        );
        expect(titles).toHaveLength(1);
        expect(titles[0]).toBeTruthy();
      });

      it('has a meta description', () => {
        expect(head).toMatch(/<meta name="description" content="[^"]+"/i);
      });

      it('has exactly one <h1> and one <main>', () => {
        expect(count(body, /<h1[\s>]/gi)).toBe(1);
        expect(count(body, /<main[\s>]/gi)).toBe(1);
      });

      it('has a canonical URL, or is kept out of search results', () => {
        const canonical = count(
          head,
          /<link rel="canonical" href="https:\/\/[^"]+"/gi,
        );
        const noindex = count(
          head,
          /<meta name="robots" content="[^"]*noindex/gi,
        );
        expect(canonical + noindex).toBe(1);
      });

      it('allows every inline script and style through its CSP meta policy', () => {
        const policy = metaPolicy(head);
        const scriptSources = policy.get('script-src') ?? [];
        const styleSources = policy.get('style-src') ?? [];
        expect(
          scriptSources,
          'no script-src in the CSP meta tag',
        ).not.toHaveLength(0);

        const blockedScripts = inlineBlocks(html, 'script')
          .filter((script) => !/\ssrc=/i.test(script.attributes))
          .filter((script) =>
            EXECUTABLE_SCRIPT_TYPES.has(scriptType(script.attributes)),
          )
          .map((script) => sha256Source(script.body))
          .filter((hash) => !scriptSources.includes(hash));
        const blockedStyles = inlineBlocks(html, 'style')
          .map((style) => sha256Source(style.body))
          .filter((hash) => !styleSources.includes(hash));

        expect(blockedScripts).toEqual([]);
        expect(blockedStyles).toEqual([]);
      });

      it('has no inline style attributes, which the CSP blocks', () => {
        expect(count(html, /\sstyle="/gi)).toBe(0);
      });
    },
  );
});

// A source comment may name a decision, a requirement or a design document;
// once it is emitted it shows in view-source for everyone.
describe('built pages carry no decision or requirement ID in an HTML comment', () => {
  it.each(builtPages())('$name', (page) => {
    const comments = [...page.html.matchAll(/<!--([\s\S]*?)-->/g)].map(
      (match) => match[1] ?? '',
    );
    for (const comment of comments) {
      expect(comment).not.toMatch(/decision\s*#/i);
      expect(comment).not.toMatch(/docs\/(?:architecture|product)\//);
      expect(comment).not.toMatch(/\b(?:CR|[STLABDXQ])\d{1,2}\b/);
    }
  });
});
