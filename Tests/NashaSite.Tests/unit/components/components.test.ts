/*
 * Module Name
 *
 *      components.test.ts
 *
 * Abstract
 *
 *      Tests: StatsBar; PowerToday.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import { experimental_AstroContainer as AstroContainer } from 'astro/container';
import { describe, expect, it } from 'vitest';
import PowerToday from '@site/components/PowerToday.astro';
import StatsBar from '@site/components/StatsBar.astro';

type AstroComponent = Parameters<AstroContainer['renderToString']>[0];

// typescript-eslint can't see .astro types (astro check can), so the import
// arrives untyped.
async function render(component: unknown): Promise<string> {
  const container = await AstroContainer.create();
  return container.renderToString(component as AstroComponent);
}

describe('StatsBar', () => {
  it('lists the six counters as a description list, every value a dash, with no sample label', async () => {
    const html = await render(StatsBar);

    expect(html).not.toContain('Sample data');
    expect(html).toMatch(/<dl[\s>]/);
    expect(html.match(/<dt[\s>]/g)).toHaveLength(8);
    expect(html.match(/<span data-stat-value[^>]*>—<\/span>/g)).toHaveLength(8);
    expect(html).toContain('nautical miles');
    expect(html).toContain('nights');
  });

  it('holds no digits as a value, so no count is built into the page', async () => {
    const html = await render(StatsBar);

    expect(
      html.match(/<span data-stat-value[^>]*>([^<]*)<\/span>/g)?.join(''),
    ).not.toMatch(/\d/);
  });

  it('is busy while loading and reserves a polite status line for a failure', async () => {
    const html = await render(StatsBar);

    expect(html).toMatch(/<dl[^>]*aria-busy="true"/);
    expect(html).toMatch(
      /<p[^>]*role="status"[^>]*aria-live="polite"[^>]*data-stats-status/,
    );
    expect(html).toContain('min-h-6');
  });

  it('keeps tabular numbers and the heading it is given', async () => {
    const container = await AstroContainer.create();
    const html = await container.renderToString(StatsBar, {
      props: { heading: 'Lifetime' },
    });

    expect(html).toContain('tabular-nums');
    expect(html).toContain('>Lifetime<');
    expect(await render(StatsBar)).toContain('Nasha by the numbers');
  });
});

describe('PowerToday', () => {
  it('lists solar, power used and batteries with the sample label and spoken units', async () => {
    const html = await render(PowerToday);

    expect(html).toContain('Sample data');
    expect(html.match(/<dt[\s>]/g)).toHaveLength(3);
    expect(html).toContain('kilowatt hours');
    expect(html).toContain('aria-describedby="power-sample-label"');
  });
});
