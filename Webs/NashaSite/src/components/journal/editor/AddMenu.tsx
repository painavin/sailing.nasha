/*
 * Module Name
 *
 *      AddMenu.tsx
 *
 * Reference
 *
 *      docs/architecture/site/post-editor.md section 6.1
 *
 * Abstract
 *
 *      The toolbar's Add menu, built on the template's dropdown primitive: a
 *      photo uploaded in place (the template's upload block), a photo already
 *      uploaded to this post, and a YouTube video.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import type { ChainedCommands, Editor } from '@tiptap/core';
import { ImagePlusIcon } from '@site/components/tiptap/icons/image-plus-icon';
import { Button } from '@site/components/tiptap/ui-primitive/button';
import {
  DropdownMenu,
  DropdownMenuContent,
  DropdownMenuGroup,
  DropdownMenuItem,
  DropdownMenuTrigger,
} from '@site/components/tiptap/ui-primitive/dropdown-menu';

// TipTap's own table commands; they apply to the table the caret is in.
const TABLE_ITEMS: readonly {
  label: string;
  run: (chain: ChainedCommands | undefined) => void;
}[] = [
  {
    label: 'Table: add a row below',
    run: (chain) => chain?.addRowAfter().run(),
  },
  {
    label: 'Table: add a column after',
    run: (chain) => chain?.addColumnAfter().run(),
  },
  { label: 'Table: delete the row', run: (chain) => chain?.deleteRow().run() },
  {
    label: 'Table: delete the column',
    run: (chain) => chain?.deleteColumn().run(),
  },
  {
    label: 'Table: delete the table',
    run: (chain) => chain?.deleteTable().run(),
  },
];

export interface AddMenuProps {
  editor: Editor | null;
  // How many photos of this post are ready and could be put back into the text.
  uploadedCount: number;
  onUploaded: () => void;
  onVideo: () => void;
}

export function AddMenu({
  editor,
  uploadedCount,
  onUploaded,
  onVideo,
}: AddMenuProps) {
  return (
    <DropdownMenu modal={false}>
      <DropdownMenuTrigger asChild>
        <Button
          type="button"
          variant="ghost"
          data-testid="add-menu"
          aria-label="Add a photo, a video or a table"
          disabled={editor === null}
        >
          <ImagePlusIcon className="tiptap-button-icon" />
          <span className="tiptap-button-text">Add</span>
        </Button>
      </DropdownMenuTrigger>
      <DropdownMenuContent align="start">
        <DropdownMenuGroup>
          <DropdownMenuItem
            onSelect={() => {
              editor?.chain().focus().setImageUploadNode().run();
            }}
          >
            Upload a photo
          </DropdownMenuItem>
          <DropdownMenuItem
            disabled={uploadedCount === 0}
            onSelect={onUploaded}
          >
            A photo already uploaded
            {uploadedCount === 0 ? '' : ` (${String(uploadedCount)})`}
          </DropdownMenuItem>
          <DropdownMenuItem onSelect={onVideo}>
            A YouTube video
          </DropdownMenuItem>
          <DropdownMenuItem
            onSelect={() => {
              editor
                ?.chain()
                .focus()
                .insertTable({ rows: 3, cols: 3, withHeaderRow: true })
                .run();
            }}
          >
            A table
          </DropdownMenuItem>
          {TABLE_ITEMS.map((item) => (
            <DropdownMenuItem
              key={item.label}
              disabled={!editor?.isActive('table')}
              onSelect={() => {
                item.run(editor?.chain().focus());
              }}
            >
              {item.label}
            </DropdownMenuItem>
          ))}
        </DropdownMenuGroup>
      </DropdownMenuContent>
    </DropdownMenu>
  );
}
