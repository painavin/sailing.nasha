/*
 * Module Name
 *
 *      Seo.test.ts
 *
 * Abstract
 *
 *      Tests: Seo.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import { experimental_AstroContainer as AstroContainer } from 'astro/container';
import { describe, expect, it } from 'vitest';
import Seo from '@site/components/Seo.astro';

async function render(
  path: string,
  props: { image?: string; path?: string } = {},
) {
  const container = await AstroContainer.create({
    astroConfig: { site: 'https://www.sailingnasha.com' },
  });
  return container.renderToString(Seo, {
    props: {
      title: 'Privacy · SV Nasha',
      description: 'How we handle information.',
      ...props,
    },
    request: new Request(`https://www.sailingnasha.com${path}`),
  });
}

describe('Seo', () => {
  it('gives every page a canonical URL and a link preview', async () => {
    const html = await render('/privacy/');
    expect(html).toContain(
      '<link rel="canonical" href="https://www.sailingnasha.com/privacy/">',
    );
    expect(html).toContain(
      '<meta property="og:title" content="Privacy · SV Nasha">',
    );
    expect(html).toContain(
      '<meta name="twitter:card" content="summary_large_image">',
    );
    expect(html).toContain(
      '<meta property="og:image" content="https://www.sailingnasha.com/og/default.png">',
    );
    expect(html).toContain('<meta property="og:image:width" content="1200">');
  });

  it('sets the page title (WCAG 2.4.2)', async () => {
    expect(await render('/privacy/')).toContain(
      '<title>Privacy · SV Nasha</title>',
    );
  });

  it('gives search engines the page description', async () => {
    expect(await render('/privacy/')).toContain(
      '<meta name="description" content="How we handle information.">',
    );
  });

  it('puts the site JSON-LD on the home page only', async () => {
    expect(await render('/')).toContain('application/ld+json');
    expect(await render('/privacy/')).not.toContain('application/ld+json');
  });

  it('uses a page image when given, without the default image size', async () => {
    const html = await render('/blog/first/', { image: '/images/first.jpg' });
    expect(html).toContain(
      'content="https://www.sailingnasha.com/images/first.jpg"',
    );
    expect(html).not.toContain('og:image:width');
  });

  it('prefers an explicit path over the request address', async () => {
    const html = await render('/blog/2026/12/first/', { path: '/blog/first/' });
    expect(html).toContain('href="https://www.sailingnasha.com/blog/first/"');
  });

  it('keeps the 404 page out of search results', async () => {
    const html = await render('/404.html');
    expect(html).toContain('<meta name="robots" content="noindex">');
    expect(html).not.toContain('rel="canonical"');
  });

  it('keeps signed-in pages out of search results', async () => {
    for (const path of ['/logbook/', '/logbook/project/', '/account/']) {
      const html = await render(path);
      expect(html).toContain('<meta name="robots" content="noindex">');
      expect(html).not.toContain('rel="canonical"');
    }
  });
});
