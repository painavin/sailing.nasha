/*
 * Module Name
 *
 *      use-editor.ts
 *
 * Reference
 *
 *      docs/architecture/site/journal-design.md section 5
 *      docs/architecture/content/posts.md section 5.5
 *
 * Abstract
 *
 *      The editor's logic over the queue and the API: edits, autosave of a
 *      Draft or Unpublished post (never of a Published one), publish,
 *      unpublish, delete and the photo upload. Last write wins; calls go one at
 *      a time.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import type { ApiFailure } from '../../logbook/data/logbook-api';
import type { PostMediaResponse, PostResponse, PostState } from '../post-model';
import type { JournalApi } from '../journal-api';
import {
  ADDRESS_TAKEN,
  AUTOSAVE_DELAY_MS,
  autosaves,
  checkAddressName,
  checkForm,
  formOf,
  hasContent,
  LIMITS,
  newForm,
  PDF_TYPE,
  sameForm,
  toRequest,
  type PostForm,
} from './editor-model';
import { SaveQueue } from './save-queue';

export type Status =
  | { kind: 'clean' }
  | { kind: 'dirty' }
  | { kind: 'saving' }
  | { kind: 'saved'; at: string }
  | { kind: 'failed'; message: string }
  | { kind: 'invalid'; message: string; errors: Record<string, string> }
  // The post is not there any more (deleted, or never made).
  | { kind: 'gone'; message: string };

export interface EditorSnapshot {
  postId: string;
  // The server has the post (the first save has happened).
  exists: boolean;
  // The server's state; null for a post not yet made.
  state: PostState | null;
  // A new guide's chosen address (empty: the generated id is used). Fixed once
  // the post exists.
  addressName: string;
  form: PostForm;
  media: PostMediaResponse[];
  status: Status;
  // Something is waiting for or in the queue.
  working: boolean;
  // The last Publish, Publish changes or Unpublish that succeeded; cleared by
  // the next edit or action.
  done: DoneKind | null;
}

export type DoneKind = 'published' | 'changesPublished' | 'unpublished';

export type EditorStart =
  | { mode: 'new'; postId: string; kind: string }
  | { mode: 'open'; post: PostResponse };

export interface UseEditorOptions {
  api: JournalApi;
  start: EditorStart;
  // Called once the post is on the server, so the address can name it.
  onCreated?: (postId: string) => void;
  onGone?: () => void;
}

export interface EditorActions {
  setAddressName: (name: string) => void;
  edit: (patch: Partial<PostForm>) => void;
  publish: () => void;
  unpublish: () => void;
  remove: () => void;
  retry: () => void;
  // The template's upload block calls this for each file: it answers the
  // photo's media id, or throws the reason.
  uploadPhoto: (
    file: File,
    onProgress?: (event: { progress: number }) => void,
    signal?: AbortSignal,
  ) => Promise<string>;
  // The Add menu's "A PDF": answers the media id and the file's name, or
  // throws the reason.
  uploadPdf: (file: File) => Promise<{ mediaId: string; name: string }>;
  // What the screen-reader line says (events only: first save, failures,
  // published, unpublished, deleted).
  announcement: string;
}

function initial(start: EditorStart): EditorSnapshot {
  const base = {
    status: { kind: 'clean' } as Status,
    working: false,
    done: null,
  };
  if (start.mode === 'new') {
    return {
      ...base,
      postId: start.postId,
      exists: false,
      state: null,
      addressName: '',
      form: newForm(start.kind),
      media: [],
    };
  }
  const { post } = start;
  return {
    ...base,
    postId: post.postId,
    exists: true,
    state: post.state,
    addressName: '',
    form: formOf(post),
    media: post.media,
  };
}

// The chosen address counts for a new guide only.
function chosenName(snapshot: EditorSnapshot): string {
  return snapshot.form.kind === 'guide' ? snapshot.addressName.trim() : '';
}

function failureText(failure: ApiFailure): string {
  switch (failure.kind) {
    case 'unauthorized':
      return 'You are signed out. Sign in again, then press Try again.';
    case 'forbidden':
      return 'Your account can’t change posts. Editors and the Owner can.';
    case 'validation':
      return failure.problem?.detail ?? 'The server did not accept the post.';
    default:
      return failure.status === 0
        ? 'The server couldn’t be reached. Check the connection, then press Try again.'
        : `The server answered with an error (HTTP ${String(failure.status)}). Press Try again in a moment.`;
  }
}

function fieldErrors(failure: ApiFailure): Record<string, string> {
  const errors: Record<string, string> = {};
  for (const [field, messages] of Object.entries(
    failure.problem?.errors ?? {},
  )) {
    const first = messages[0];
    if (first !== undefined) {
      errors[field.charAt(0).toLowerCase() + field.slice(1)] = first;
    }
  }
  return errors;
}

export function useEditor(
  options: UseEditorOptions,
): [EditorSnapshot, EditorActions] {
  const { api, start, onCreated, onGone } = options;
  const queue = useMemo(() => new SaveQueue(), []);
  const [view, setView] = useState<EditorSnapshot>(() => initial(start));
  const ref = useRef<EditorSnapshot>(view);
  const [announcement, setAnnouncement] = useState('');
  // A failed Publish is retried as a Publish, not as a draft save.
  const publishFailed = useRef(false);
  const timer = useRef<ReturnType<typeof setTimeout> | null>(null);

  const commit = useCallback((patch: Partial<EditorSnapshot>) => {
    ref.current = { ...ref.current, ...patch };
    setView(ref.current);
  }, []);

  const speak = useCallback((text: string) => {
    setAnnouncement(text);
  }, []);

  // One save of the form as it is when the job runs. True when the server has
  // it.
  const doSave = useCallback(
    async (wanted: PostState, force: boolean): Promise<boolean> => {
      const before = ref.current;
      publishFailed.current = wanted === 'Published';
      if (!before.exists && !force && !hasContent(before.form)) {
        return false;
      }
      const sent = before.form;
      const errors = checkForm(sent, wanted === 'Published');
      const name = before.exists ? '' : chosenName(before);
      const nameError = checkAddressName(name);
      if (nameError !== null) {
        errors.addressName = nameError;
      }
      const firstError = Object.values(errors)[0];
      if (firstError !== undefined) {
        commit({ status: { kind: 'invalid', message: firstError, errors } });
        speak(firstError);
        return false;
      }
      commit({ status: { kind: 'saving' } });
      const create = !before.exists;
      const postId = name === '' ? before.postId : name;
      const result = await api.save(postId, toRequest(sent, wanted, create));
      if (!result.ok) {
        if (create && name !== '' && result.status === 409) {
          commit({
            status: {
              kind: 'invalid',
              message: ADDRESS_TAKEN,
              errors: { addressName: ADDRESS_TAKEN },
            },
          });
          speak(ADDRESS_TAKEN);
        } else if (result.kind === 'validation') {
          const fields = fieldErrors(result);
          const message = failureText(result);
          commit({ status: { kind: 'invalid', message, errors: fields } });
          speak(message);
        } else if (result.kind === 'notFound' && !create) {
          const message =
            'This post is no longer on the server. It may have been deleted.';
          commit({ status: { kind: 'gone', message } });
          speak(message);
        } else {
          const message = failureText(result);
          commit({ status: { kind: 'failed', message } });
          speak(`Not saved. ${message}`);
        }
        return false;
      }
      publishFailed.current = false;
      const post = result.data;
      const changedMeanwhile = !sameForm(ref.current.form, sent);
      commit({
        exists: true,
        postId: post.postId,
        state: post.state,
        media: post.media,
        // A save never loses what was typed while it was on its way.
        ...(changedMeanwhile ? {} : { form: formOf(post) }),
        status: changedMeanwhile
          ? { kind: 'dirty' }
          : {
              kind: 'saved',
              at: new Date().toLocaleTimeString(undefined, {
                timeStyle: 'short',
              }),
            },
      });
      if (create) {
        onCreated?.(post.postId);
        speak('Draft saved.');
      }
      return true;
    },
    [api, commit, onCreated, speak],
  );

  const wantedForSave = (): PostState =>
    ref.current.state === 'Unpublished' ? 'Unpublished' : 'Draft';

  const saveNow = useCallback(() => {
    if (!autosaves(ref.current.state)) {
      return;
    }
    commit({ working: true });
    void queue
      .enqueue('save', async () => {
        await doSave(wantedForSave(), false);
      })
      .then(() => {
        commit({ working: queue.busy });
      });
  }, [commit, doSave, queue]);

  // The timer and the tab-hidden handler call the latest saveNow, and must not
  // be cleared by a re-render.
  const saveNowRef = useRef<() => void>(() => undefined);
  useEffect(() => {
    saveNowRef.current = saveNow;
  }, [saveNow]);

  const edit = useCallback(
    (patch: Partial<PostForm>) => {
      const form = { ...ref.current.form, ...patch };
      const worthSaving =
        autosaves(ref.current.state) &&
        (ref.current.exists || hasContent(form));
      commit({
        form,
        done: null,
        status:
          ref.current.exists || worthSaving
            ? { kind: 'dirty' }
            : { kind: 'clean' },
      });
      if (timer.current !== null) {
        clearTimeout(timer.current);
        timer.current = null;
      }
      if (worthSaving) {
        timer.current = setTimeout(() => {
          timer.current = null;
          saveNowRef.current();
        }, AUTOSAVE_DELAY_MS);
      }
    },
    [commit],
  );

  const setAddressName = useCallback(
    (name: string) => {
      if (ref.current.exists) {
        return;
      }
      const waiting = hasContent(ref.current.form);
      commit({
        addressName: name,
        status: waiting ? { kind: 'dirty' } : { kind: 'clean' },
      });
      if (timer.current !== null) {
        clearTimeout(timer.current);
        timer.current = null;
      }
      if (waiting) {
        timer.current = setTimeout(() => {
          timer.current = null;
          saveNowRef.current();
        }, AUTOSAVE_DELAY_MS);
      }
    },
    [commit],
  );

  // Leaving the tab flushes a waiting autosave (no beforeunload: it would block
  // the back/forward cache).
  useEffect(() => {
    const onHidden = () => {
      if (document.visibilityState === 'hidden' && timer.current !== null) {
        clearTimeout(timer.current);
        timer.current = null;
        saveNowRef.current();
      }
    };
    document.addEventListener('visibilitychange', onHidden);
    return () => {
      document.removeEventListener('visibilitychange', onHidden);
      if (timer.current !== null) {
        clearTimeout(timer.current);
      }
    };
  }, []);

  const run = useCallback(
    (kind: 'publish' | 'other', job: () => Promise<void>) => {
      if (timer.current !== null) {
        clearTimeout(timer.current);
        timer.current = null;
      }
      commit({ working: true, done: null });
      void queue.enqueue(kind, job).then(() => {
        commit({ working: queue.busy });
      });
    },
    [commit, queue],
  );

  const publish = useCallback(() => {
    run('publish', async () => {
      const wasPublished = ref.current.state === 'Published';
      if (await doSave('Published', true)) {
        commit({ done: wasPublished ? 'changesPublished' : 'published' });
      }
    });
  }, [commit, doSave, run]);

  const unpublish = useCallback(() => {
    run('other', async () => {
      if (await doSave('Unpublished', false)) {
        commit({ done: 'unpublished' });
      }
    });
  }, [commit, doSave, run]);

  const remove = useCallback(() => {
    run('other', async () => {
      if (!ref.current.exists) {
        onGone?.();
        return;
      }
      commit({ status: { kind: 'saving' } });
      const result = await api.remove(ref.current.postId);
      if (!result.ok) {
        const message =
          result.status === 409
            ? 'A published post can’t be deleted. Unpublish it first.'
            : failureText(result);
        commit({ status: { kind: 'failed', message } });
        speak(`Not deleted. ${message}`);
        return;
      }
      speak('Post deleted.');
      commit({
        exists: false,
        status: { kind: 'gone', message: 'The post was deleted.' },
      });
      onGone?.();
    });
  }, [api, commit, onGone, run, speak]);

  const retry = useCallback(() => {
    if (ref.current.state === 'Published' || publishFailed.current) {
      publish();
    } else {
      saveNow();
    }
  }, [publish, saveNow]);

  const postExists = (): boolean => ref.current.exists;

  const uploadPhoto = useCallback(
    async (
      file: File,
      onProgress?: (event: { progress: number }) => void,
      signal?: AbortSignal,
    ): Promise<string> => {
      if (ref.current.media.length >= LIMITS.photos) {
        throw new Error(
          `A post can hold ${String(LIMITS.photos)} photos at most.`,
        );
      }
      // The post must exist before a photo can be added to it.
      if (!ref.current.exists) {
        await queue.enqueue('other', async () => {
          await doSave(wantedForSave(), true);
        });
        if (!postExists()) {
          throw new Error(
            'The post could not be saved, so the photo was not added.',
          );
        }
      }
      // Loaded when a photo is added: the image pipeline is not needed to write
      // text (and not to build the page).
      const { uploadPostPhoto } = await import('../../../lib/post-media');
      const outcome = await uploadPostPhoto(file, ref.current.postId, {
        api: api.media,
        onProgress: (fraction) => {
          onProgress?.({ progress: Math.round(fraction * 100) });
        },
        signal,
      });
      if (!outcome.ok) {
        speak(`Photo not added. ${outcome.message}`);
        throw new Error(outcome.message);
      }
      const item: PostMediaResponse = {
        mediaId: outcome.mediaId,
        status: 'Ready',
        fileName: outcome.fileName,
        contentType: 'image/jpeg',
        sizeBytes: outcome.sizeBytes,
        url: outcome.url,
      };
      commit({ media: [...ref.current.media, item] });
      speak('Photo added.');
      return outcome.mediaId;
    },
    [api, commit, doSave, queue, speak],
  );

  const uploadPdf = useCallback(
    async (file: File): Promise<{ mediaId: string; name: string }> => {
      if (ref.current.media.length >= LIMITS.photos) {
        throw new Error(
          `A post can hold ${String(LIMITS.photos)} files at most.`,
        );
      }
      if (!ref.current.exists) {
        await queue.enqueue('other', async () => {
          await doSave(wantedForSave(), true);
        });
        if (!postExists()) {
          throw new Error(
            'The post could not be saved, so the PDF was not added.',
          );
        }
      }
      const { uploadPostPdf } = await import('../../../lib/post-media');
      const outcome = await uploadPostPdf(file, ref.current.postId, {
        api: api.media,
      });
      if (!outcome.ok) {
        speak(`PDF not added. ${outcome.message}`);
        throw new Error(outcome.message);
      }
      const item: PostMediaResponse = {
        mediaId: outcome.mediaId,
        status: 'Ready',
        fileName: outcome.fileName,
        contentType: PDF_TYPE,
        sizeBytes: outcome.sizeBytes,
        url: outcome.url,
      };
      commit({ media: [...ref.current.media, item] });
      speak('PDF added.');
      return { mediaId: outcome.mediaId, name: outcome.fileName };
    },
    [api, commit, doSave, queue, speak],
  );

  return [
    view,
    {
      setAddressName,
      edit,
      publish,
      unpublish,
      remove,
      retry,
      uploadPhoto,
      uploadPdf,
      announcement,
    },
  ];
}
