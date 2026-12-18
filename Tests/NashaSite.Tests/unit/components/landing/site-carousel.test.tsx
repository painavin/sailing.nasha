/*
 * Module Name
 *
 *      site-carousel.test.tsx
 *
 * Reference
 *
 *      docs/architecture/site/public-files-site.md section 3
 *
 * Abstract
 *
 *      Tests: SiteCarousel's first paint (the built-in photo, no group, no
 *      Pause). Rotation, Pause and reduced motion need a browser and are in
 *      e2e/our-story.spec.ts.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import { renderToStaticMarkup } from 'react-dom/server';
import { describe, expect, it } from 'vitest';
import SiteCarousel, { SLIDE_MS } from '@site/components/landing/SiteCarousel';

describe('SiteCarousel', () => {
  it('first draws only the built-in photo it is given, with no carousel group and no Pause control', () => {
    const html = renderToStaticMarkup(
      <SiteCarousel>
        <img src="/built-in.jpg" alt="Navin and Shannon smiling" />
      </SiteCarousel>,
    );

    expect(html).toContain('alt="Navin and Shannon smiling"');
    expect(html).not.toContain('carousel');
    expect(html).not.toContain('Pause');
  });

  it('keeps the box shape of the page grid so nothing moves when photos arrive', () => {
    const html = renderToStaticMarkup(<SiteCarousel />);

    expect(html).toContain('lg:col-span-7');
    expect(html).toContain('rounded-3xl');
  });

  it('turns about every 5 seconds', () => {
    expect(SLIDE_MS).toBe(5000);
  });
});
