/*
 * Module Name
 *
 *      simple-editor.tsx
 *
 * Reference
 *
 *      docs/architecture/site/post-editor.md section 5
 *
 * Abstract
 *
 *      Copied from TipTap's Simple Editor template (MIT licence) and adapted as the reference describes.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import { useCallback, useEffect, useRef, useState } from 'react';
import type { Editor } from '@tiptap/core';
import type { ReactNode } from 'react';
import { EditorContent, EditorContext, useEditorState } from '@tiptap/react';

// --- UI Primitives ---
import { Button } from '@site/components/tiptap/ui-primitive/button';
import { Spacer } from '@site/components/tiptap/ui-primitive/spacer';
import {
  Toolbar,
  ToolbarGroup,
  ToolbarSeparator,
} from '@site/components/tiptap/ui-primitive/toolbar';

// --- Tiptap Node ---
import '@site/components/tiptap/node/blockquote-node/blockquote-node.scss';
import '@site/components/tiptap/node/code-block-node/code-block-node.scss';
import '@site/components/tiptap/node/horizontal-rule-node/horizontal-rule-node.scss';
import '@site/components/tiptap/node/list-node/list-node.scss';
import '@site/components/tiptap/node/image-node/image-node.scss';
import '@site/components/tiptap/node/heading-node/heading-node.scss';
import '@site/components/tiptap/node/paragraph-node/paragraph-node.scss';

// --- Tiptap UI ---
import { HeadingDropdownMenu } from '@site/components/tiptap/ui/heading-dropdown-menu';
import { ListDropdownMenu } from '@site/components/tiptap/ui/list-dropdown-menu';
import { BlockquoteButton } from '@site/components/tiptap/ui/blockquote-button';
import { CodeBlockButton } from '@site/components/tiptap/ui/code-block-button';
import {
  ColorHighlightPopover,
  ColorHighlightPopoverContent,
  ColorHighlightPopoverButton,
} from '@site/components/tiptap/ui/color-highlight-popover';
import {
  LinkPopover,
  LinkContent,
  LinkButton,
} from '@site/components/tiptap/ui/link-popover';
import { MarkButton } from '@site/components/tiptap/ui/mark-button';
import { TextAlignButton } from '@site/components/tiptap/ui/text-align-button';
import { UndoRedoButton } from '@site/components/tiptap/ui/undo-redo-button';
import {
  SearchAndReplace,
  SearchAndReplaceButton,
} from '@site/components/tiptap/ui/search-and-replace';

// --- Icons ---
import { ArrowLeftIcon } from '@site/components/tiptap/icons/arrow-left-icon';
import { HighlighterIcon } from '@site/components/tiptap/icons/highlighter-icon';
import { LinkIcon } from '@site/components/tiptap/icons/link-icon';

// --- Hooks ---
import { useIsBreakpoint } from '@site/components/tiptap/hooks/use-is-breakpoint';
import { useWindowSize } from '@site/components/tiptap/hooks/use-window-size';
import { useCursorVisibility } from '@site/components/tiptap/hooks/use-cursor-visibility';

// --- Components ---

// --- Lib ---

// --- Styles ---
import '@site/components/tiptap/templates/simple/simple-editor.scss';

import '@site/styles/_variables.scss';
import '@site/styles/_keyframe-animations.scss';

const SEARCH_AND_REPLACE_SCROLL_OPTIONS: ScrollIntoViewOptions = {
  block: 'center',
};

const MainToolbarContent = ({
  onHighlighterClick,
  onLinkClick,
  onSearchAndReplaceClick,
  isSearchAndReplaceOpen,
  searchAndReplaceButtonRef,
  isMobile,
  addMenu,
  inTitle,
}: {
  onHighlighterClick: () => void;
  onLinkClick: () => void;
  onSearchAndReplaceClick: () => void;
  isSearchAndReplaceOpen: boolean;
  searchAndReplaceButtonRef: React.RefObject<HTMLButtonElement | null>;
  isMobile: boolean;
  addMenu: ReactNode;
  inTitle: boolean;
}) => {
  return (
    <>
      <Spacer />

      <ToolbarGroup>
        <UndoRedoButton action="undo" />
        <UndoRedoButton action="redo" />
      </ToolbarGroup>

      <ToolbarSeparator />

      <ToolbarGroup>
        <HeadingDropdownMenu
          modal={false}
          levels={[1, 2, 3, 4]}
          disabled={inTitle}
        />
        <ListDropdownMenu
          modal={false}
          types={['bulletList', 'orderedList', 'taskList']}
        />
        <BlockquoteButton />
        <CodeBlockButton />
      </ToolbarGroup>

      <ToolbarSeparator />

      <ToolbarGroup>
        <MarkButton type="bold" />
        <MarkButton type="italic" />
        <MarkButton type="strike" />
        <MarkButton type="code" />
        <MarkButton type="underline" />
        {!isMobile ? (
          <ColorHighlightPopover />
        ) : (
          <ColorHighlightPopoverButton onClick={onHighlighterClick} />
        )}
        {!isMobile ? <LinkPopover /> : <LinkButton onClick={onLinkClick} />}
      </ToolbarGroup>

      <ToolbarSeparator />

      <ToolbarGroup>
        <MarkButton type="superscript" />
        <MarkButton type="subscript" />
      </ToolbarGroup>

      <ToolbarSeparator />

      <ToolbarGroup>
        <TextAlignButton align="left" />
        <TextAlignButton align="center" />
        <TextAlignButton align="right" />
        <TextAlignButton align="justify" />
      </ToolbarGroup>

      <ToolbarSeparator />

      <ToolbarGroup>{addMenu}</ToolbarGroup>

      <Spacer />

      {isMobile && <ToolbarSeparator />}

      <ToolbarGroup>
        <SearchAndReplaceButton
          ref={searchAndReplaceButtonRef}
          aria-expanded={isSearchAndReplaceOpen}
          data-active-state={isSearchAndReplaceOpen ? 'on' : 'off'}
          onClick={onSearchAndReplaceClick}
        />
      </ToolbarGroup>
    </>
  );
};

const MobileToolbarContent = ({
  type,
  onBack,
}: {
  type: 'highlighter' | 'link';
  onBack: () => void;
}) => (
  <>
    <ToolbarGroup>
      <Button variant="ghost" onClick={onBack}>
        <ArrowLeftIcon className="tiptap-button-icon" />
        {type === 'highlighter' ? (
          <HighlighterIcon className="tiptap-button-icon" />
        ) : (
          <LinkIcon className="tiptap-button-icon" />
        )}
      </Button>
    </ToolbarGroup>

    <ToolbarSeparator />

    {type === 'highlighter' ? (
      <ColorHighlightPopoverContent />
    ) : (
      <LinkContent />
    )}
  </>
);

export interface SimpleEditorProps {
  // The editor is made by the page (our one shared extension list plus the editor-only helpers).
  editor: Editor | null;
  // The toolbar's Add menu (photo, photo already uploaded, YouTube).
  addMenu: ReactNode;
}

export function SimpleEditor({ editor, addMenu }: SimpleEditorProps) {
  const isMobile = useIsBreakpoint();
  const { height } = useWindowSize();
  const [mobileView, setMobileView] = useState<'main' | 'highlighter' | 'link'>(
    'main',
  );
  const [isSearchAndReplaceOpen, setIsSearchAndReplaceOpen] = useState(false);
  const toolbarRef = useRef<HTMLDivElement>(null);
  const searchAndReplaceButtonRef = useRef<HTMLButtonElement>(null);

  // The first block is the post's title: its type is not changed from the menu.
  const inTitle =
    useEditorState({
      editor,
      selector: ({ editor: current }) =>
        current?.state.selection.$from.index(0) === 0,
    }) ?? false;

  const rect = useCursorVisibility({
    editor,
    overlayHeight: toolbarRef.current?.getBoundingClientRect().height ?? 0,
  });

  useEffect(() => {
    if (!isMobile && mobileView !== 'main') {
      setMobileView('main');
    }
  }, [isMobile, mobileView]);

  const openSearchAndReplace = useCallback(() => {
    setMobileView('main');
    setIsSearchAndReplaceOpen(true);
  }, []);

  const closeSearchAndReplace = useCallback(() => {
    setIsSearchAndReplaceOpen(false);
    searchAndReplaceButtonRef.current?.focus();
  }, []);

  const toggleSearchAndReplace = useCallback(() => {
    if (isSearchAndReplaceOpen) {
      closeSearchAndReplace();
      return;
    }

    openSearchAndReplace();
  }, [closeSearchAndReplace, isSearchAndReplaceOpen, openSearchAndReplace]);

  return (
    <div className="simple-editor-wrapper">
      <EditorContext.Provider value={{ editor }}>
        <Toolbar
          ref={toolbarRef}
          style={{
            ...(isMobile
              ? {
                  bottom: `calc(100% - ${height - rect.y}px)`,
                }
              : {}),
          }}
        >
          {mobileView === 'main' ? (
            <MainToolbarContent
              onHighlighterClick={() => setMobileView('highlighter')}
              onLinkClick={() => setMobileView('link')}
              onSearchAndReplaceClick={toggleSearchAndReplace}
              isSearchAndReplaceOpen={isSearchAndReplaceOpen}
              searchAndReplaceButtonRef={searchAndReplaceButtonRef}
              isMobile={isMobile}
              addMenu={addMenu}
              inTitle={inTitle}
            />
          ) : (
            <MobileToolbarContent
              type={mobileView === 'highlighter' ? 'highlighter' : 'link'}
              onBack={() => setMobileView('main')}
            />
          )}
        </Toolbar>

        <SearchAndReplace
          className="simple-editor-search-and-replace"
          open={isSearchAndReplaceOpen}
          onOpen={openSearchAndReplace}
          onClose={closeSearchAndReplace}
          scrollIntoViewOptions={SEARCH_AND_REPLACE_SCROLL_OPTIONS}
        />

        <EditorContent
          editor={editor}
          role="presentation"
          className="simple-editor-content"
        />
      </EditorContext.Provider>
    </div>
  );
}
