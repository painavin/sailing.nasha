/*
 * Module Name
 *
 *      editor-model.ts
 *
 * Reference
 *
 *      docs/architecture/site/post-editor.md section 2
 *      docs/architecture/content/posts.md section 9
 *
 * Abstract
 *
 *      The pure rules of the post editor: the form and the request made from
 *      it, the limits and the publish checks done before sending (a heading at
 *      the top, text, a description for every photo), when a post is autosaved.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import { deriveFields, untitledName } from '../post-fields';
import type {
  PostAudience,
  PostKind,
  PostMediaResponse,
  PostResponse,
  PostState,
  PostWriteRequest,
} from '../post-model';

// Copied from the limits table of posts.md, which owns them; the server checks
// them again.
export const LIMITS = { body: 200_000, photos: 100 } as const;

// The largest photo file the browser accepts before it shrinks it for upload
// (the upload is held to the note-photo limit).
export const RAW_PHOTO_MAX_BYTES = 40 * 1024 * 1024;

// How long after the last change a Draft or Unpublished post is saved.
export const AUTOSAVE_DELAY_MS = 2000;

export const KINDS: readonly { id: PostKind; label: string }[] = [
  { id: 'blog', label: 'Blog post' },
  { id: 'journal', label: 'Journal note' },
  { id: 'recipe', label: 'Recipe' },
  { id: 'guide', label: 'Guide' },
];

// A guide's fixed address: lower-case letters and digits, single hyphens
// between them. Copied from posts.md, which owns it; the server checks again.
export const GUIDE_NAME = { min: 3, max: 40 } as const;

const GUIDE_NAME_PATTERN = /^[a-z0-9]+(-[a-z0-9]+)*$/;

export const ADDRESS_NAME_HINT =
  'Lower-case letters, digits and single hyphens, 3 to 40 characters, ' +
  'for example sailing-with-us. It can’t be changed later.';

export function isGuideName(id: string): boolean {
  return (
    id.length >= GUIDE_NAME.min &&
    id.length <= GUIDE_NAME.max &&
    GUIDE_NAME_PATTERN.test(id)
  );
}

// The words under the field for a name that can't be used; null when it is
// empty (a generated id is used) or fine.
export function checkAddressName(name: string): string | null {
  if (name === '') {
    return null;
  }
  if (!GUIDE_NAME_PATTERN.test(name)) {
    return 'Use lower-case letters, digits and single hyphens between them only.';
  }
  return isGuideName(name)
    ? null
    : `The name needs ${String(GUIDE_NAME.min)} to ${String(GUIDE_NAME.max)} characters.`;
}

export const ADDRESS_TAKEN =
  'That address name is already taken. Choose another.';

export interface PostForm {
  kind: string;
  body: string;
  audience: PostAudience;
  coverMediaId: string | null;
}

// A new post is never public by accident: its audience starts at Owner.
export function newForm(kind: string): PostForm {
  return { kind, body: '', audience: 'Owner', coverMediaId: null };
}

export function formOf(post: PostResponse): PostForm {
  return {
    kind: post.kind,
    body: post.body,
    audience: post.audience,
    coverMediaId: post.coverMediaId ?? null,
  };
}

export function kindFromSearch(value: string | null): PostKind | null {
  return KINDS.find((entry) => entry.id === value)?.id ?? null;
}

// The whole post as the Editor holds it; the media list is never sent. `create`
// is true only on the first save.
export function toRequest(
  form: PostForm,
  state: PostState,
  create: boolean,
): PostWriteRequest {
  return {
    kind: form.kind,
    body: form.body,
    audience: form.audience,
    state,
    ...(create ? { create: true } : {}),
    ...(form.coverMediaId === null ? {} : { coverMediaId: form.coverMediaId }),
  };
}

// A post is not created until it has something in it, so an empty page leaves
// nothing behind.
export function hasContent(form: PostForm): boolean {
  return form.body.trim() !== '';
}

// Only Draft and Unpublished posts (and a post not yet made) are autosaved; a
// Published one changes on Publish.
export function autosaves(state: PostState | null): boolean {
  return state === null || state === 'Draft' || state === 'Unpublished';
}

export function canDelete(state: PostState | null): boolean {
  return state === 'Draft' || state === 'Unpublished';
}

export function sameForm(first: PostForm, second: PostForm): boolean {
  return (
    first.kind === second.kind &&
    first.body === second.body &&
    first.audience === second.audience &&
    first.coverMediaId === second.coverMediaId
  );
}

interface DocNode {
  type?: string;
  content?: DocNode[];
}

// Field name to the message under the page; empty when the form can be saved (a
// draft) or published.
export function checkForm(
  form: PostForm,
  forPublish: boolean,
): Record<string, string> {
  const errors: Record<string, string> = {};
  if (form.body.length > LIMITS.body) {
    errors.body = `The text can be ${String(LIMITS.body)} characters at most.`;
  }
  if (!forPublish) {
    return errors;
  }
  if (form.body.trim() === '') {
    errors.body = 'Write some text before publishing.';
  } else if (form.kind !== 'journal' && deriveFields(form.body).title === '') {
    errors.title = 'The post needs a heading at the top.';
  }
  return errors;
}

export const PDF_TYPE = 'application/pdf';

// The photos of the post that are ready, in upload order, for the cover choice
// and the Add menu.
export function readyMedia(
  media: readonly PostMediaResponse[],
): PostMediaResponse[] {
  return media.filter(
    (item) => item.status === 'Ready' && item.contentType !== PDF_TYPE,
  );
}

// What the editor's list calls a post with no title.
export function listTitle(post: PostResponse): string {
  const title = deriveFields(post.body).title;
  return title === '' ? untitledName(post.kind) : title;
}

function withoutLinks(node: unknown): unknown {
  if (typeof node !== 'object' || node === null) {
    return node;
  }
  const copy = { ...(node as Record<string, unknown>) };
  if (
    copy.type === 'image' &&
    typeof copy.attrs === 'object' &&
    copy.attrs !== null
  ) {
    const attrs = { ...(copy.attrs as Record<string, unknown>) };
    delete attrs.src;
    copy.attrs = attrs;
  }
  if (Array.isArray(copy.content)) {
    copy.content = copy.content.map(withoutLinks);
  }
  return copy;
}

function withoutTrailingBlanks(doc: unknown): unknown {
  if (
    typeof doc !== 'object' ||
    doc === null ||
    !Array.isArray((doc as DocNode).content)
  ) {
    return doc;
  }
  const content = [...((doc as DocNode).content ?? [])];
  while (
    content.length > 1 &&
    content[content.length - 1]?.type === 'paragraph' &&
    (content[content.length - 1]?.content ?? []).length === 0
  ) {
    content.pop();
  }
  return { ...(doc as DocNode), content };
}

// The text saved for a document: its JSON without the photo read links (they
// expire; the reader uses the media list) and without the empty paragraphs left
// at the end.
export function bodyOf(json: unknown, isEmpty: boolean): string {
  return isEmpty
    ? ''
    : JSON.stringify(withoutTrailingBlanks(withoutLinks(json)));
}

const WHO_CAN_READ: Record<PostAudience, string> = {
  Public: 'Anyone can read it now.',
  Crew: 'The crew can read it now.',
  Editor: 'Editors can read it now.',
  Owner: 'Only the Owner can read it now.',
};

// The words shown next to the buttons when a Publish, Publish changes or
// Unpublish has succeeded.
export function doneText(
  done: 'published' | 'changesPublished' | 'unpublished',
  audience: PostAudience,
): string {
  switch (done) {
    case 'published':
      return `Published. ${WHO_CAN_READ[audience]}`;
    case 'changesPublished':
      return `Changes published. ${WHO_CAN_READ[audience].replace('read it now', 'read the new version')}`;
    case 'unpublished':
      return 'Unpublished. Only the people allowed to edit can see it.';
  }
}
