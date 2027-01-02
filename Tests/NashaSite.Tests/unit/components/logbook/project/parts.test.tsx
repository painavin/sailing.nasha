/*
 * Module Name
 *
 *      parts.test.tsx
 *
 * Reference
 *
 *      docs/architecture/people/people.md section 3
 *
 * Abstract
 *
 *      Tests: Who.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import { renderToStaticMarkup } from 'react-dom/server';
import { describe, expect, it } from 'vitest';
import { Who } from '@site/components/logbook/project/Parts';

// A disabled person is shown like anyone else: the name alone.
describe('Who', () => {
  it('shows the name and its initial with nothing after it', () => {
    const html = renderToStaticMarkup(<Who name="Shannon" />);
    expect(html).toContain('Shannon');
    expect(html).toContain('>S<');
    expect(html).not.toContain('(');
  });

  it('shows "Unassigned" for an unassigned item', () => {
    expect(renderToStaticMarkup(<Who name={null} />)).toContain('Unassigned');
  });
});
