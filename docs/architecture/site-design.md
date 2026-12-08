# SV Nasha — Site design

**Status:** DRAFT · last updated 2026-12-07

The look of the public site: brand tokens, type, the light and dark themes, the interim brand assets and the landing-page sections. It follows [decision #1](../decisions/README.md) (page 4 of Shannon's PDF, never pages 6–7) and [decision #25](../decisions/README.md) (light and dark on every page). This document **owns the colour tokens and their contrast ratios**; other docs link here rather than repeating them.

## 1. Direction

The page is built from page 4's own parts. The hero sets the interim wordmark large, with "SEATTLE, WA" right-aligned beneath it as on page 4, next to the sunset photo clipped to the shape of a mainsail, with the mainsail's crossing-curve lattice drawn over it. Below the hero, a full-width band copies the hull livery: a teal-to-indigo wave crossed by navy and pale ribbons. Everything else stays quiet: a cool sailcloth background, navy type, teal used as an accent and never as body text on a light background (requirement Q13).

## 2. Colour tokens

Defined in `Webs/NashaSite/src/styles/global.css` (`@theme`). **Sampled** values were read from the PDF itself: the vector fill colours in its content streams (`pdfimages`/`pdftoppm` from poppler plus a small Python script), and pixel samples of the page 1 and page 4 gradients. **Derived** values are not in the PDF; they were chosen to meet contrast in both themes.

| Token (`--color-…`) | Hex | Source | Use |
|---|---|---|---|
| `nasha-navy` | `#153066` | sampled (wordmark) | Ink in light theme, footer, ribbons |
| `nasha-teal` | `#00b4c5` | sampled (wordmark inline, emblem) | Decoration on light; accent text on dark |
| `nasha-teal-light` | `#73cdd9` | sampled (lattice) | Lattice lines |
| `nasha-pale-blue` | `#bcdfe6` | sampled (hull ribbon) | Lines, light ribbons |
| `nasha-ocean` | `#0066a1` | sampled (p1 gradient middle) | Gradients, button hover |
| `nasha-indigo` | `#283d91` | sampled (p1 gradient end) | Gradients, footer |
| `nasha-slate` | `#213f7d` | sampled (lattice stroke) | Lattice lines, dark-theme borders |
| `nasha-teal-ink` | `#006b78` | derived | Accent **text** on light backgrounds |
| `nasha-sailcloth` | `#f6fafb` | derived | Light page background |
| `nasha-night` | `#0a1530` | derived | Dark page background |
| `nasha-night-raised` | `#10214a` | derived | Dark cards and alternate sections |
| `nasha-mist` | `#e8f2f5` | derived | Ink in dark theme |
| `nasha-fog` | `#a8c0cc` | derived | Muted text in dark theme |
| `nasha-dusk` | `#3d5478` | derived | Muted text in light theme |

**Semantic tokens** switch with the theme. Components use these (`bg-page`, `text-ink`, `text-accent`, …) rather than raw brand colours:

| Token | Light | Dark |
|---|---|---|
| `page` | sailcloth | night |
| `surface` | `#ffffff` | night-raised |
| `ink` | navy | mist |
| `ink-muted` | dusk | fog |
| `accent` | teal-ink | teal |
| `line` | pale-blue | slate |
| `ribbon` | navy | mist |

### Contrast (WCAG 2.2 AA needs 4.5:1 for body text, 3:1 for large text)

| Pair | Ratio |
|---|---|
| ink on page, light (navy on sailcloth) | 12.14 |
| ink on surface, light (navy on white) | 12.75 |
| ink-muted on page / surface, light | 7.30 / 7.67 |
| accent on page / surface, light (teal-ink) | 5.92 / 6.22 |
| ink on page / surface, dark (mist) | 15.87 / 13.78 |
| ink-muted on page / surface, dark (fog) | 9.53 / 8.28 |
| accent on page / surface, dark (teal) | 7.17 / 6.23 |
| mist on navy / indigo (footer, journal card) | 12.75 / 8.52 |
| fog on navy / indigo (footer muted) | 6.73 / 5.11 |
| pale-blue on navy / indigo | 9.01 / 6.85 |
| button: sailcloth on ocean (hover) | 5.85 |
| **Fails, never used for text:** teal on white | 2.52 |

The ratios were computed with the WCAG relative-luminance formula. The Phase 1 accessibility review re-checks them in a browser with axe-core.

## 3. Type

| Role | Face | Notes |
|---|---|---|
| Display (`font-display`, `.display` utility) | **Bodoni Moda** variable (`@fontsource-variable/bodoni-moda`, OFL) | High contrast, like the page-4 wordmark. `.display` pins the optical size axis to `opsz 10`, because the large optical sizes have hairlines that vanish on screens. |
| Body and labels (`font-sans`) | **Figtree** variable (`@fontsource-variable/figtree`, OFL) | A geometric sans like page 4's "SEATTLE, WA". The `.eyebrow` utility is its tracked capitals. |

Only the Latin subsets download (each `@font-face` has a `unicode-range`): about 46 kB and 20 kB. The scripts for the meanings section (L12) are Stream B's.

## 4. Light and dark (decision #25)

- `src/lib/theme.ts` holds the rules: the stored preference (`system`, `light`, `dark`; key `nasha-theme` in `localStorage`) and how it resolves against the device setting. Tested in `src/lib/theme.test.ts`.
- `BaseLayout.astro` inlines `themeBootScript` in `<head>`, before any CSS paints, so there is no flash of the wrong theme. It sets `.light` or `.dark` on `<html>`.
- Tailwind's `dark:` variant (`@custom-variant dark` in `global.css`) matches `.dark`, and also the device's dark setting when the script hasn't run, so the page still follows the device without JavaScript.
- `src/components/ThemeToggle.astro` is the switch: three radio buttons (Match device, Light, Dark) in a `fieldset`, keyboard-operable, hidden if the boot script didn't run.

## 5. Interim brand assets (D4)

Shannon's vector files aren't available yet. Until they are:

- `src/components/brand/Wordmark.astro`: Bodoni Moda capitals (wght 750, opsz 6) converted to outlines, with the A crossbars replaced by navy wave swashes carrying a teal inline, plus teal inlines in the thick strokes. Outlines, so it renders the same before the web font loads. Letters use `currentColor`.
- `src/components/brand/Emblem.astro`: two tapered ribbons, navy (right loop) and teal (left loop, the navy one turned 180°), interlocked. The gap around each crossing uses `--emblem-gap` (default: the page colour), and the navy ribbon uses `--emblem-ribbon` (default: the `ribbon` token), so it works on any background.
- `public/favicon.svg`: the emblem in mist and teal on a navy tile.
- Standalone copies for other uses: `design/brand/interim/wordmark.svg`, `design/brand/interim/emblem.svg`.
- Decoration: `brand/Lattice.astro` (the mainsail lattice) and `brand/HullRibbon.astro` (the hull livery band). Both are `aria-hidden`.

When D4 arrives, replace the paths inside `Wordmark.astro` and `Emblem.astro`, keep their props, and regenerate the favicon.

## 6. Photos (L5, S7, Q14)

- Extracted with `pdfimages -j` from the concept PDF (pages 2 and 8). The untouched extractions are in `design/photos/from-concept-pdf/` (the selfie is stored upside down and Saoirse's photo sideways, as they are inside the PDF). They are replaced by full-resolution originals later (L5).
- The boat photo in "The boat" (`nasha-at-anchor.jpg`) is from Navin; the untouched original is `design/photos/from-navin/nasha-at-anchor.png`.
- Site copies are in `Webs/NashaSite/src/assets/photos/`: turned upright, the selfie cropped to remove a bystander, and re-encoded with no EXIF, XMP, IPTC or ICC data.
- Components use `<Picture>` from `astro:assets` with AVIF and WebP plus a JPEG fallback, several widths and `sizes`, `quality={72}`. Sharp writes the outputs without metadata (S7). This was checked on every file in `dist/_astro/` on 2026-12-07.
- The hero photo uses `priority` (eager, high fetch priority). The others load lazily.

## 7. Landing page (`src/pages/index.astro`)

Order, top to bottom. Each section is a component in `src/components/landing/` unless noted.

| Section | Component | Requirement |
|---|---|---|
| Header: emblem, "SV Nasha", section links, theme switch | `layouts/BaseLayout.astro` | Q9, decision #25 |
| Hero: the one `<h1>` ("SV Nasha, Sailing Vessel Nasha", the wordmark shown), the sail-shaped photo, the hull band | `Hero.astro` | L2, L10 |
| Stats bar | `components/StatsBar.astro` (Stream D) | L9 |
| The name: NA + SHA | `NameStory.astro` | L3 |
| Meanings | `components/Meanings.astro` (Stream B) | L4, L12 |
| Crew: Navin and Shannon, then Irish and Saoirse | `Crew.astro` | L7 |
| About us: the boat and its facts | `AboutTeaser.astro` | L11 |
| Timelapse teaser | `components/TimelapseTeaser.astro` (Stream D) | L8 |
| Journal: "coming soon" state and category cards, no sample posts | `JournalTeaser.astro` | L11 |
| Footer: social links and email sign-up (coming soon), API status badge | `SiteFooter.astro` | L11 |

- **Words and photos live in one file**, `src/content/site.ts`: bios, photo descriptions and captions, categories and social links. Lines marked `PLACEHOLDER` are for Navin to rewrite. A social link appears as a link once its `url` is set.
- **Location (S2):** the page names only the region (`cruisingRegion`, "Florida"), never a place.
- **Motion (Q13):** one short entrance for the hero text, disabled under `prefers-reduced-motion`. Smooth scrolling is disabled the same way.
- **Keyboard:** a "Skip to content" link, one focus outline for everything (3 px, the `accent` token: teal ink in light, teal in dark, and teal in the always-navy footer, so it stays above 3:1), and landmarks: `header`, `nav`, `main`, `footer`.
