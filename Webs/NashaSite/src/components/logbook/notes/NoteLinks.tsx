/*
 * Module Name
 *
 *      NoteLinks.tsx
 *
 * Reference
 *
 *      docs/architecture/logbook/photos-and-attachments.md section 3
 *      docs/architecture/logbook/photos-and-attachments.md section 2
 *
 * Abstract
 *
 *      A link on a note, as shown: an anchor that opens a new tab, and for
 *      YouTube a Play video control. Nothing here fetches an address; the
 *      player loads from youtube-nocookie.com only after Play is pressed.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import { useState } from 'react';
import { Icon } from '../project/Icons';
import type { Attachment } from '../data/logbook-api';
import { EditButton } from './AttachmentTextDialog';
import { checkLinkUrl, embedUrl, linkLabel } from './links';

export function NoteLink({
  item,
  onEdit,
}: {
  item: Attachment;
  onEdit?: (() => void) | undefined;
}) {
  const [playing, setPlaying] = useState(false);
  const label = linkLabel(item);
  const address = item.url ?? '';
  // A response is data, not trust: only an address that passes the same check
  // becomes an anchor.
  const safe = checkLinkUrl(address) === null;
  const player =
    item.kind === 'YouTube' &&
    item.videoId !== undefined &&
    item.videoId !== null
      ? embedUrl(item.videoId)
      : null;
  const playerId = `lb-player-${item.id}`;
  return (
    <li className="lb-link">
      <div className="lb-link-line">
        <span className="lb-att-ico" aria-hidden="true">
          <Icon name={player === null ? 'link' : 'play'} />
        </span>
        {safe ? (
          <a href={address} target="_blank" rel="noopener noreferrer nofollow">
            {label}
            <Icon name="external" className="lb-ext" />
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
        {onEdit !== undefined && <EditButton item={item} onClick={onEdit} />}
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
