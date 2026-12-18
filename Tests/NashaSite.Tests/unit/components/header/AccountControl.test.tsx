/*
 * Module Name
 *
 *      AccountControl.test.tsx
 *
 * Abstract
 *
 *      Tests: AccountControl as built into the page; AccountView.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import { renderToStaticMarkup } from 'react-dom/server';
import { describe, expect, it } from 'vitest';
import type { AccountState } from '@site/lib/account-control';
import AccountControl, {
  AccountView,
} from '@site/components/header/AccountControl';

const crew: AccountState = {
  kind: 'signedIn',
  name: 'Alex Sample',
  initial: 'A',
  roleLabel: 'Crew',
  roles: ['crew'],
};

describe('AccountControl as built into the page', () => {
  it('shows Sign in, back to the page it is on, before anyone is known', () => {
    const html = renderToStaticMarkup(<AccountControl returnPath="/stats/" />);

    expect(html).toContain(
      'href="/.auth/login/entra?post_login_redirect_uri=/stats/"',
    );
    expect(html).toContain('>Sign in</a>');
    expect(html).not.toContain('aria-expanded');
  });
});

describe('AccountView', () => {
  it('marks the checking-state link so a returning signed-in visitor never sees it flash', () => {
    const checking = renderToStaticMarkup(
      <AccountView
        account={{ kind: 'checking' }}
        signInHref="/.auth/login/entra?x"
      />,
    );
    const signedOut = renderToStaticMarkup(
      <AccountView
        account={{ kind: 'signedOut' }}
        signInHref="/.auth/login/entra?x"
      />,
    );

    expect(checking).toContain('data-account-checking');
    expect(checking).toContain('>Sign in</a>');
    expect(signedOut).not.toContain('data-account-checking');
  });

  it('shows Sign in when signed out', () => {
    const html = renderToStaticMarkup(
      <AccountView
        account={{ kind: 'signedOut' }}
        signInHref="/.auth/login/entra?x"
      />,
    );

    expect(html).toContain('>Sign in</a>');
    expect(html).not.toContain('Sign out');
  });

  it('gives a signed-in person a closed disclosure button that names them', () => {
    const html = renderToStaticMarkup(
      <AccountView account={crew} signInHref="unused" />,
    );
    const controls = /aria-controls="([^"]+)"/.exec(html)?.[1];

    expect(html).toMatch(/<button type="button" aria-expanded="false"/);
    expect(controls).toBeTruthy();
    expect(html).toContain(`id="${controls ?? ''}" hidden=""`);
    expect(html).toContain('Account menu, signed in as </span>');
    expect(html).toContain('Alex Sample');
    expect(html).not.toContain('Sign in');
  });

  it('puts Account and Sign out in the menu, with the role', () => {
    const html = renderToStaticMarkup(
      <AccountView account={crew} signInHref="unused" />,
    );

    expect(html).toContain('Signed in · Crew');
    expect(html).toMatch(/href="\/account\/"[^>]*>.*Account<\/a>/);
    expect(html).toMatch(
      /href="\/\.auth\/logout\?post_logout_redirect_uri=\/"[^>]*>.*Sign out<\/a>/,
    );
  });

  it('is a disclosure, not an ARIA menu, since its items are ordinary links', () => {
    const html = renderToStaticMarkup(
      <AccountView account={crew} signInHref="unused" />,
    );

    expect(html).not.toMatch(/role="menu(item)?"/);
    expect(html).not.toContain('aria-haspopup');
  });
});

describe('the Guest note in the menu', () => {
  const guest: AccountState = { ...crew, roleLabel: 'Guest', roles: ['guest'] };

  it('tells a Guest politely, in text, that private areas need a role', () => {
    const html = renderToStaticMarkup(
      <AccountView account={guest} signInHref="unused" />,
    );

    expect(html).toContain('Guest: private areas need a role from Navin.');
    expect(html).toContain('Signed in · Guest');
  });

  it('shows nobody with a role the note', () => {
    const html = renderToStaticMarkup(
      <AccountView account={crew} signInHref="unused" />,
    );

    expect(html).not.toContain('need a role from Navin');
  });
});
