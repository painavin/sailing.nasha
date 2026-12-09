import { describe, expect, it } from 'vitest';
import {
  LINK_LIMITS,
  checkLinkUrl,
  embedUrl,
  linkLabel,
  linksFrom,
  newLinkRow,
  rowsOf,
  validateLinks,
  youTubeId,
} from './links';
import type { Attachment } from './logbook-api';

const ID = 'dQw4w9WgXcQ';

describe('checkLinkUrl', () => {
  it.each([
    'https://example.com',
    'HTTPS://Example.com/a?b=1#c',
    '  https://example.com:8443/x  ',
    `https://example.com/${'a'.repeat(LINK_LIMITS.url - 'https://example.com/'.length)}`,
  ])('accepts %s', (text) => {
    expect(checkLinkUrl(text)).toBeNull();
  });

  it.each([
    '',
    '   ',
    'http://example.com',
    'javascript:alert(1)',
    'data:text/html;base64,AAAA',
    'file:///etc/passwd',
    'ftp://example.com',
    '//example.com',
    'example.com',
    'https:example.com',
    'https://user@example.com',
    'https://user:pw@example.com',
    'https://exa mple.com',
    'https://example.com\\@evil.com',
    'https://',
    `https://example.com/${'a'.repeat(LINK_LIMITS.url)}`,
  ])('refuses %j', (text) => {
    expect(checkLinkUrl(text)).not.toBeNull();
  });
});

describe('validateLinks', () => {
  it('reports each bad row by its key and a long title', () => {
    const good = newLinkRow('https://example.com');
    const bad = newLinkRow('http://example.com', 't'.repeat(LINK_LIMITS.title + 1));
    const found = validateLinks([good, bad]);
    expect(Object.keys(found.rows)).toEqual([bad.key]);
    expect(found.rows[bad.key]?.url).toBeDefined();
    expect(found.rows[bad.key]?.title).toBeDefined();
    expect(found.total).toBeUndefined();
  });

  it.each([
    [0, 10, false],
    [0, 11, true],
    [4, 6, false],
    [4, 7, true],
  ])('with %i files, %i links the limit is hit: %s', (files, links, hit) => {
    const rows = Array.from({ length: links }, (_, index) =>
      newLinkRow(`https://example.com/${String(index)}`),
    );
    expect(validateLinks(rows, files).total !== undefined).toBe(hit);
  });
});

describe('youTubeId', () => {
  it.each([
    `https://www.youtube.com/watch?v=${ID}`,
    `https://youtube.com/watch?v=${ID}`,
    `https://m.youtube.com/watch?v=${ID}`,
    `https://www.youtube.com/watch?feature=share&v=${ID}&t=42s`,
    `https://youtu.be/${ID}`,
    `https://youtu.be/${ID}?t=90`,
    `https://www.youtube.com/embed/${ID}`,
    `https://www.youtube.com/shorts/${ID}`,
    `https://www.youtube.com/live/${ID}?si=x`,
  ])('finds the id in %s', (address) => {
    expect(youTubeId(address)).toBe(ID);
  });

  it.each([
    'https://www.youtube.com/watch',
    'https://www.youtube.com/watch?v=short',
    `https://www.youtube.com/watch?v=${ID}x`,
    'https://www.youtube.com/@channel',
    `https://youtube.com.evil.com/watch?v=${ID}`,
    `https://music.youtube.com/watch?v=${ID}`,
    `http://www.youtube.com/watch?v=${ID}`,
    `https://vimeo.com/${ID}`,
    'not a url',
  ])('finds none in %s', (address) => {
    expect(youTubeId(address)).toBeNull();
  });
});

describe('the rest', () => {
  const link = (patch: Partial<Attachment>): Attachment => ({
    id: 'a',
    kind: 'Link',
    fileName: '',
    contentType: '',
    sizeBytes: 0,
    isMoney: false,
    status: 'Ready',
    ...patch,
  });

  it('labels a link by its title, else its host', () => {
    expect(linkLabel(link({ url: 'https://example.com/x', title: ' Manual ' }))).toBe('Manual');
    expect(linkLabel(link({ url: 'https://example.com/x', title: null }))).toBe('example.com');
  });

  it('builds the request body and the edit rows', () => {
    expect(
      linksFrom([newLinkRow(' https://example.com ', '  '), newLinkRow('https://a.b', ' T ')]),
    ).toEqual([
      { url: 'https://example.com', title: null },
      { url: 'https://a.b', title: 'T' },
    ]);
    const rows = rowsOf([
      link({ url: 'https://example.com', title: 'T' }),
      link({ kind: 'Photo' }),
    ]);
    expect(rows).toHaveLength(1);
    expect(rows[0]).toMatchObject({ url: 'https://example.com', title: 'T' });
  });

  it('only builds a player address for a valid id, on the privacy-enhanced host', () => {
    expect(embedUrl(ID)).toBe(`https://www.youtube-nocookie.com/embed/${ID}?autoplay=1&rel=0`);
    expect(embedUrl('../evil')).toBeNull();
    expect(embedUrl('abc"onload=')).toBeNull();
  });
});
