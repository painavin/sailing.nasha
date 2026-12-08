import { experimental_AstroContainer as AstroContainer } from 'astro/container';
import { describe, expect, it } from 'vitest';
import StatsBar from './StatsBar.astro';
import TimelapseTeaser from './TimelapseTeaser.astro';

type AstroComponent = Parameters<AstroContainer['renderToString']>[0];

// typescript-eslint can't see .astro types (astro check can), so the import arrives untyped.
async function render(component: unknown): Promise<string> {
  const container = await AstroContainer.create();
  return container.renderToString(component as AstroComponent);
}

describe('StatsBar', () => {
  it('shows the sample label and the counters as a description list', async () => {
    const html = await render(StatsBar);

    expect(html).toContain('Sample data');
    expect(html).toMatch(/<dl[\s>]/);
    expect(html.match(/<dt[\s>]/g)).toHaveLength(6);
    expect(html).toContain('nautical miles');
    expect(html).toContain('nights');
  });
});

describe('TimelapseTeaser', () => {
  it('draws a labelled track with a caption and the sample label', async () => {
    const html = await render(TimelapseTeaser);

    expect(html).toContain('Sample data');
    expect(html).toMatch(/<svg[^>]*role="img"/);
    expect(html).toMatch(/<path[^>]* d="M[\d.]+ [\d.]+ L/);
    expect(html).toContain("coming when the boat's tracker is connected");
  });

  it('makes no external requests', async () => {
    const html = await render(TimelapseTeaser);

    expect(html).not.toMatch(/(?:src|href)="(?:https?:)?\/\//);
  });
});
