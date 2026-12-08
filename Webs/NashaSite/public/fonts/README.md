# Fonts

**Status:** DRAFT · last updated 2026-12-07

Self-hosted fonts for the meanings of "Nasha" on the landing page (L4, L12). They're trimmed to the characters the words use (L12, Q14) and served from our own site: no font CDN, so no third party sees visitors (Q16). The `@font-face` rules are in [`src/styles/fonts.css`](../../src/styles/fonts.css), the words in [`src/content/meanings.ts`](../../src/content/meanings.ts), and the component is [`src/components/Meanings.astro`](../../src/components/Meanings.astro).

## Files

All are a single weight (600, SemiBold), WOFF2, with `font-display: swap` and a `unicode-range` of exactly the characters below.

| File                                   | Family in CSS                | Source font (version)      | Characters                     | Bytes  |
| -------------------------------------- | ---------------------------- | -------------------------- | ------------------------------ | ------ |
| `nasha-noto-sans-cyrillic-latin.woff2` | `Nasha Noto Sans`            | Noto Sans 2.015            | а н ш (наша), n a š (naša)     | 1,940  |
| `nasha-noto-sans-devanagari.woff2`     | `Nasha Noto Sans Devanagari` | Noto Sans Devanagari 2.007 | न श ा (नशा)                    | 1,276  |
| `nasha-noto-naskh-arabic.woff2`        | `Nasha Noto Naskh Arabic`    | Noto Naskh Arabic 2.021    | أ ئ ش ن ه (Persian and Arabic) | 3,316  |
| `nasha-noto-nastaliq-urdu.woff2`       | `Nasha Noto Nastaliq Urdu`   | Noto Nastaliq Urdu 3.009   | ن ش ہ (Urdu)                   | 7,380  |
|                                        |                              |                            | **Total**                      | 13,912 |

**Urdu is set in Nastaliq**, the style Urdu readers expect; Persian and Arabic use Naskh. Nastaliq is the largest file, but trimmed it is still only about 7 KB. Its tall ascenders need a larger line height, which `Meanings.astro` sets for `:lang(ur)`.

The family names carry a `Nasha` prefix so that a visitor's locally installed, full Noto fonts are never confused with our subsets.

## Licence

All four are from the [Noto](https://notofonts.github.io/) project, © The Noto Project Authors, under the **SIL Open Font License 1.1** ([`OFL.txt`](OFL.txt)). The OFL allows subsetting and self-hosting; the copyright and licence records are kept in each file's `name` table. Noto declares no Reserved Font Names.

## Sources

Downloaded on 2026-12-07 from the `google/fonts` repository (`https://raw.githubusercontent.com/google/fonts/main/ofl/...`), which mirrors the upstream releases:

| Source file                                            | Upstream                                          | SHA-256 of the downloaded file                                     |
| ------------------------------------------------------ | ------------------------------------------------- | ------------------------------------------------------------------ |
| `notosans/NotoSans[wdth,wght].ttf`                     | https://github.com/notofonts/latin-greek-cyrillic | `bfb7bb691513f12e734dc346c03a03f784912432d7e3fa8e56efcf906fe86b3d` |
| `notosansdevanagari/NotoSansDevanagari[wdth,wght].ttf` | https://github.com/notofonts/devanagari           | `14ec4af41f27482216d1c2229f417ff9b1425e1babb014e57d1d40d03229853e` |
| `notonaskharabic/NotoNaskhArabic[wght].ttf`            | https://github.com/notofonts/arabic               | `67b5a525a661b607971fbd3f96a81b89d3a768e74534fca84f18ac97e6fab72f` |
| `notonastaliqurdu/NotoNastaliqUrdu[wght].ttf`          | https://github.com/notofonts/nastaliq             | `98a4787f34eb6fde57fb9a1121a8f216301196ab0da98ea110cad581be8abbcd` |

## Rebuilding after the words change

Use [fonttools](https://github.com/fonttools/fonttools) with Brotli in a throwaway virtual environment (`python3 -m venv /tmp/ft && /tmp/ft/bin/pip install fonttools brotli`). For each font, pin the variable axes to one instance, then subset:

```sh
fonttools varLib.instancer NotoSans[wdth,wght].ttf wght=600 wdth=100 -o inst.ttf
pyftsubset inst.ttf --unicodes=U+0061,U+006E,U+0161,U+0430,U+043D,U+0448 \
  --layout-features='*' --name-IDs='*' --name-languages='*' --notdef-outline \
  --no-hinting --desubroutinize --flavor=woff2 \
  --output-file=nasha-noto-sans-cyrillic-latin.woff2
```

The other three are the same, with their own characters from the table above (Naskh and Nastaliq have only a `wght` axis). `--layout-features='*'` keeps the joining and shaping rules that Arabic script and Devanagari need.

Then update `unicode-range` in `src/styles/fonts.css` and the table above. `pnpm test` fails if a word uses a character that its font file or `unicode-range` doesn't cover, or if a `unicode-range` lists a character no word uses (`src/content/meanings.test.ts`).
