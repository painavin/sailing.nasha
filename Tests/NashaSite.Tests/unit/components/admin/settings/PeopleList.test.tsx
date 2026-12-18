/*
 * Module Name
 *
 *      PeopleList.test.tsx
 *
 * Abstract
 *
 *      Tests: PeopleListView.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import { renderToStaticMarkup } from 'react-dom/server';
import { describe, expect, it } from 'vitest';
import { samplePeopleAnswer } from './fixtures';
import {
  PeopleListView,
  type PeopleListViewProps,
} from '@site/components/admin/settings/PeopleList';

function render(
  overrides: Partial<PeopleListViewProps> = {},
  query = new URLSearchParams(),
) {
  const props: PeopleListViewProps = {
    list: samplePeopleAnswer(query),
    text: '',
    searching: false,
    guestsOpen: false,
    busyRole: null,
    error: null,
    announcement: '',
    idPrefix: 'p',
    onText: () => undefined,
    onToggleGuests: () => undefined,
    onMore: () => undefined,
    ...overrides,
  };
  return renderToStaticMarkup(<PeopleListView {...props} />);
}

describe('PeopleListView', () => {
  it('starts with the summary, then a labelled search, then a heading for every working group', () => {
    const html = render();
    expect(html).toContain(
      '30 people: 1 Owner, 0 Editors, 3 Crew, 1 Lookout, 25 Guests',
    );
    expect(html).toContain('<label for="p-search"');
    expect(html).toContain('Search people by name');
    for (const heading of [
      'Owner (1)',
      'Editors (0)',
      'Crew (3)',
      'Lookout (1)',
    ]) {
      expect(html).toMatch(
        new RegExp(`<h4[^>]*>${heading.replace(/[()]/g, '\\$&')}</h4>`),
      );
    }
    expect(html).toContain('Nobody yet');
  });

  it('folds the Guests behind a button that says how many and is not expanded', () => {
    const html = render();
    expect(html).toMatch(
      /<button[^>]*aria-expanded="false"[^>]*aria-controls="p-guest-list"[^>]*>25 Guests, show them<\/button>/,
    );
    expect(html).not.toContain('Guest Visitor');
  });

  it('opens the Guests with a first page, a shown count and "Show 10 more"', () => {
    const html = render(
      { guestsOpen: true },
      new URLSearchParams({ role: 'guest', take: '10' }),
    );
    expect(html).toContain('25 Guests, hide them');
    expect(html).toContain('aria-expanded="true"');
    expect(html).toContain('Showing 10 of 25 Guests');
    expect(html).toContain('Show 10 more');
  });

  it('never says "no role", and has a polite live region for the new count', () => {
    const html = render({ announcement: 'Showing 20 of 25 Guests' });
    expect(html.toLowerCase()).not.toContain('no role');
    expect(html).toMatch(
      /<p role="status" aria-live="polite"[^>]*>Showing 20 of 25 Guests<\/p>/,
    );
  });

  it('while searching shows the match count and only the groups that have a match', () => {
    const query = new URLSearchParams({ q: 'jose', take: '10' });
    const html = render({ searching: true, text: 'jose' }, query);
    expect(html).toContain('1 of 30 matches');
    expect(html).toContain('Guests (1 of 25)');
    expect(html).toContain('José García');
    expect(html).not.toContain('aria-expanded');
    expect(html).not.toContain('Owner (');
  });

  it('says so when nothing matches', () => {
    const html = render(
      { searching: true, text: 'zzz' },
      new URLSearchParams({ q: 'zzz', take: '10' }),
    );
    expect(html).toContain('0 of 30 match');
    expect(html).toContain('Nobody matches that search.');
  });

  it('puts the groups in a focusable, bounded region so the page never grows without limit', () => {
    const html = render();
    expect(html).toMatch(
      /role="region" aria-label="People by role" tabindex="0"[^>]*max-h-/,
    );
  });

  it('shows a failure as an alert', () => {
    expect(render({ error: 'The search could not be run.' })).toContain(
      '<p role="alert"',
    );
  });
});
