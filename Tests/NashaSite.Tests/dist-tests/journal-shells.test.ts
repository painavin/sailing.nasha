/*
 * Module Name
 *
 *      journal-shells.test.ts
 *
 * Reference
 *
 *      docs/architecture/site/journal-design.md section 1
 *      docs/architecture/content/posts.md section 1
 *
 * Abstract
 *
 *      The three journal pages are shells: no built page carries a post, the
 *      post and editor pages are kept out of search engines, and the Journal
 *      index stays indexable. Run after `pnpm build`.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import { describe, expect, it } from 'vitest';
import { builtPages } from './dist-pages';

const pages = builtPages();

function page(name: string): string {
  const found = pages.find((entry) => entry.name === name);
  if (found === undefined) {
    throw new Error(`${name} was not built`);
  }
  return found.html;
}

describe('journal shells', () => {
  it('builds the three pages', () => {
    for (const name of [
      'journal/index.html',
      'journal/post/index.html',
      'journal/edit/index.html',
    ]) {
      expect(page(name)).toContain('<main');
    }
  });

  it('holds no post in any built page: nothing is drawn but the loading message', () => {
    for (const name of [
      'journal/index.html',
      'journal/post/index.html',
      'journal/edit/index.html',
    ]) {
      const html = page(name);
      expect(html, `${name} has a post card`).not.toContain('class="post-card');
      expect(html, `${name} has a post body`).not.toContain(
        'class="post-prose',
      );
    }
  });

  it('keeps the post and editor pages out of the index', () => {
    for (const name of ['journal/post/index.html', 'journal/edit/index.html']) {
      const html = page(name);
      expect(html, `${name} is indexable`).toContain(
        '<meta name="robots" content="noindex">',
      );
      expect(html, `${name} has a canonical`).not.toContain('rel="canonical"');
    }
  });

  it('keeps the Journal index in the index', () => {
    expect(page('journal/index.html')).toContain('rel="canonical"');
  });

  it('shows the editor link to nobody until the roles are known', () => {
    expect(page('journal/index.html')).toMatch(
      /<p[^>]*data-show-for="editor owner"[^>]*hidden/,
    );
  });
});
