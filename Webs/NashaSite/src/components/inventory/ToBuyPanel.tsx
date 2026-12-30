/*
 * Module Name
 *
 *      ToBuyPanel.tsx
 *
 * Reference
 *
 *      docs/architecture/inventory/inventory.md section 7
 *
 * Abstract
 *
 *      The To buy panel: what is short, a Bought button that asks how many,
 *      and Add by hand, which flags an existing item or opens Add item.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import { useEffect, useState, type SubmitEvent } from 'react';
import { FailureNote, Modal } from '../logbook/project/Dialogs';
import { Field } from '../logbook/project/Field';
import { writeFailure } from '../logbook/data/session';
import type { FailureView } from '../logbook/data/forms';
import type { InventoryApi } from './inventory-api';
import { INVENTORY_LIMITS, shortBy, wholeCount } from './inventory-rules';
import type { Spare } from './inventory-types';

interface PanelProps {
  api: InventoryApi;
  items: readonly Spare[];
  canEdit: boolean;
  onBought: (spare: Spare, quantity: number) => Promise<FailureView | null>;
  onFlagged: (spare: Spare) => Promise<FailureView | null>;
  onAddNew: () => void;
}

export function ToBuyPanel(props: PanelProps) {
  const { items, canEdit } = props;
  const [buying, setBuying] = useState<Spare | null>(null);
  const [adding, setAdding] = useState(false);
  return (
    <section className="lb-panel inv-tobuy" aria-labelledby="inv-tobuy-h">
      <div className="lb-panel-head">
        <h2 id="inv-tobuy-h">To buy</h2>
        {canEdit && (
          <button
            type="button"
            className="lb-btn lb-small"
            onClick={() => {
              setAdding(true);
            }}
          >
            Add by hand
          </button>
        )}
      </div>
      {items.length === 0 ? (
        <p className="inv-empty">Nothing to buy.</p>
      ) : (
        <ul className="inv-tobuy-list">
          {items.map((spare) => (
            <li key={spare.id}>
              <span className="inv-tobuy-name">
                {spare.name}
                <span className="lb-help">
                  {spare.toBuy && !spare.low
                    ? 'Flagged by hand'
                    : `${String(shortBy(spare))} short (${String(spare.onHand)} of ${String(spare.minimum)})`}
                </span>
              </span>
              {canEdit && (
                <button
                  type="button"
                  className="lb-btn lb-small"
                  aria-label={`Bought ${spare.name}`}
                  onClick={() => {
                    setBuying(spare);
                  }}
                >
                  Bought
                </button>
              )}
            </li>
          ))}
        </ul>
      )}
      {buying !== null && (
        <BoughtDialog
          spare={buying}
          onBought={props.onBought}
          onClose={() => {
            setBuying(null);
          }}
        />
      )}
      {adding && (
        <AddByHandDialog
          api={props.api}
          canEdit={canEdit}
          onFlagged={props.onFlagged}
          onAddNew={props.onAddNew}
          onClose={() => {
            setAdding(false);
          }}
        />
      )}
    </section>
  );
}

interface BoughtProps {
  spare: Spare;
  onBought: PanelProps['onBought'];
  onClose: () => void;
}

function BoughtDialog({ spare, onBought, onClose }: BoughtProps) {
  const [text, setText] = useState(String(shortBy(spare)));
  const [error, setError] = useState<string | undefined>();
  const [failure, setFailure] = useState<FailureView | null>(null);
  const [busy, setBusy] = useState(false);
  const submit = async (event: SubmitEvent<HTMLFormElement>) => {
    event.preventDefault();
    const quantity = wholeCount(text);
    if (quantity === null || quantity < 1) {
      setError(
        `Enter a whole number from 1 to ${String(INVENTORY_LIMITS.count)}.`,
      );
      return;
    }
    setBusy(true);
    const refused = await onBought(spare, quantity);
    setBusy(false);
    if (refused === null) {
      onClose();
    } else {
      setError(refused.fieldErrors.delta);
      setFailure(refused);
    }
  };
  return (
    <Modal title={`Bought ${spare.name}`} onClose={onClose}>
      <form noValidate className="lb-form" onSubmit={(e) => void submit(e)}>
        <Field id="bought-n" label="How many?" error={error}>
          {(describedBy, invalid) => (
            <input
              id="bought-n"
              type="text"
              inputMode="numeric"
              autoComplete="off"
              value={text}
              aria-invalid={invalid}
              {...(describedBy === undefined
                ? {}
                : { 'aria-describedby': describedBy })}
              onChange={(event) => {
                setText(event.target.value);
              }}
            />
          )}
        </Field>
        <FailureNote failure={failure} />
        <div className="lb-actions">
          <button type="submit" className="lb-btn lb-primary" disabled={busy}>
            {busy ? 'Saving…' : 'Add to stock'}
          </button>
          <button type="button" className="lb-btn" onClick={onClose}>
            Cancel
          </button>
        </div>
      </form>
    </Modal>
  );
}

interface AddByHandProps {
  api: InventoryApi;
  canEdit: boolean;
  onFlagged: PanelProps['onFlagged'];
  onAddNew: () => void;
  onClose: () => void;
}

const NEW_ITEM = '';

// Offers every item, not only the ones the page's view and search show.
function AddByHandDialog(props: AddByHandProps) {
  const { api, canEdit, onFlagged, onAddNew, onClose } = props;
  const [all, setAll] = useState<Spare[] | null>(null);
  const [loadFailure, setLoadFailure] = useState<FailureView | null>(null);
  const [choice, setChoice] = useState('');
  const [failure, setFailure] = useState<FailureView | null>(null);
  const [busy, setBusy] = useState(false);
  useEffect(() => {
    let current = true;
    void api.list('All', '').then((result) => {
      if (!current) {
        return;
      }
      if (result.ok) {
        const open = result.data.items.filter((spare) => !spare.toBuy);
        setAll(open);
        setChoice(open[0]?.id ?? NEW_ITEM);
      } else {
        setLoadFailure(writeFailure(result));
      }
    });
    return () => {
      current = false;
    };
  }, [api]);
  const submit = async (event: SubmitEvent<HTMLFormElement>) => {
    event.preventDefault();
    const spare = all?.find((found) => found.id === choice);
    if (spare === undefined) {
      onClose();
      onAddNew();
      return;
    }
    setBusy(true);
    const refused = await onFlagged(spare);
    setBusy(false);
    if (refused === null) {
      onClose();
    } else {
      setFailure(refused);
    }
  };
  const canAddNew = canEdit;
  const none = all !== null && all.length === 0 && !canAddNew;
  return (
    <Modal title="Add to the To buy list" onClose={onClose}>
      <form noValidate className="lb-form" onSubmit={(e) => void submit(e)}>
        {all === null ? (
          <p role="status">
            {loadFailure === null ? 'Loading the items…' : loadFailure.message}
          </p>
        ) : none ? (
          <p>Every item is already on the list.</p>
        ) : (
          <Field id="byhand-item" label="Item" error={undefined}>
            {() => (
              <select
                id="byhand-item"
                value={choice}
                onChange={(event) => {
                  setChoice(event.target.value);
                }}
              >
                {all.map((spare) => (
                  <option key={spare.id} value={spare.id}>
                    {spare.name}
                  </option>
                ))}
                {canAddNew && <option value={NEW_ITEM}>A new item…</option>}
              </select>
            )}
          </Field>
        )}
        <FailureNote failure={failure} />
        <div className="lb-actions">
          <button
            type="submit"
            className="lb-btn lb-primary"
            disabled={busy || all === null || none}
          >
            {choice === NEW_ITEM ? 'Continue' : 'Add to list'}
          </button>
          <button type="button" className="lb-btn" onClick={onClose}>
            Cancel
          </button>
        </div>
      </form>
    </Modal>
  );
}
