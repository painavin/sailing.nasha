# SV Nasha: site plumbing (SEO, link previews, security headers, analytics)

> Feature: [Search engines and privacy policy](../../features.md#search-engines-and-privacy-policy), [Domain and email](../../features.md#domain-and-email).
> Last updated: 2026-12-15 (second domain; earlier: 2026-12-09).
> How the public site is found, previewed, cached and protected. The front-end stack is in [tech-stack §3](../tech-stack.md#3-front-end). All paths below are under `Webs/NashaSite/`.

## 1. Canonical addresses

- **Canonical host:** `https://www.sailingnasha.com`.
  - `svnasha.com` and `www.svnasha.com` serve the same pages from the same static web app, and `sailingnasha.com` serves them too: nothing redirects.
  - Every page's canonical link, `og:url` and the sitemap are built from this fixed address, never from the request host, so a page opened on `svnasha.com` still says `https://www.sailingnasha.com/...`.
  - The one copy of this value is `SITE_URL` in `src/lib/seo.ts`; `astro.config.mjs` imports it as `site`.
- **Trailing slashes:**
  - Astro builds `privacy.astro` to `dist/privacy/index.html`.
  - `staticwebapp.config.json` sets `"trailingSlash": "auto"`, so `/privacy` gets a 301 to `/privacy/`.
  - `canonicalUrl()` adds the same slash to any path without a file extension, so the canonical link, `og:url` and the sitemap all agree.
- Query strings and fragments are dropped from canonicals.

## 2. Head tags: `src/components/Seo.astro`

`BaseLayout` renders `<Seo title description image? path? />` inside `<head>`.
Every page gets:

| Tags | Notes |
|---|---|
| `<title>`, `<meta name="description">` | From `title` and `description`. The title is what a screen reader announces first (WCAG 2.4.2); the description is the search-result snippet. |
| `<link rel="canonical">`, `og:url` | From `path`, or the page's own address. The 404 page and every signed-in page get `<meta name="robots" content="noindex">` instead (see below the table). |
| `theme-color` (light and dark) | Set by `BaseLayout`, not `Seo.astro`, to the page backgrounds in [site design](site-design.md). |
| Open Graph and Twitter card | `summary_large_image`. `image` is a site path or an absolute URL. Without it, the default share image is used, with its size and alt text. |
| JSON-LD | **Home page only:** a schema.org `WebSite` whose `about` is the boat (`Vehicle`: Lagoon 42, 2020). `serializeJsonLd()` escapes `<`, so text can't close the script tag. |

The `noindex` rule, in the same order as the table:

- The 404 page gets `noindex` because it's served at whatever address was missing.
- So does every signed-in page (`/account`, `/logbook`, `/documents`, `/admin`: `isSignedInPath()` in `src/lib/seo.ts`), which has nothing to index.

Blog posts will pass their own `image` and `description`.
Logic lives in `src/lib/seo.ts`, tested by `unit/lib/seo.test.ts`; the rendered tags are tested through Astro's container API in `unit/components/Seo.test.ts`.
The built pages are checked as a whole by `dist-tests/built-pages.test.ts` ([dev-setup §4](../../guides/dev-setup.md#4-tests-and-checks)).

**Default share image:** `public/og/default.png` (1200×630, about 25 KB).

- It's drawn as an SVG in `scripts/make-og-image.mjs` (navy-to-indigo gradient, a teal wave, the favicon's sail emblem, "SV Nasha", "Lagoon 42 sailing catamaran", "sailingnasha.com") and rendered with sharp, with no outside service.
- Re-run `node scripts/make-og-image.mjs` from `Webs/NashaSite` after the brand tokens or wordmark change.
- It uses system fonts until Stream B's web fonts exist.

**Sitemap:**

- `@astrojs/sitemap` writes `dist/sitemap-index.xml` and `sitemap-0.xml`.
- `isSitemapPage()` drops the 404 and 500 pages.
- Only public pages are ever built, so nothing private can reach the sitemap.
- `public/robots.txt` allows everything except `/api/` and points at the sitemap.

## 3. Static Web Apps config and the Content Security Policy

`public/staticwebapp.config.json` is copied to the root of `dist/`, which is what the deploy uploads (`app_location: dist`).
It sets:

- **404:** `responseOverrides` rewrites to `/404.html` (built from `src/pages/404.astro`).
- **Caching:**
  - `/_astro/*` (content-hashed file names) is `public, max-age=31536000, immutable`.
  - Everything else, HTML included, is **`no-cache`** (the `globalHeaders` value in `staticwebapp.config.json`): browsers keep a copy but revalidate it on every visit, so a rebuild shows at once.
  - It was `public, max-age=300, must-revalidate` until 2026-12-08, when that broke sign-in:
    - **Static Web Apps sends `globalHeaders` on its own sign-in redirects** (the signed-out 302s from `/account/`, `/admin/`, `/logbook/` and `/.auth/complete`; route-level headers don't reach them).
    - Edge cached one such 302, replayed it after a successful sign-in, Entra signed the user in silently again, and the loop ran until Static Web Apps returned a 500 (trial 2, test 8a).
  - `unit/lib/swa-config.test.ts` fails if the global value ever becomes cacheable again, and `scripts/check-live-auth.sh` checks the live redirects after every publish.
  - Role-gated routes and `/api/*` also say `no-store` at route level.
  - Global headers don't apply to `/api` responses ([configuration: global headers](https://learn.microsoft.com/azure/static-web-apps/configuration#global-headers)), so the API sets its own: per-user answers (`/api/me`, `/api/GetRoles`) send `Cache-Control: no-store` (`Libs/NashaApi/Common/Http/PerUserResponse.cs`).
- **Security headers:**
  - `Strict-Transport-Security` (one year, subdomains, no preload yet).
  - `X-Content-Type-Options: nosniff`.
  - `Referrer-Policy: strict-origin-when-cross-origin`.
  - `Cross-Origin-Opener-Policy: same-origin`.
  - A `Permissions-Policy` that turns off camera, microphone, payment, USB and Topics, and allows geolocation for this site only (`geolocation=(self)`: the zone dialog uses it once to start its map near the browser).
  - Loosen the `Permissions-Policy` per feature only when a page needs one of these.
- **MIME types** for `.avif`, `.webp`, `.woff2` and `.webmanifest`.
- **Role-gated routes**, each `no-store` except the logbook, per [security §1](../common/security.md#1-roles-and-visibility-by-area-and-role):
  - `/admin/settings*` (owner; a 301 to `/admin/`, the old address of the settings page, listed before `/admin*`).
  - `/admin*` (owner).
  - `/account*` (authenticated).
  - `/alerts/*` (crew, lookout, editor, owner): the page Pushover sends a person back to ([alarm delivery](../notify/alarm-delivery.md)); in no tab, not in the sitemap.
  - `/logbook*` (crew, editor, owner; **`private, no-cache`**).
    - Its pages are a static shell with no private data, so they are revalidated on every visit but may be restored from the back/forward cache, and no shared cache keeps them.
    - NashaWeb sends the same for `/logbook`, `SiteFiles.LogbookCacheControl`.
  - `/documents/crew` and `/documents/crew/*` (crew, editor, owner).
  - `/documents*` (editor, owner).

  The first matching rule wins, so the crew folder's two rules come before `/documents*`.
  They are not one `/documents/crew*`, which would also open look-alikes such as `/documents/crew-passports/` to Crew.
  `unit/lib/swa-config.test.ts` checks the roles, the order and that no `/documents/crew*` rule exists.

**The CSP is in two halves, and browsers enforce both:**

1. **Header** (in `staticwebapp.config.json`):
   - `default-src 'self'`.
   - `img-src 'self' data: blob:` plus our media container.
   - `font-src`.
   - `worker-src 'self' blob:` (MapLibre's tile worker).
   - `connect-src` (so `/api` works, plus the media container for uploads).
   - `frame-src https://www.youtube-nocookie.com` (only the click-to-play player on a note's YouTube link).
   - `object-src 'none'`, `base-uri 'self'`, `form-action 'self'`, `frame-ancestors 'none'`, `upgrade-insecure-requests`.
   - It allows `'unsafe-inline'` for scripts and styles, because it can't know the hashes.
2. **Meta tag** (Astro's `security.csp` in `astro.config.mjs`):
   - Astro hashes every inline `<script>` and `<style>` it emits, including the island loader, into a per-page `<meta http-equiv="content-security-policy">`.
   - That narrows scripts and styles to `'self'` plus those exact hashes, so the header's `'unsafe-inline'` doesn't decide for anything after the meta tag.
   - A meta policy only covers what comes after it, and Astro writes it near the end of `<head>`, after the theme boot script; that one script is covered by the header half alone.

Why two halves:

- A header with hard-coded hashes would break whenever Astro or a page changed, and `frame-ancestors` only works in a header.
- The local NashaWeb host serves `dist/` without the Static Web Apps headers, so locally only the meta half applies.

**Rules this places on the front end:**

- No inline `style="…"` attributes in markup (Astro's CSP blocks them); use Tailwind classes. Setting `element.style` from script is fine.
- No third-party scripts, fonts or images.
  - The exceptions are our own private media container `https://svnashastorage.blob.core.windows.net` (`connect-src` and `img-src`, both halves).
  - The other is the YouTube player frame (`frame-src https://www.youtube-nocookie.com`, in both halves), created only after a click.
  - Anything new from another origin needs a deliberate change to both halves.
- Shiki syntax highlighting is off (`markdown.syntaxHighlight: false`) because it uses inline styles.
- Astro doesn't hash `is:inline` scripts.
  - The hashes of the theme boot script and the tab-roles boot script (`rolesBootScript`, `src/lib/roles-cache.ts`) are computed in `astro.config.mjs` from the scripts' text and added through `scriptDirective.hashes`.
  - Any new `is:inline` script needs the same.
  - The tab-roles script sits in the body, right after the tab bar, so unlike the theme script it comes after the meta policy and **needs its hash there**; `dist-tests/site-shell.test.ts` checks it appears once per page and its hash is in the policy.
  - The CSP stays strict: no `'unsafe-inline'` was added to the meta half.

What has been checked:

- On 2026-12-07, by building with a test island: every inline script and style in `dist/*.html` had its hash in the meta policy, and no `style=` attributes were emitted.
- On 2026-12-07 the merged site was also checked in Edge through NashaWeb (meta half only): the boot script's hash is in the policy and the theme applies.
- Not yet checked on Static Web Apps with the header half.
- The meta-half check now runs on every build: `dist-tests/built-pages.test.ts` (`pnpm test:dist`) fails if any inline script or style in `dist/` lacks its hash, or any `style=` attribute appears.

## 4. Visitor analytics: recommendation

**Today the site runs no analytics.**
The options, judged on privacy, cost and staying on Azure only:

| Option | Privacy | Cost | Verdict |
|---|---|---|---|
| **First-party page counts through our own API** | Best: a `sendBeacon` to `/api/pageview` with the path and referrer host only; NashaFn adds to daily per-path counters. No IP, no user agent, no identifiers stored. | Near zero (a few Functions calls and table writes) | **Recommended**, once the API has storage (Phase 2). Fits CSP `connect-src 'self'` with no change. |
| Application Insights browser SDK, cookies disabled, to `svnasha-appi` | No cookies, but it collects much more than page views | Ingestion on the shared Log Analytics budget | **Doesn't work as specified:** the JavaScript SDK can't use Entra sign-in, so with local auth disabled the ingestion is rejected. It would need a second App Insights resource with local auth on, whose public connection string anyone can spam. |
| Cloudflare Web Analytics | Good, no cookies | Free | Not Azure, and needs a third-party script in the CSP |
| Plausible (hosted), or Umami self-hosted | Good | About $9/month, or a container and database on Azure | Outside Azure, or more than the cost target is worth |

Until the first-party counter exists, Static Web Apps' own request metrics in Azure Monitor give overall traffic, but not per page.

## 5. Privacy policy

`src/pages/privacy.astro` is a plain-language draft, marked as a draft in a code comment only.
It covers:

- page views without cookies (no analytics yet)
- hosting logs
- email sign-up and the contact form "when available"
- no ads
- no tracking cookies
- no selling data
- regional-only public location
- the AIS caveat
- photo location removal
- consent for people shown publicly
- deletion on request
- one section for the EU, UK and California

**It contains no email address.**
The contact-form link is a placeholder until the mailbox exists (see [domain-and-email](domain-and-email.md)).
Navin and Shannon review it before launch.
