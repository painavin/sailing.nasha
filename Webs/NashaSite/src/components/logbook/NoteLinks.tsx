// Links on a note (decision #57): the form's Links section, and the links in the log. Nothing here fetches an address;
// a YouTube link loads its player only after a click.
import { useRef, useState } from 'react';
import { Icon } from './Icons';
import type { Attachment } from './logbook-api';
import {
  LINK_LIMITS,
  checkLinkUrl,
  embedUrl,
  isLinkAttachment,
  linkLabel,
  newLinkRow,
  type LinkRow,
  type LinkRowErrors,
} from './links';

interface EditorProps {
  idPrefix: string;
  rows: readonly LinkRow[];
  errors: Readonly<Record<string, LinkRowErrors>>;
  // The attachment limit, when the rows break it.
  totalError?: string | undefined;
  onChange: (rows: LinkRow[]) => void;
}

export function LinksEditor({ idPrefix, rows, errors, totalError, onChange }: EditorProps) {
  const addRef = useRef<HTMLButtonElement>(null);
  const focusKey = useRef<string | null>(null);
  const update = (key: string, patch: Partial<LinkRow>) => {
    onChange(rows.map((row) => (row.key === key ? { ...row, ...patch } : row)));
  };
  return (
    <fieldset className="lb-links-edit">
      <legend className="lb-f">Links, optional</legend>
      <p className="lb-help" id={`${idPrefix}-help`}>
        Web addresses starting with https://. A YouTube link plays on the page after you press Play.
      </p>
      {rows.map((row, rowIdx) => {
        const rowErrors = errors[row.key];
        const urlId = `${idPrefix}-url-${row.key}`;
        const titleId = `${idPrefix}-title-${row.key}`;
        return (
          <div className="lb-link-row" key={row.key}>
            <div className="lb-field">
              <label htmlFor={urlId}>Link {rowIdx + 1} address</label>
              <input
                id={urlId}
                type="text"
                inputMode="url"
                autoComplete="off"
                spellCheck={false}
                value={row.url}
                ref={(element) => {
                  if (element !== null && focusKey.current === row.key) {
                    focusKey.current = null;
                    element.focus();
                  }
                }}
                aria-invalid={rowErrors?.url !== undefined}
                aria-describedby={rowErrors?.url === undefined ? undefined : `${urlId}-err`}
                onChange={(event) => {
                  update(row.key, { url: event.target.value });
                }}
              />
              {rowErrors?.url !== undefined && (
                <p className="lb-field-err" id={`${urlId}-err`}>
                  {rowErrors.url}
                </p>
              )}
            </div>
            <div className="lb-field">
              <label htmlFor={titleId}>Link {rowIdx + 1} title, optional</label>
              <input
                id={titleId}
                type="text"
                autoComplete="off"
                value={row.title}
                aria-invalid={rowErrors?.title !== undefined}
                aria-describedby={rowErrors?.title === undefined ? undefined : `${titleId}-err`}
                onChange={(event) => {
                  update(row.key, { title: event.target.value });
                }}
              />
              {rowErrors?.title !== undefined && (
                <p className="lb-field-err" id={`${titleId}-err`}>
                  {rowErrors.title}
                </p>
              )}
            </div>
            <button
              type="button"
              className="lb-btn lb-small lb-link-remove"
              onClick={() => {
                onChange(rows.filter((item) => item.key !== row.key));
                addRef.current?.focus();
              }}
            >
              <Icon name="trash" /> Remove<span className="sr-only"> link {rowIdx + 1}</span>
            </button>
          </div>
        );
      })}
      {totalError !== undefined && (
        <p className="lb-field-err" id={`${idPrefix}-total-err`} role="alert">
          {totalError}
        </p>
      )}
      <div>
        <button
          ref={addRef}
          id={`${idPrefix}-add`}
          type="button"
          className="lb-btn lb-small"
          disabled={rows.length >= LINK_LIMITS.perNote}
          onClick={() => {
            const row = newLinkRow();
            focusKey.current = row.key;
            onChange([...rows, row]);
          }}
        >
          <Icon name="plus" /> Add link
        </button>
      </div>
    </fieldset>
  );
}

// The note's links, each an anchor; a YouTube one also gets a Play video control.
export function NoteLinkList({ attachments }: { attachments: readonly Attachment[] }) {
  const links = attachments.filter(isLinkAttachment);
  if (links.length === 0) {
    return null;
  }
  return (
    <ul className="lb-links" aria-label="Links">
      {links.map((item) => (
        <LinkItem key={item.id} item={item} />
      ))}
    </ul>
  );
}

function LinkItem({ item }: { item: Attachment }) {
  const [playing, setPlaying] = useState(false);
  const label = linkLabel(item);
  const address = item.url ?? '';
  // A response is data, not trust: only an address that passes the same check becomes an anchor.
  const safe = checkLinkUrl(address) === null;
  const player =
    item.kind === 'YouTube' && item.videoId !== undefined && item.videoId !== null
      ? embedUrl(item.videoId)
      : null;
  const playerId = `lb-player-${item.id}`;
  return (
    <li className="lb-link">
      <div className="lb-link-line">
        {safe ? (
          <a href={address} target="_blank" rel="noopener noreferrer nofollow">
            {label}
            <span className="sr-only"> (opens in a new tab)</span>
          </a>
        ) : (
          <span>{label}</span>
        )}
        {player !== null && (
          <button
            type="button"
            className="lb-btn lb-small"
            aria-expanded={playing}
            aria-controls={playerId}
            onClick={() => {
              setPlaying(!playing);
            }}
          >
            {playing ? 'Close video' : 'Play video'}
            <span className="sr-only">: {label}</span>
          </button>
        )}
      </div>
      {player !== null && playing && (
        <div className="lb-player" id={playerId}>
          <iframe
            src={player}
            title={`Video: ${label}`}
            allow="autoplay; encrypted-media; picture-in-picture; fullscreen"
            allowFullScreen
            referrerPolicy="strict-origin-when-cross-origin"
            sandbox="allow-scripts allow-same-origin allow-presentation allow-popups allow-popups-to-escape-sandbox"
          />
        </div>
      )}
    </li>
  );
}
