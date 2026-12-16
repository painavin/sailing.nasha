# TipTap switch: what changes for the posts built so far

> Feature: [Blog and journal](../../features.md#blog-and-journal).
> Last updated: 2026-12-16. A summary for Navin of the change from a Markdown body to TipTap's JSON document. The design is [posts](posts.md) (sections 1, 3, 5.1 to 5.3, 6, 7, 9, 10 and 11); each document below ends with a "Code changes this requires" list: [post API, section 13](post-api.md#13-code-changes-this-requires), [post storage, section 11](post-storage.md#11-code-changes-this-requires), [post media, section 10](post-media.md#10-code-changes-this-requires), [journal pages, section 14](../site/journal-design.md#14-code-changes-this-requires). **Status 2026-12-16:** built on branch `agent/posts-tiptap`: the server part (post API section 13, post storage section 11) and the site part (journal pages section 14: `post-extensions.ts`, `post-text.ts`, `PostBody.tsx` with TipTap's static renderer, `PostToolbar.tsx`, `PhotoDialog.tsx`, the reworked editor, no preview pane). The reader's measured cost is in [journal pages, section 13](../site/journal-design.md#13-what-the-reader-page-costs).

## 1. The idea

The body is TipTap's JSON document, **kept as one text string that the server stores and returns without parsing, validating or looking inside**. The server has no Markdown, JSON or HTML handling of the body at all.

```mermaid
flowchart LR
    E["TipTap editor"] -- "getJSON, as text" --> API["PUT post: body = one string"]
    API -- "stored as it is" --> DB["Cosmos content container"]
    DB -- "returned as it is, with the media list" --> R["Reader's page"]
    R -- "swap the read link into each image node, generateHTML" --> P["The page"]
```

## 2. What stays

- The five routes, the three states, the audience rules, the cursor, last write wins, the store, the slug, the audit actions, the media list that the server owns, and routes 4 and 5 with the 100-photo limit.
- The upload helper `uploadPostPhoto` and the photo pipeline (location and metadata stripped in the browser).
- The wire format (numbers for enums) and `post-model.ts` on the site.

## 3. What changes

| Before (Markdown) | After (TipTap) |
|---|---|
| Body is Markdown; the browser parses it with `markdown-it` | Body is TipTap JSON text; readers use `generateHTML` from the editor's own extension list |
| `![alt](media:ID "caption")`, checked by a pattern on the server | An image node holding `mediaId`, holding `mediaId` (and TipTap's own `alt`, `title`, `width`, `height`); the editor offers only `Ready` photos |
| A YouTube address on its own line, drawn as a Play button | TipTap's standard YouTube node; no record of its own |
| Publish checks: title, body, photos exist and are `Ready`, alt text, pattern | Title for kinds that need one, body not empty, cover `Ready` if set, audience in range, body size |
| Photos nothing refers to are removed at publish | Nothing is removed until the post is deleted (the blob prefix goes with it) |
| Preview pane | None: the editor looks like the page |
| Body limit 100,000 characters; request cap 512 KB | Body limit 200,000 characters; request cap 1.5 MB |

## 4. What is deleted

`lib/markdown.ts`, `lib/markdown-rules.ts`, `MarkdownView.tsx`, `YouTubeEmbed.tsx`, the Markdown tests, the `markdown-it` dependency, `PostRules.Unreferenced`, the image pattern and the alt-text and caption checks of `PostRules.Publish.cs`, the photo-removal code after a save in `ContentApi.Posts.cs`, and the preview pane and `AltTextPanel.tsx` of the editor.

## 5. The contract changes (comments and limits only)

- `Libs/NashaLib/Content/Post.cs`, header Abstract (lines 14 to 16): the text is no longer "Markdown, never stored as HTML" but the editor's JSON kept as one text string, the server never parsing it; the image nodes refer to the photos by media id.
- `Libs/NashaApi/Content/ContentContracts.cs`, line 77 (the comment above `PostResponse`): the body is the editor's JSON document as one text string that the server never parses.
- No record, property, route or type changes: **the generated client does not change**.
- The limits are not in the contract: `PostRules.MaxBodyLength` 100,000 to 200,000 and `ContentApi.MaxRequestBytes` 512 KB to 1.5 MB are code ([post API, section 13](post-api.md#13-code-changes-this-requires)); the owner of the values is [posts, section 9](posts.md#9-limits-this-document-owns-them).

## 6. The packages (candidates, versions unchecked)

`@tiptap/react`, `@tiptap/pm`, `@tiptap/starter-kit`, `@tiptap/extension-image`, `@tiptap/extension-youtube`, `@tiptap/extension-link`, `@tiptap/html`. The npm registry answers 401 from the agent sandbox, so the names and the current versions are **not checked**; the builder pins exact versions in a shell with registry access and runs `pnpm audit`. `markdown-it` is removed. The previous agent's hand-pinned `markdown-it` entry in `pnpm-lock.yaml` goes with it.

## 7. Open questions (answered 2026-12-16 by the defaults: static renderer to React elements, no-cookie YouTube with the player loading on page view (to note on the privacy page), Image extended with `mediaId` only, 200,000 characters)

1. **The reader bundle.** TipTap's schema must run in every reader's browser for `generateHTML`. The size is unknown and must be **measured** (`pnpm build`, the chunk sizes of `/journal/` and `/journal/post/`, [journal pages, section 13](../site/journal-design.md#13-what-the-reader-page-costs)). If it is heavy, the choice is Navin's.
2. **`dangerouslySetInnerHTML`.** `generateHTML` returns an HTML string, and the site has a rule and a test that forbid `dangerouslySetInnerHTML`. Options: one named exception in `PostBody.tsx` (the string comes from the schema, which escapes text), or TipTap's static renderer to React elements (not `generateHTML`, so not what was decided).
3. **YouTube loads on page view.** The Markdown design loaded nothing from YouTube until Play was pressed; the standard YouTube node writes the player into the page. The extension has a no-cookie option; whether to accept the load or wrap the node needs a decision.
4. **"Standard extensions only" versus the photo node.** The standard Image extension has `src`, `alt` and `title`, not `mediaId` or `caption`. It needs one small `extend()` adding those attributes, and the reader sets `src` from the media list. Is that still "standard"?
5. **Document size (answered 2026-12-16).** The limit is 200,000 characters, not 300,000. `StorageJson` allows relaxed escaping (non-ASCII stays UTF-8), so the worst case is a control character at six bytes: 1.2 MB, safely under Cosmos's 2 MB; `PostDocumentFacts` proves it.
6. **Published posts written before the switch** (none exist outside tests and the demo database) would hold Markdown that TipTap cannot read as a document. Rebuild the data, as Navin does at each major decision.
