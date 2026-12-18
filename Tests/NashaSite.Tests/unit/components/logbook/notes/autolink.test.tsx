/*
 * Module Name
 *
 *      autolink.test.tsx
 *
 * Abstract
 *
 *      Tests: splitLinks; LinkedText.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import { renderToStaticMarkup } from 'react-dom/server';
import { describe, expect, it } from 'vitest';
import { LinkedText } from '@site/components/logbook/notes/LinkedText';
import {
  shortAddress,
  splitLinks,
  trimAddress,
} from '@site/components/logbook/notes/autolink';

const linksOf = (text: string) =>
  splitLinks(text).filter((part) => part.kind === 'link');

describe('splitLinks', () => {
  it('links an https address and leaves the text around it', () => {
    expect(splitLinks('See https://example.com/manual for it.')).toEqual([
      { kind: 'text', text: 'See ' },
      {
        kind: 'link',
        url: 'https://example.com/manual',
        label: 'example.com/manual',
      },
      { kind: 'text', text: ' for it.' },
    ]);
  });

  it('leaves http, other schemes and bare hosts as text', () => {
    for (const text of [
      'http://insecure.example/x',
      'javascript:alert(1)',
      'ftp://example.com',
      'example.com/path',
      'www.example.com',
      'xhttps://example.com',
    ]) {
      expect(splitLinks(text)).toEqual([{ kind: 'text', text }]);
    }
  });

  it('keeps trailing punctuation and quotes outside the link', () => {
    for (const [text, url, after] of [
      ['Try https://example.com/a.', 'https://example.com/a', '.'],
      ['(see https://example.com/a)', 'https://example.com/a', ')'],
      ['"https://example.com/a"', 'https://example.com/a', '"'],
      ['https://example.com/a, then', 'https://example.com/a', ', then'],
      ['“https://example.com/a”!', 'https://example.com/a', '”!'],
      ['https://example.com/a?!', 'https://example.com/a', '?!'],
    ] as const) {
      const parts = splitLinks(text);
      expect(parts.find((part) => part.kind === 'link')).toMatchObject({ url });
      expect(parts.at(-1)).toEqual({
        kind: 'text',
        text: expect.stringContaining(after) as string,
      });
    }
  });

  it('keeps a bracket that belongs to the address', () => {
    expect(linksOf('https://en.wikipedia.org/wiki/Rope_(sailing)')).toEqual([
      expect.objectContaining({
        url: 'https://en.wikipedia.org/wiki/Rope_(sailing)',
      }),
    ]);
    expect(trimAddress('https://example.com/a)')).toEqual({
      address: 'https://example.com/a',
      trailing: ')',
    });
  });

  it('keeps the query, which stays in the address and is trimmed in the label', () => {
    const [link] = linksOf(
      'https://www.example.com/a/very/long/path/that/keeps/going?utm_source=x',
    );
    expect(link).toMatchObject({
      url: 'https://www.example.com/a/very/long/path/that/keeps/going?utm_source=x',
    });
    expect(link?.kind === 'link' && link.label.length).toBeLessThanOrEqual(
      'example.com'.length + 24,
    );
    expect(link?.kind === 'link' && link.label.endsWith('…')).toBe(true);
    expect(shortAddress('https://www.example.com/')).toBe('example.com');
  });

  it('finds several addresses in one text, in order', () => {
    expect(
      linksOf(
        'a https://one.example/x and https://two.example/y.\nb https://three.example',
      ),
    ).toEqual([
      expect.objectContaining({ url: 'https://one.example/x' }),
      expect.objectContaining({ url: 'https://two.example/y' }),
      expect.objectContaining({ url: 'https://three.example' }),
    ]);
  });

  it('refuses an address a link would be refused for', () => {
    expect(linksOf('https://user:pass@example.com/')).toEqual([]);
  });

  it('has no parts for no text', () => {
    expect(splitLinks('')).toEqual([]);
  });
});

describe('LinkedText', () => {
  it('draws anchors with the safe attributes', () => {
    const html = renderToStaticMarkup(
      <LinkedText text="Read https://example.com/manual." />,
    );
    expect(html).toContain('href="https://example.com/manual"');
    expect(html).toContain('target="_blank"');
    expect(html).toContain('rel="noopener noreferrer nofollow"');
    expect(html).toContain('example.com/manual');
    expect(html).toContain('(opens in a new tab)</span></a>.');
  });

  it('never turns text into markup', () => {
    const html = renderToStaticMarkup(
      <LinkedText
        text={
          '<img src=x onerror=alert(1)> https://example.com/a?b=1&c="><script>x</script>'
        }
      />,
    );
    expect(html).not.toContain('<img');
    expect(html).not.toContain('<script');
    expect(html).toContain('&lt;img src=x onerror=alert(1)&gt;');
    expect(html).toContain('href="https://example.com/a?b=1&amp;c="');
    expect(html.match(/<a /g)).toHaveLength(1);
  });

  it('leaves a pasted YouTube address a plain link, with no Play control', () => {
    const html = renderToStaticMarkup(
      <LinkedText text="https://www.youtube.com/watch?v=dQw4w9WgXcQ" />,
    );
    expect(html).toContain('<a ');
    expect(html).not.toContain('<button');
    expect(html).not.toContain('<iframe');
  });
});
