/*
 * Module Name
 *
 *      scroll-box.test.tsx
 *
 * Reference
 *
 *      docs/architecture/site/site-design.md
 *
 * Abstract
 *
 *      The shared scroll box is a named, focusable region around its rows.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import { createRef } from 'react';
import { renderToStaticMarkup } from 'react-dom/server';
import { describe, expect, it } from 'vitest';
import { ScrollBox } from '@site/components/logbook/project/ScrollBox';

describe('ScrollBox', () => {
  it('is a named region the keyboard can reach', () => {
    const html = renderToStaticMarkup(
      <ScrollBox boxRef={createRef<HTMLDivElement>()} label="Completed">
        <p>rows</p>
      </ScrollBox>,
    );
    expect(html).toContain('role="region"');
    expect(html).toContain('aria-label="Completed, scrolls"');
    expect(html).toContain('tabindex="0"');
    expect(html).toContain('class="lb-scroll"');
    expect(html).toContain('<p>rows</p>');
  });
});
