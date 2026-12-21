/*
 * Module Name
 *
 *      site-tabs.test.ts
 *
 * Abstract
 *
 *      Tests: SITE_TABS; canSeeTab.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import { describe, expect, it } from 'vitest';
import {
  ACCOUNT_PATH,
  ADMIN_ROLES,
  activeTabFor,
  applyRoleVisibility,
  HIDE_FOR_ATTRIBUTE,
  canSeeTab,
  hasRoleAtLeast,
  LOCATION_ROLES,
  LOGBOOK_ROLES,
  ROLE_ORDER,
  rolesAtLeast,
  rolesFromAttribute,
  SIGN_OUT_PATH,
  signInHref,
  SITE_TABS,
  type RoleGated,
  type TabId,
} from '@site/lib/site-tabs';

function tab(id: TabId) {
  const found = SITE_TABS.find((item) => item.id === id);
  if (found === undefined) {
    throw new Error(`no tab ${id}`);
  }
  return found;
}

function gated(roles: string): RoleGated {
  return { getAttribute: () => roles, hidden: true };
}

describe('SITE_TABS', () => {
  it('lists the public tabs in the approved order, then Logbook and Admin', () => {
    expect(SITE_TABS.map((item) => item.label)).toEqual([
      'Home',
      'Journal',
      'Where we are',
      'Stats',
      'The boat',
      'Our story',
      'Logbook',
      'Admin',
    ]);
  });

  it('links every tab to a real path with a trailing slash', () => {
    for (const item of SITE_TABS) {
      expect(item.href).toMatch(/^\/([a-z-]+\/)?$/);
    }
  });
});

describe('canSeeTab', () => {
  it.each(['home', 'journal', 'where', 'stats', 'boat', 'story'] as const)(
    'shows %s to everyone, signed out too',
    (id) => {
      expect(canSeeTab(tab(id), [])).toBe(true);
    },
  );

  it.each([
    [[], false, false],
    [['guest'], false, false],
    [['shorecontact'], false, false],
    [['crew'], true, false],
    [['lookout'], true, false],
    [['crew', 'lookout'], true, false],
    [['editor'], true, false],
    [['owner'], true, true],
    [['crew', 'owner'], true, true],
  ])('with roles %j: Logbook %s, Admin %s', (roles, logbook, admin) => {
    expect(canSeeTab(tab('logbook'), roles)).toBe(logbook);
    expect(canSeeTab(tab('admin'), roles)).toBe(admin);
  });

  it('ignores role names that only look right', () => {
    expect(canSeeTab(tab('admin'), ['Owner', 'owner ', 'authenticated'])).toBe(
      false,
    );
  });
});

describe('activeTabFor', () => {
  it.each([
    ['/', 'home'],
    ['/journal/', 'journal'],
    ['/journal', 'journal'],
    ['/where-we-are/', 'where'],
    ['/stats/', 'stats'],
    ['/the-boat/', 'boat'],
    ['/our-story/', 'story'],
    ['/logbook/', 'logbook'],
    ['/logbook/project/', 'logbook'],
    ['/logbook/project', 'logbook'],
    ['/admin/', 'admin'],
  ])('puts %s under %s', (path, id) => {
    expect(activeTabFor(path)).toBe(id);
  });

  it.each(['/account/', '/privacy/', '/404/', '/journalism/', '/statsx/'])(
    'marks no tab for %s',
    (path) => {
      expect(activeTabFor(path)).toBeUndefined();
    },
  );
});

describe('signInHref', () => {
  it('comes back to the page it was opened from', () => {
    expect(signInHref('/journal/')).toBe(
      '/.auth/login/entra?post_login_redirect_uri=/journal/',
    );
    expect(signInHref('/')).toBe(
      '/.auth/login/entra?post_login_redirect_uri=/',
    );
  });

  it.each([
    '//evil.example/',
    '/\\evil.example/',
    'https://evil.example/',
    '/a#b',
    '/a?b=c#d',
    '/a?<script>',
    '/a b/',
    '/a&post_login_redirect_uri=x',
    '',
    'journal/',
  ])('sends %j home instead, so it can never redirect elsewhere', (path) => {
    expect(signInHref(path)).toBe(
      '/.auth/login/entra?post_login_redirect_uri=/',
    );
  });

  it('keeps a plain query, encoded so it stays inside the one parameter', () => {
    expect(signInHref('/logbook/project/?id=watermaker')).toBe(
      '/.auth/login/entra?post_login_redirect_uri=/logbook/project/%3Fid%3Dwatermaker',
    );
    expect(signInHref('/logbook/?who=navin&sort=due')).toBe(
      '/.auth/login/entra?post_login_redirect_uri=/logbook/%3Fwho%3Dnavin%26sort%3Ddue',
    );
  });

  it('signs out to the home page and links the account page', () => {
    expect(SIGN_OUT_PATH).toBe('/.auth/logout?post_logout_redirect_uri=/');
    expect(ACCOUNT_PATH).toBe('/account/');
  });
});

describe('applyRoleVisibility', () => {
  it('hides everything role-gated when signed out', () => {
    const elements = [gated('crew lookout editor owner'), gated('owner')];
    elements.forEach((element) => (element.hidden = false));

    applyRoleVisibility(elements, []);

    expect(elements.map((element) => element.hidden)).toEqual([true, true]);
  });

  it('shows crew the Logbook but not Admin', () => {
    const elements = [gated('crew lookout editor owner'), gated('owner')];

    applyRoleVisibility(elements, ['crew']);

    expect(elements.map((element) => element.hidden)).toEqual([false, true]);
  });

  it('shows the owner both', () => {
    const elements = [gated('crew lookout editor owner'), gated('owner')];

    applyRoleVisibility(elements, ['owner']);

    expect(elements.map((element) => element.hidden)).toEqual([false, false]);
  });

  it('hides an element whose role list is empty or missing', () => {
    const elements: RoleGated[] = [
      gated(''),
      { getAttribute: () => null, hidden: false },
    ];

    applyRoleVisibility(elements, ['owner']);

    expect(elements.map((element) => element.hidden)).toEqual([true, true]);
  });

  it('reads role lists split by any whitespace', () => {
    expect(rolesFromAttribute(' crew\teditor  owner ')).toEqual([
      'crew',
      'editor',
      'owner',
    ]);
  });
});

describe('applyRoleVisibility for the public stand-in', () => {
  function standIn(roles: string): RoleGated {
    return {
      getAttribute: (name) => (name === HIDE_FOR_ATTRIBUTE ? roles : null),
      hidden: false,
    };
  }

  it.each([
    [[], false],
    [['guest'], false],
    [['crew'], true],
    [['lookout'], true],
    [['editor'], true],
    [['owner'], true],
  ])('for roles %j hidden is %s', (roles, hidden) => {
    const element = standIn('crew lookout editor owner');

    applyRoleVisibility([element], roles);

    expect(element.hidden).toBe(hidden);
  });
});

describe('the role order', () => {
  it('runs Crew, Lookout, Editor, Owner, each including the ones before', () => {
    expect(ROLE_ORDER).toEqual(['crew', 'lookout', 'editor', 'owner']);
    expect(rolesAtLeast('crew')).toEqual([
      'crew',
      'lookout',
      'editor',
      'owner',
    ]);
    expect(rolesAtLeast('lookout')).toEqual(['lookout', 'editor', 'owner']);
    expect(rolesAtLeast('editor')).toEqual(['editor', 'owner']);
    expect(rolesAtLeast('owner')).toEqual(['owner']);
  });

  it('gives the logbook and the exact position to Crew and up', () => {
    expect(LOGBOOK_ROLES).toEqual(['crew', 'lookout', 'editor', 'owner']);
    expect(LOCATION_ROLES).toEqual(['crew', 'lookout', 'editor', 'owner']);
    expect(ADMIN_ROLES).toEqual(['owner']);
  });

  it.each([
    [[], 'crew', false],
    [['guest'], 'crew', false],
    [['lookout'], 'crew', true],
    [['lookout'], 'lookout', true],
    [['lookout'], 'editor', false],
    [['crew', 'lookout'], 'editor', false],
    [['editor'], 'lookout', true],
    [['owner'], 'editor', true],
    [['editor'], 'owner', false],
  ] as const)('roles %j at least %s: %s', (roles, role, expected) => {
    expect(hasRoleAtLeast(roles, role)).toBe(expected);
  });
});
