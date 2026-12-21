/*
 * Module Name
 *
 *      PostEditor.tsx
 *
 * Reference
 *
 *      docs/architecture/site/post-editor.md section 1
 *      docs/architecture/site/post-editor.md section 6
 *
 * Abstract
 *
 *      The editor of one post: kind, audience and cover above one page, which
 *      is TipTap's Simple Editor template (the first block is the title, photos
 *      upload in place), then the save line, Publish, Unpublish and Delete.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import { FileHandler } from '@tiptap/extension-file-handler';
import { FindAndReplace } from '@tiptap/extension-find-and-replace';
import { Typography } from '@tiptap/extension-typography';
import { Placeholder, Selection } from '@tiptap/extensions';
import type { JSONContent } from '@tiptap/core';
import { useEditor as useTipTap, useEditorState } from '@tiptap/react';
import { useCallback, useEffect, useId, useRef, useState } from 'react';
import { ImageUploadNode } from '@site/components/tiptap/node/image-upload-node/image-upload-node-extension';
import { SimpleEditor } from '@site/components/tiptap/templates/simple/simple-editor';
import { ConfirmPanel } from '../../admin/settings/ConfirmPanel';
import { button, field } from '../../admin/settings/ui';
import { checkLinkUrl, youTubeId } from '../../logbook/notes/links';
import { POST_EXTENSIONS } from '../../../lib/post-extensions';
import type { JournalApi } from '../journal-api';
import { StateChip } from '../PostMeta';
import { parseBody } from '../post-fields';
import type { PostAudience } from '../post-model';
import {
  AUDIENCES,
  AUDIENCE_LABELS,
  AUDIENCE_TO,
  idHref,
} from '../post-format';
import { AddMenu } from './AddMenu';
import {
  ADDRESS_NAME_HINT,
  bodyOf,
  doneText,
  isGuideName,
  KINDS,
  LIMITS,
  RAW_PHOTO_MAX_BYTES,
  readyMedia,
} from './editor-model';
import { SaveStatus } from './SaveStatus';
import { useEditor, type EditorStart } from './use-editor';
import { useEffectiveDark } from './use-effective-dark';

export interface PostEditorProps {
  api: JournalApi;
  start: EditorStart;
}

const NEW_PAGE: JSONContent = {
  type: 'doc',
  content: [{ type: 'heading', attrs: { level: 1 } }, { type: 'paragraph' }],
};

// The saved text is the editor's JSON; an empty or unreadable one starts a new
// page.
function documentOf(body: string): JSONContent {
  return parseBody(body) ?? NEW_PAGE;
}

// A page with no words and nothing but empty headings and paragraphs is not
// worth saving.
function isBlank(doc: JSONContent): boolean {
  return (doc.content ?? []).every(
    (block) =>
      (block.type === 'heading' || block.type === 'paragraph') &&
      (block.content === undefined || block.content.length === 0),
  );
}

export function PostEditor({ api, start }: PostEditorProps) {
  const [snapshot, actions] = useEditor({
    api,
    start,
    onCreated: (postId) => {
      // A reload of the page opens this post.
      window.history.replaceState(
        null,
        '',
        `/journal/edit/?post=${encodeURIComponent(postId)}`,
      );
    },
    onGone: () => {
      window.location.assign('/journal/edit/');
    },
  });
  const { form, state, exists, status, working, done } = snapshot;
  const [pendingAudience, setPendingAudience] = useState<PostAudience | null>(
    null,
  );
  const [confirmDelete, setConfirmDelete] = useState(false);
  const [picking, setPicking] = useState(false);
  const [video, setVideo] = useState<{
    address: string;
    problem: string | null;
  } | null>(null);
  const [dropMessage, setDropMessage] = useState<string | null>(null);
  const ids = {
    kind: useId(),
    audience: useId(),
    address: useId(),
    name: useId(),
  };
  const errors = status.kind === 'invalid' ? status.errors : {};
  const published = state === 'Published';
  const media = readyMedia(snapshot.media);
  useEffectiveDark();

  // The editor is made once; its handlers always call the latest edit and
  // upload.
  const latest = useRef(actions);
  useEffect(() => {
    latest.current = actions;
  }, [actions]);
  const upload = useCallback(
    (
      file: File,
      onProgress?: (event: { progress: number }) => void,
      signal?: AbortSignal,
    ) => latest.current.uploadPhoto(file, onProgress, signal),
    [],
  );
  const tiptap = useTipTap({
    extensions: [
      ...POST_EXTENSIONS,
      Placeholder.configure({
        showOnlyCurrent: false,
        placeholder: ({ editor, node, pos }) => {
          if (pos === 0) {
            return 'Title';
          }
          const { doc } = editor.state;
          return doc.childCount >= 2 && doc.child(1) === node
            ? 'Start writing…'
            : '';
        },
      }),
      Typography,
      Selection,
      FindAndReplace.configure({ searchDebounceMs: 500, injectCSS: false }),
      // The upload handler reads the ref when a file is dropped, never while
      // rendering.
      // eslint-disable-next-line react-hooks/refs
      ImageUploadNode.configure({
        accept: 'image/*',
        maxSize: RAW_PHOTO_MAX_BYTES,
        limit: 10,
        upload,
        onError: (error) => {
          setDropMessage(error.message);
        },
      }),
      FileHandler.configure({
        allowedMimeTypes: [
          'image/jpeg',
          'image/png',
          'image/webp',
          'image/gif',
          'image/heic',
        ],
        onDrop: (editor, files, pos) => {
          void insertDropped(files, pos, (mediaId) => {
            editor
              .chain()
              .insertContentAt(pos, { type: 'image', attrs: { mediaId } })
              .run();
          });
        },
        onPaste: (editor, files) => {
          void insertDropped(files, editor.state.selection.from, (mediaId) => {
            editor
              .chain()
              .insertContent({ type: 'image', attrs: { mediaId } })
              .run();
          });
        },
      }),
    ],
    content: documentOf(form.body),
    immediatelyRender: false,
    // The site's content security policy blocks the style element TipTap would
    // inject; its rules are in simple-editor.scss.
    injectCSS: false,
    editorProps: {
      attributes: {
        autocomplete: 'off',
        'aria-label': 'Text of the post. The first line is its title.',
        class: 'simple-editor post-prose',
      },
    },
    onUpdate: ({ editor }) => {
      const json = editor.getJSON();
      latest.current.edit({ body: isBlank(json) ? '' : bodyOf(json, false) });
    },
  });

  // Files dropped or pasted on the text go one at a time through the same
  // upload as the upload block.
  async function insertDropped(
    files: File[],
    _pos: number,
    insert: (mediaId: string) => void,
  ): Promise<void> {
    setDropMessage(null);
    for (const file of files) {
      try {
        const mediaId = await latest.current.uploadPhoto(file);
        insert(mediaId);
      } catch (error) {
        setDropMessage(
          error instanceof Error ? error.message : 'The photo was not added.',
        );
        return;
      }
    }
  }

  // A photo's read link expires, so the editor shows the link of the media
  // list, never one saved in the text.
  useEffect(() => {
    if (tiptap === null) {
      return;
    }
    const { tr } = tiptap.state;
    tiptap.state.doc.descendants((node, pos) => {
      const url = media.find(
        (item) => item.mediaId === node.attrs.mediaId,
      )?.url;
      if (
        node.type.name === 'image' &&
        url !== undefined &&
        url !== null &&
        node.attrs.src !== url
      ) {
        tr.setNodeMarkup(pos, undefined, { ...node.attrs, src: url });
      }
    });
    if (tr.docChanged) {
      tiptap.view.dispatch(
        tr.setMeta('addToHistory', false).setMeta('preventUpdate', true),
      );
    }
  }, [tiptap, media]);

  const characters =
    useEditorState({
      editor: tiptap,
      // The server's limit counts the saved JSON, so that is what is counted.
      selector: ({ editor }) =>
        editor === null ? 0 : bodyOf(editor.getJSON(), false).length,
    }) ?? 0;

  const putBack = (mediaId: string) => {
    tiptap
      ?.chain()
      .focus()
      .insertContent({ type: 'image', attrs: { mediaId } })
      .run();
    setPicking(false);
  };

  // One PDF: uploaded as it is, then inserted as a file block.
  const addPdf = async (file: File) => {
    setDropMessage(null);
    try {
      const { mediaId, name } = await latest.current.uploadPdf(file);
      tiptap?.chain().focus().insertFile({ mediaId, name }).run();
    } catch (error) {
      setDropMessage(
        error instanceof Error ? error.message : 'The PDF was not added.',
      );
    }
  };

  // The file chooser is made when asked for, so no second file input sits in
  // the page beside the photo upload's.
  const choosePdf = () => {
    const input = document.createElement('input');
    input.type = 'file';
    input.accept = 'application/pdf';
    input.style.display = 'none';
    document.body.append(input);
    const done = () => {
      input.remove();
    };
    input.addEventListener('cancel', done, { once: true });
    input.addEventListener(
      'change',
      () => {
        const file = input.files?.[0];
        done();
        if (file !== undefined) {
          void addPdf(file);
        }
      },
      { once: true },
    );
    input.click();
  };

  const addVideo = () => {
    if (video === null || tiptap === null) {
      return;
    }
    const address = video.address.trim();
    const problem =
      checkLinkUrl(address) ??
      (youTubeId(address) === null ? 'That is not a YouTube address.' : null);
    if (problem !== null) {
      setVideo({ address: video.address, problem });
      return;
    }
    tiptap.chain().focus().setYoutubeVideo({ src: address }).run();
    setVideo(null);
  };

  const chooseAudience = (value: PostAudience) => {
    if (value === 'Public' && form.audience !== 'Public') {
      setPendingAudience('Public');
      return;
    }
    actions.edit({ audience: value });
  };

  const messages = Object.entries(errors).filter(([name]) => name !== 'cover');

  return (
    <div>
      <p className="flex flex-wrap items-center justify-between gap-3">
        <a
          className="font-semibold text-accent underline underline-offset-4"
          href="/journal/edit/"
        >
          <span aria-hidden="true">← </span>All posts
        </a>
        <span className="flex items-center gap-2">
          {state === null ? null : <StateChip state={state} />}
          {published ? (
            <a
              className="font-semibold text-accent underline underline-offset-4"
              href={idHref(snapshot.postId)}
            >
              View the post
            </a>
          ) : null}
        </span>
      </p>
      <h1 className="mt-3 display text-3xl">
        {exists ? 'Edit post' : 'New post'}
      </h1>
      <div className="mt-2">
        <SaveStatus
          status={status}
          state={state}
          exists={exists}
          announcement={actions.announcement}
          onRetry={actions.retry}
        />
      </div>

      <div className="mt-4 grid gap-4 sm:grid-cols-2">
        <div>
          <label htmlFor={ids.kind} className="block text-sm font-semibold">
            Kind
          </label>
          <select
            id={ids.kind}
            className={`${field} mt-1 w-full`}
            value={form.kind}
            disabled={exists && isGuideName(snapshot.postId)}
            onChange={(event) => {
              actions.edit({ kind: event.target.value });
            }}
          >
            {KINDS.map((kind) => (
              <option key={kind.id} value={kind.id}>
                {kind.label}
              </option>
            ))}
          </select>
        </div>
        <div>
          <label htmlFor={ids.audience} className="block text-sm font-semibold">
            Who can read it
          </label>
          <select
            id={ids.audience}
            className={`${field} mt-1 w-full`}
            value={form.audience}
            onChange={(event) => {
              chooseAudience(event.target.value as PostAudience);
            }}
          >
            {AUDIENCES.map((audience) => (
              <option key={audience} value={audience}>
                {AUDIENCE_LABELS[audience]}
              </option>
            ))}
          </select>
        </div>
      </div>
      {!exists && form.kind === 'guide' ? (
        <div className="mt-4">
          <label htmlFor={ids.name} className="block text-sm font-semibold">
            Address name (optional)
          </label>
          <input
            id={ids.name}
            type="text"
            className={`${field} mt-1 w-full`}
            value={snapshot.addressName}
            maxLength={40}
            autoCapitalize="none"
            autoComplete="off"
            spellCheck={false}
            aria-describedby={`${ids.name}-hint`}
            aria-invalid={errors.addressName === undefined ? undefined : true}
            onChange={(event) => {
              actions.setAddressName(event.target.value);
            }}
          />
          <p id={`${ids.name}-hint`} className="mt-1 text-sm text-ink-muted">
            {ADDRESS_NAME_HINT} Leave it empty for a generated address.
          </p>
        </div>
      ) : null}
      {exists && isGuideName(snapshot.postId) ? (
        <p className="mt-4 text-sm text-ink-muted">
          Address name: <code>{snapshot.postId}</code>
        </p>
      ) : null}
      {pendingAudience === null ? null : (
        <ConfirmPanel
          message="Make this post public? Anyone on the internet will be able to read it once it is published."
          confirmLabel="Yes, make it public"
          onConfirm={() => {
            actions.edit({ audience: pendingAudience });
            setPendingAudience(null);
          }}
          onCancel={() => {
            setPendingAudience(null);
          }}
        />
      )}
      {form.audience === 'Public' ? (
        <p className="mt-2 text-sm text-ink-muted">
          Writing where we are now? Posts about a place are published after we
          have left it.
        </p>
      ) : null}

      {media.length === 0 ? null : (
        <fieldset className="mt-4">
          <legend className="text-sm font-semibold">
            Cover photo (the thumbnail in the list)
          </legend>
          <div className="mt-1 flex flex-wrap gap-3">
            <label className="flex items-center gap-2 text-sm">
              <input
                type="radio"
                name="cover"
                checked={form.coverMediaId === null}
                onChange={() => {
                  actions.edit({ coverMediaId: null });
                }}
              />
              None
            </label>
            {media.map((item, mediaIdx) => (
              <label
                key={item.mediaId}
                className="flex items-center gap-2 text-sm"
              >
                <input
                  type="radio"
                  name="cover"
                  checked={form.coverMediaId === item.mediaId}
                  onChange={() => {
                    actions.edit({ coverMediaId: item.mediaId });
                  }}
                />
                {item.url === null ? null : (
                  <img
                    src={item.url}
                    alt=""
                    className="size-10 rounded object-cover"
                  />
                )}
                Photo {mediaIdx + 1}
              </label>
            ))}
          </div>
        </fieldset>
      )}

      <div
        className="mt-4"
        data-invalid={messages.length > 0 ? 'true' : undefined}
      >
        <SimpleEditor
          editor={tiptap}
          addMenu={
            <AddMenu
              editor={tiptap}
              uploadedCount={media.length}
              onUploaded={() => {
                setPicking(true);
              }}
              onVideo={() => {
                setVideo({ address: '', problem: null });
              }}
              onPdf={choosePdf}
            />
          }
        />
      </div>

      <p className="mt-1 text-sm text-ink-muted">
        A PDF is published as it is: it can carry embedded photos with their
        location or names.
      </p>

      <p
        className={`mt-1 text-sm ${characters >= LIMITS.body * 0.9 ? 'font-semibold text-red-800 dark:text-red-300' : 'text-ink-muted'}`}
      >
        {characters.toLocaleString('en-US')} of{' '}
        {LIMITS.body.toLocaleString('en-US')} characters
        {characters >= LIMITS.body * 0.9
          ? '. The page is nearly full: split it into two posts.'
          : ''}
      </p>

      {messages.length === 0 ? null : (
        <div
          role="alert"
          className="mt-2 text-sm font-semibold text-red-800 dark:text-red-300"
        >
          {messages.map(([name, message]) => (
            <p key={name}>{message}</p>
          ))}
        </div>
      )}
      {dropMessage === null ? null : (
        <p
          className="mt-2 font-semibold text-red-800 dark:text-red-300"
          role="alert"
        >
          {dropMessage}
        </p>
      )}
      {video === null ? null : (
        <form
          className="mt-3 flex flex-wrap items-start gap-2"
          aria-label="Add a YouTube video"
          onSubmit={(event) => {
            event.preventDefault();
            addVideo();
          }}
        >
          <div className="grow">
            <label
              htmlFor={ids.address}
              className="block text-sm font-semibold"
            >
              YouTube address
            </label>
            <input
              id={ids.address}
              className={`${field} mt-1 w-full`}
              value={video.address}
              autoFocus
              aria-invalid={video.problem !== null}
              onChange={(event) => {
                setVideo({ address: event.target.value, problem: null });
              }}
            />
            {video.problem === null ? null : (
              <p className="mt-1 text-sm font-semibold text-red-800 dark:text-red-300">
                {video.problem}
              </p>
            )}
          </div>
          <div className="mt-6 flex gap-2">
            <button type="submit" className={button}>
              Add video
            </button>
            <button
              type="button"
              className={button}
              onClick={() => {
                setVideo(null);
              }}
            >
              Cancel
            </button>
          </div>
        </form>
      )}

      {picking ? (
        <fieldset className="mt-3 rounded-xl border border-line bg-surface p-4">
          <legend className="px-1 text-sm font-semibold">
            Put a photo back in the text
          </legend>
          <div className="flex flex-wrap gap-3">
            {media.map((item, mediaIdx) => (
              <button
                key={item.mediaId}
                type="button"
                className="flex items-center gap-2 rounded-lg border border-line p-2 text-sm"
                onClick={() => {
                  putBack(item.mediaId);
                }}
              >
                {item.url === null ? null : (
                  <img
                    src={item.url}
                    alt=""
                    className="size-14 rounded object-cover"
                  />
                )}
                Photo {mediaIdx + 1}
              </button>
            ))}
          </div>
          <button
            type="button"
            className={`${button} mt-3`}
            onClick={() => {
              setPicking(false);
            }}
          >
            Cancel
          </button>
        </fieldset>
      ) : null}

      <div className="mt-6 flex flex-wrap items-center gap-3 border-t border-line pt-4">
        <button
          type="button"
          className={button}
          disabled={working}
          onClick={actions.publish}
        >
          {published
            ? `Publish changes to ${AUDIENCE_TO[form.audience]}`
            : `Publish to ${AUDIENCE_TO[form.audience]}`}
        </button>
        {published ? (
          <button
            type="button"
            className={button}
            disabled={working}
            onClick={actions.unpublish}
          >
            Unpublish
          </button>
        ) : null}
        {exists || form.body !== '' ? (
          <button
            type="button"
            className={button}
            disabled={working || published}
            aria-describedby={published ? 'delete-hint' : undefined}
            onClick={() => {
              setConfirmDelete(true);
            }}
          >
            Delete
          </button>
        ) : null}
        {published ? (
          <span id="delete-hint" className="text-sm text-ink-muted">
            Unpublish it before deleting.
          </span>
        ) : null}
      </div>
      <div role="status" aria-live="polite" className="mt-3">
        {done === null ? null : (
          <p className="rounded-lg border-2 border-ink px-4 py-3 font-semibold text-ink">
            <span aria-hidden="true">✓ </span>
            {doneText(done, form.audience)}
            {done === 'unpublished' ? null : (
              <>
                {' '}
                <a
                  className="text-accent underline underline-offset-4"
                  href={idHref(snapshot.postId)}
                >
                  Open the post
                </a>
              </>
            )}
          </p>
        )}
      </div>
      {confirmDelete ? (
        <ConfirmPanel
          message="Delete this post and its photos? This cannot be undone."
          confirmLabel="Delete the post"
          onConfirm={() => {
            setConfirmDelete(false);
            actions.remove();
          }}
          onCancel={() => {
            setConfirmDelete(false);
          }}
        />
      ) : null}
    </div>
  );
}
