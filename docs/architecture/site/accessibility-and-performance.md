# Accessibility and performance

> Feature: [Accessibility and speed](../../features.md#accessibility-and-speed).
> Last updated: 2026-12-15. The standard the site is held to and where each part is enforced.

Code and checks: `Webs/NashaSite/src/`, `Tests/NashaSite.Tests/e2e/` (axe in both themes through `expectNoBlockingAxeViolations`), `Tests/NashaSite.Tests/dist-tests/` (rules every built page must follow).

## 1. Accessibility (WCAG 2.2 AA)

- **Descriptions and captions:** every image has a description (`alt`), decorative ones an empty one; videos have captions.
- **Keyboard:** every page and control works with a keyboard alone (visible focus, a skip-to-content link, `aria-pressed` on toggles such as the count tiles).
- **Reduced motion:** the timelapse, the background video and transitions calm down for people who reduce motion on their device (`prefers-reduced-motion`).
- **Contrast:** body text 4.5:1 and large text 3:1 in both the light and the dark theme; teal on white often fails, so the tokens and their measured ratios are in [site-design, colour tokens](site-design.md#2-colour-tokens).
- **Language and direction:** the meanings on the landing page are tagged with their language and script, and Arabic and Persian lay out right to left.
- **Checks:** axe runs in the end-to-end specs in both themes; the dist-tests check rules every built page must follow. A rule every page must obey gets a check there.

## 2. Phones

Pages work well on phones: one grid with the same cards at every width, an accordion Passage picker on a phone ([where-we-are, layout](where-we-are.md#layout)), touch-sized controls, and no horizontal scroll.

## 3. Speed

- Images are AVIF and WebP with a JPEG fallback at several widths with `sizes`, written without metadata (see [site-design, photos](site-design.md#6-photos)); the hero photo loads eagerly with high fetch priority and the others lazily.
- Pages are static (Astro) and served through the Static Web Apps CDN; private content is fetched from the API after sign-in, a few calls at a time ([observability](../common/observability.md#5-timeouts-retries-and-concurrency-on-the-site)).
- Fonts for the meanings are subset to the characters needed.
- The logbook's static shell may be revalidated rather than refetched ([site-plumbing](site-plumbing.md#3-static-web-apps-config-and-the-content-security-policy)); the public site values and stats are cached stale-while-revalidate ([public-site-values](public-site-values.md)).
- Pages must load quickly on a slow or satellite connection, and the timelapse loads quickly too ([timelapse, size](../tracking/timelapse.md#3-size)).
