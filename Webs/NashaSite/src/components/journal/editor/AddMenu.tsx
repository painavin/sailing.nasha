/*
 * Module Name
 *
 *      AddMenu.tsx
 *
 * Reference
 *
 *      docs/architecture/site/post-editor.md section 6.1
 *      docs/architecture/content/post-blocks.md section 5
 *
 * Abstract
 *
 *      The toolbar's Add menu, built on the template's dropdown primitive, in
 *      four labelled sections: Insert (photos, video, page break), Table,
 *      Layout and Fill-in (the layout blocks, block-menu-items.ts). A
 *      sub-menu shows its items inline on a narrow screen. A hint or heading
 *      label is typed in a small popover form, not a browser prompt.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import type { ChainedCommands, Editor } from '@tiptap/core';
import { useState, useSyncExternalStore } from 'react';
import type { SyntheticEvent } from 'react';
import { ImagePlusIcon } from '@site/components/tiptap/icons/image-plus-icon';
import { Button } from '@site/components/tiptap/ui-primitive/button';
import {
  DropdownMenu,
  DropdownMenuContent,
  DropdownMenuGroup,
  DropdownMenuItem,
  DropdownMenuLabel,
  DropdownMenuSeparator,
  DropdownMenuSub,
  DropdownMenuSubContent,
  DropdownMenuSubTrigger,
  DropdownMenuTrigger,
} from '@site/components/tiptap/ui-primitive/dropdown-menu';
import { Input } from '@site/components/tiptap/ui-primitive/input';
import {
  Popover,
  PopoverAnchor,
  PopoverContent,
} from '@site/components/tiptap/ui-primitive/popover';
import {
  FILL_IN_MENU,
  LAYOUT_MENU,
  PAGE_BREAK_ITEM,
  type AskRequest,
  type BlockMenuGroup,
  type BlockMenuItem,
} from './block-menu-items';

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

const NARROW = '(max-width: 640px)';

function subscribeNarrow(onChange: () => void): () => void {
  const query: MediaQueryList = window.matchMedia(NARROW);
  query.addEventListener('change', onChange);
  return () => {
    query.removeEventListener('change', onChange);
  };
}

// A sub-menu cannot fit beside its parent on a phone.
function useNarrow(): boolean {
  return useSyncExternalStore(
    subscribeNarrow,
    () => window.matchMedia(NARROW).matches,
    () => false,
  );
}

interface EntryProps {
  editor: Editor | null;
  label: string;
  disabled: boolean;
  onRun: () => void;
}

function Entry({ label, disabled, onRun }: EntryProps) {
  return (
    <DropdownMenuItem disabled={disabled} onSelect={onRun}>
      {label}
    </DropdownMenuItem>
  );
}

interface SubMenuProps {
  title: string;
  narrow: boolean;
  children: React.ReactNode;
}

function SubMenu({ title, narrow, children }: SubMenuProps) {
  if (narrow) {
    return (
      <DropdownMenuGroup>
        <DropdownMenuLabel inset>{title}</DropdownMenuLabel>
        {children}
      </DropdownMenuGroup>
    );
  }
  return (
    <DropdownMenuSub>
      <DropdownMenuSubTrigger>{title}</DropdownMenuSubTrigger>
      <DropdownMenuSubContent>{children}</DropdownMenuSubContent>
    </DropdownMenuSub>
  );
}

interface BlockGroupsProps {
  editor: Editor | null;
  groups: readonly BlockMenuGroup[];
  narrow: boolean;
  onAsk: (request: AskRequest) => void;
}

function BlockGroups({ editor, groups, narrow, onAsk }: BlockGroupsProps) {
  const entry = (item: BlockMenuItem) => (
    <Entry
      key={item.label}
      editor={editor}
      label={item.label}
      disabled={
        editor === null || (item.enabled !== undefined && !item.enabled(editor))
      }
      onRun={() => {
        if (editor !== null) {
          item.run(editor, onAsk);
        }
      }}
    />
  );
  return groups.map((group) =>
    group.title === null ? (
      group.items.map(entry)
    ) : (
      <SubMenu key={group.title} title={group.title} narrow={narrow}>
        {group.items.map(entry)}
      </SubMenu>
    ),
  );
}

interface AskFormProps {
  request: AskRequest;
  onDone: () => void;
}

function AskForm({ request, onDone }: AskFormProps) {
  const [text, setText] = useState(request.initial);
  const submit = (event: SyntheticEvent): void => {
    event.preventDefault();
    request.apply(text);
    onDone();
  };
  return (
    <form
      onSubmit={submit}
      onKeyDown={(event) => {
        if (event.key === 'Escape') {
          onDone();
        }
      }}
      className="flex w-72 max-w-[calc(100vw-2rem)] flex-col gap-2 rounded-lg border border-line bg-surface p-3 shadow-lg"
    >
      <label className="text-sm font-semibold text-ink">
        {request.question}
        <Input
          autoFocus
          maxLength={60}
          value={text}
          onChange={(event) => {
            setText(event.target.value);
          }}
          className="mt-1"
        />
      </label>
      <div className="flex justify-end gap-2">
        <Button type="button" variant="ghost" onClick={onDone}>
          Cancel
        </Button>
        <Button type="submit" variant="primary">
          Add
        </Button>
      </div>
    </form>
  );
}

export interface AddMenuProps {
  editor: Editor | null;
  // How many photos of this post are ready and could be put back into the text.
  uploadedCount: number;
  onUploaded: () => void;
  onVideo: () => void;
  onPdf: () => void;
}

export function AddMenu({
  editor,
  uploadedCount,
  onUploaded,
  onVideo,
  onPdf,
}: AddMenuProps) {
  const narrow: boolean = useNarrow();
  const [request, setRequest] = useState<AskRequest | null>(null);
  const inTable: boolean = editor?.isActive('table') === true;
  const tableActions = TABLE_ITEMS.map((item) => (
    <Entry
      key={item.label}
      editor={editor}
      label={item.label}
      disabled={!inTable}
      onRun={() => {
        item.run(editor?.chain().focus());
      }}
    />
  ));
  return (
    <Popover
      open={request !== null}
      onOpenChange={(open) => {
        if (!open) {
          setRequest(null);
        }
      }}
    >
      <PopoverAnchor asChild>
        <span className="inline-flex">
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
            <DropdownMenuContent align="start" collisionPadding={8}>
              <DropdownMenuGroup>
                <DropdownMenuLabel>Insert</DropdownMenuLabel>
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
                <DropdownMenuItem onSelect={onPdf}>A PDF</DropdownMenuItem>
                <BlockGroups
                  editor={editor}
                  groups={[{ title: null, items: [PAGE_BREAK_ITEM] }]}
                  narrow={narrow}
                  onAsk={setRequest}
                />
              </DropdownMenuGroup>
              <DropdownMenuSeparator />
              <DropdownMenuGroup>
                <DropdownMenuLabel>Table</DropdownMenuLabel>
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
                <SubMenu title="Table actions" narrow={narrow}>
                  {tableActions}
                </SubMenu>
              </DropdownMenuGroup>
              <DropdownMenuSeparator />
              <DropdownMenuGroup>
                <DropdownMenuLabel>Layout</DropdownMenuLabel>
                <BlockGroups
                  editor={editor}
                  groups={LAYOUT_MENU}
                  narrow={narrow}
                  onAsk={setRequest}
                />
              </DropdownMenuGroup>
              <DropdownMenuSeparator />
              <DropdownMenuGroup>
                <DropdownMenuLabel>Fill-in</DropdownMenuLabel>
                <BlockGroups
                  editor={editor}
                  groups={FILL_IN_MENU}
                  narrow={narrow}
                  onAsk={setRequest}
                />
              </DropdownMenuGroup>
            </DropdownMenuContent>
          </DropdownMenu>
        </span>
      </PopoverAnchor>
      <PopoverContent
        align="start"
        onCloseAutoFocus={(event) => {
          event.preventDefault();
        }}
      >
        {request !== null && (
          <AskForm
            key={request.question}
            request={request}
            onDone={() => {
              setRequest(null);
            }}
          />
        )}
      </PopoverContent>
    </Popover>
  );
}
