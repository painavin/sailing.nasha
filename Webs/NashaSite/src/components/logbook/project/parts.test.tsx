import { renderToStaticMarkup } from 'react-dom/server';
import { describe, expect, it } from 'vitest';
import { Who } from './Parts';

// Design: docs/architecture/people/people.md section 3: someone who has left keeps their name, with "(former)" after it.
describe('Who', () => {
  it('adds "(former)" after the name only for a former person', () => {
    const current = renderToStaticMarkup(<Who name="Shannon" />);
    const former = renderToStaticMarkup(<Who name="Shannon" former />);
    expect(current).not.toContain('(former)');
    expect(former).toContain('Shannon');
    expect(former).toContain('<span class="lb-former"> (former)</span>');
  });

  it('shows nothing extra for an unassigned item', () => {
    expect(renderToStaticMarkup(<Who name={null} former />)).not.toContain('(former)');
  });
});
