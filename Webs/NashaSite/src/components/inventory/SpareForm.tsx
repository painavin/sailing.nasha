/*
 * Module Name
 *
 *      SpareForm.tsx
 *
 * Reference
 *
 *      docs/architecture/inventory/inventory.md section 7
 *
 * Abstract
 *
 *      The Add item and Edit item dialog, in the declutter pattern of the job
 *      form: the few fields first, the rest under More details. A Tool has
 *      no minimum and, for Money readers, a price. The Files area sends the
 *      item's files once the item is saved. Editing shows the last 10 changes
 *      and offers Delete.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import { flushSync } from 'react-dom';
import {
  useEffect,
  useId,
  useRef,
  useState,
  type Dispatch,
  type ReactNode,
  type SubmitEvent,
} from 'react';
import { ConfirmDialog, FailureNote, Modal } from '../logbook/project/Dialogs';
import { Field, focusFirstError } from '../logbook/project/Field';
import { Icon } from '../logbook/project/Icons';
import { formatMoney, plural } from '../logbook/data/model';
import { formatFullDay, formatStamp } from '../logbook/data/time';
import { writeFailure } from '../logbook/data/session';
import type { FailureView } from '../logbook/data/forms';
import type { Settings } from '../logbook/data/logbook-api';
import {
  ATTACHMENTS_PER_NOTE,
  existingItems,
  attachmentsToSend,
  saveProblem,
  validateLinkItems,
  type AttachAction,
  type LinkErrors,
} from '../logbook/attach/attach';
import { runAttachments } from '../logbook/attach/attach-run';
import { useAttachItems } from '../logbook/attach/AttachPanel';
import { mediaLimitsOf } from '../logbook/attach/limits';
import type { InventoryApi } from './inventory-api';
import {
  SpareFilesArea,
  SpareFilesView,
  FILES_PREFIX,
  targetOf,
} from './SpareFiles';
import {
  INVENTORY_LIMITS,
  SPARE_FIELDS,
  changeText,
  createBodyFrom,
  emptySpareForm,
  spareFormFrom,
  updateBodyFrom,
  validateSpare,
  type SpareErrors,
  type SpareForm as Form,
} from './inventory-rules';
import type { Spare } from './inventory-types';

interface Props {
  api: InventoryApi;
  settings: Settings;
  categories: readonly string[];
  locations: readonly string[];
  timeZone: string;
  // Null to add; a spare to edit.
  spare: Spare | null;
  // "Add by hand" opens the form with the To buy flag set.
  toBuy?: boolean;
  onSaved: (spare: Spare) => void;
  onDeleted: (spareId: string) => void;
  // A file was deleted on the server: the list behind is out of date.
  onFilesChanged: () => void;
  onClose: () => void;
}

const kindLabel = (kind: string) => (kind === 'Spare' ? 'Spare' : kind);

function attachSummary(failed: number): FailureView {
  return {
    message: `The item is saved, but ${plural(failed, 'file')} couldn’t be added. Try again, or remove ${failed === 1 ? 'it' : 'them'} and close.`,
    action: 'none',
    fieldErrors: {},
  };
}

// The item's own wording for the per-item limit, in place of the note's.
function linkCheck(items: Parameters<typeof validateLinkItems>[0]): LinkErrors {
  const found = validateLinkItems(items);
  return found.total === undefined
    ? found
    : {
        ...found,
        total: `An item can have at most ${String(ATTACHMENTS_PER_NOTE)} attachments.`,
      };
}

// The form hasn't redrawn yet, so find the field by its id.
function focusLinkError(found: LinkErrors) {
  const [key, row] = Object.entries(found.rows)[0] ?? [];
  const target =
    key === undefined
      ? `${FILES_PREFIX}-button`
      : `${FILES_PREFIX}-${row?.url === undefined ? 'title' : 'url'}-${key}`;
  document.getElementById(target)?.focus();
}

export function SpareFormDialog(props: Props) {
  const { api, settings, categories, locations, timeZone, spare } = props;
  const toBuy = props.toBuy ?? false;
  const adding = spare === null;
  const canSeeMoney = settings.canSeeMoney;
  const [form, setForm] = useState<Form>(
    spare === null
      ? emptySpareForm(categories[0] ?? '')
      : spareFormFrom(spare, timeZone),
  );
  const [items, dispatchItems] = useAttachItems(() =>
    existingItems(spare?.attachments ?? []),
  );
  const latest = useRef(items);
  useEffect(() => {
    latest.current = items;
  });
  const [linkErrors, setLinkErrors] = useState<LinkErrors>({ rows: {} });
  // Set once the item is stored: a second try sends only the files.
  const [saved, setSaved] = useState<Spare | null>(null);
  const [dropping, setDropping] = useState<string | null>(null);
  const attachRef = useRef<HTMLButtonElement>(null);
  const owned = form.kind !== 'Spare';
  const locked = saved !== null;
  const [errors, setErrors] = useState<SpareErrors>({});
  const [failure, setFailure] = useState<FailureView | null>(null);
  const [busy, setBusy] = useState(false);
  const [moreOpen, setMoreOpen] = useState(false);
  const [confirming, setConfirming] = useState(false);
  const formRef = useRef<HTMLFormElement>(null);
  const listId = useId();

  const set = <K extends keyof Form>(key: K, value: Form[K]) => {
    setForm((current) => ({ ...current, [key]: value }));
  };
  const text = (key: keyof Form, describedBy?: string, invalid = false) => ({
    id: `sp-${key}`,
    value: String(form[key]),
    'aria-invalid': invalid,
    ...(describedBy === undefined ? {} : { 'aria-describedby': describedBy }),
    onChange: (event: { target: { value: string } }) => {
      set(key, event.target.value as never);
    },
  });

  const finish = async (stored: Spare) => {
    setBusy(true);
    const failed = await runAttachments({
      target: targetOf(api, stored.id),
      items: latest.current,
      dispatch: dispatchItems,
    });
    setBusy(false);
    if (failed === 0) {
      props.onSaved(stored);
    } else {
      setFailure(attachSummary(failed));
    }
  };

  // A confirmed delete of a file already on the item goes to the server at
  // once; the reducer then forgets the row.
  const listDispatch: Dispatch<AttachAction> = (action) => {
    if (action.type === 'remove') {
      const item = items.find((row) => row.key === action.key);
      if (item?.existing != null) {
        setDropping(item.key);
        return;
      }
    }
    dispatchItems(action);
  };
  const droppingItem = items.find((row) => row.key === dropping);

  const dropFile = async () => {
    const id = droppingItem?.existing?.id;
    if (spare === null || droppingItem === undefined || id === undefined) {
      return;
    }
    setBusy(true);
    const result = await api.deleteAttachment(spare.id, id);
    setBusy(false);
    if (result.ok || result.kind === 'notFound') {
      dispatchItems({ type: 'drop', key: droppingItem.key });
      setDropping(null);
      props.onFilesChanged();
      attachRef.current?.focus();
      return;
    }
    setFailure(writeFailure(result));
  };

  const submit = async (event: SubmitEvent<HTMLFormElement>) => {
    event.preventDefault();
    setFailure(null);
    if (saved !== null) {
      await finish(saved);
      return;
    }
    const found = validateSpare(form, adding, canSeeMoney);
    const foundLinks = linkCheck(items);
    if (Object.keys(found).length > 0) {
      // Focus at once: a late frame would take focus from a field being typed.
      flushSync(() => {
        setErrors(found);
        setLinkErrors(foundLinks);
        setMoreOpen(true);
      });
      focusFirstError(formRef.current);
      return;
    }
    setErrors(found);
    setLinkErrors(foundLinks);
    if (
      foundLinks.total !== undefined ||
      Object.keys(foundLinks.rows).length > 0
    ) {
      focusLinkError(foundLinks);
      return;
    }
    const problem = saveProblem(items);
    if (problem !== null) {
      setFailure({ message: problem.message, action: 'none', fieldErrors: {} });
      attachRef.current?.focus();
      return;
    }
    setBusy(true);
    const options = { timeZone, canSeeMoney };
    const result =
      spare === null
        ? await api.create(createBodyFrom(form, toBuy, options))
        : await api.update(spare.id, updateBodyFrom(form, options));
    if (!result.ok) {
      setBusy(false);
      const view = writeFailure(result, SPARE_FIELDS);
      setErrors(view.fieldErrors);
      setFailure(view);
      return;
    }
    setSaved(result.data);
    if (attachmentsToSend(latest.current).length === 0) {
      setBusy(false);
      props.onSaved(result.data);
      return;
    }
    await finish(result.data);
  };

  const remove = async () => {
    if (spare === null) {
      return;
    }
    setBusy(true);
    const result = await api.remove(spare.id);
    setBusy(false);
    if (result.ok) {
      props.onDeleted(spare.id);
      return;
    }
    setConfirming(false);
    setFailure(writeFailure(result));
  };

  return (
    <>
      <Modal
        title={adding ? 'Add item' : 'Edit item'}
        onClose={props.onClose}
        className="lb-form-dialog"
      >
        <form
          ref={formRef}
          noValidate
          className="lb-form"
          onSubmit={(event) => void submit(event)}
        >
          <fieldset className="lb-form inv-lock" disabled={locked}>
            <fieldset className="lb-seg lb-big inv-kind">
              <legend>Kind</legend>
              {(['Spare', 'Tool', 'Equipment'] as const).map((kind) => (
                <label key={kind}>
                  <input
                    type="radio"
                    name="sp-kind"
                    value={kind}
                    checked={form.kind === kind}
                    onChange={() => {
                      set('kind', kind);
                    }}
                  />
                  {kind}
                </label>
              ))}
            </fieldset>
            <Field id="sp-name" label="Name" error={errors.name}>
              {(describedBy, invalid) => (
                <input
                  type="text"
                  required
                  autoComplete="off"
                  {...text('name', describedBy, invalid)}
                />
              )}
            </Field>
            <div className="lb-form-row">
              <Field id="sp-category" label="Category" error={errors.category}>
                {(describedBy, invalid) => (
                  <select {...text('category', describedBy, invalid)}>
                    {categories.map((category) => (
                      <option key={category} value={category}>
                        {category}
                      </option>
                    ))}
                  </select>
                )}
              </Field>
              <Field id="sp-location" label="Location" error={errors.location}>
                {(describedBy, invalid) => (
                  <>
                    <input
                      type="text"
                      list={listId}
                      autoComplete="off"
                      {...text('location', describedBy, invalid)}
                    />
                    <datalist id={listId}>
                      {locations.map((place) => (
                        <option key={place} value={place} />
                      ))}
                    </datalist>
                  </>
                )}
              </Field>
            </div>
            <div className="lb-form-row">
              {adding && (
                <Field id="sp-onHand" label="On hand" error={errors.onHand}>
                  {(describedBy, invalid) => (
                    <input
                      type="text"
                      inputMode="numeric"
                      autoComplete="off"
                      {...text('onHand', describedBy, invalid)}
                    />
                  )}
                </Field>
              )}
              {!owned && (
                <Field
                  id="sp-minimum"
                  label="Minimum"
                  error={errors.minimum}
                  help="The least that should be aboard; 0 for no minimum."
                >
                  {(describedBy, invalid) => (
                    <input
                      type="text"
                      inputMode="numeric"
                      autoComplete="off"
                      {...text('minimum', describedBy, invalid)}
                    />
                  )}
                </Field>
              )}
            </div>
            <Disclosure
              id="sp-more"
              label="More details"
              open={moreOpen}
              onToggle={setMoreOpen}
            >
              <div className="lb-form-row">
                <Field
                  id="sp-partNumber"
                  label="Part number"
                  error={errors.partNumber}
                >
                  {(describedBy, invalid) => (
                    <input
                      type="text"
                      autoComplete="off"
                      {...text('partNumber', describedBy, invalid)}
                    />
                  )}
                </Field>
                <Field id="sp-fits" label="Fits" error={errors.fits}>
                  {(describedBy, invalid) => (
                    <input
                      type="text"
                      autoComplete="off"
                      {...text('fits', describedBy, invalid)}
                    />
                  )}
                </Field>
              </div>
              <Field
                id="sp-notes"
                label="Notes"
                error={errors.notes}
                help={
                  form.kind === 'Equipment'
                    ? 'Write the serial number, install date, warranty and insured value here.'
                    : 'Write the unit or the supplier here if it matters.'
                }
              >
                {(describedBy, invalid) => (
                  <textarea
                    rows={3}
                    maxLength={INVENTORY_LIMITS.notes}
                    {...text('notes', describedBy, invalid)}
                  />
                )}
              </Field>
              {owned && canSeeMoney && (
                <div className="lb-form-row">
                  <Field
                    id="sp-paid"
                    label="Paid (USD)"
                    error={errors.paid}
                    help="The whole amount paid for the item."
                  >
                    {(describedBy, invalid) => (
                      <input
                        type="text"
                        inputMode="decimal"
                        autoComplete="off"
                        {...text('paid', describedBy, invalid)}
                      />
                    )}
                  </Field>
                  <Field
                    id="sp-purchasedAt"
                    label="Purchase date"
                    error={errors.purchasedAt}
                  >
                    {(describedBy, invalid) => (
                      <input
                        type="date"
                        {...text('purchasedAt', describedBy, invalid)}
                      />
                    )}
                  </Field>
                </div>
              )}
              {!owned && (
                <label className="lb-checkline">
                  <input
                    type="checkbox"
                    checked={form.critical}
                    onChange={(event) => {
                      set('critical', event.target.checked);
                    }}
                  />
                  Critical spare (must never run out)
                </label>
              )}
            </Disclosure>
          </fieldset>
          <SpareFilesArea
            items={items}
            dispatch={listDispatch}
            canSeeMoney={canSeeMoney}
            limits={mediaLimitsOf(settings)}
            linkErrors={linkErrors}
            locked={locked}
            busy={busy}
            attachRef={attachRef}
            onRetry={() => {
              if (saved !== null) {
                void finish(saved);
              }
            }}
          />
          {spare !== null && <History spare={spare} timeZone={timeZone} />}
          <FailureNote failure={failure} />
          <div className="lb-actions">
            <button type="submit" className="lb-btn lb-primary" disabled={busy}>
              {busy
                ? 'Saving…'
                : locked
                  ? 'Try again'
                  : adding
                    ? 'Add item'
                    : 'Save changes'}
            </button>
            <button
              type="button"
              className="lb-btn"
              disabled={busy}
              onClick={() => {
                if (saved === null) {
                  props.onClose();
                } else {
                  props.onSaved(saved);
                }
              }}
            >
              {locked ? 'Close' : 'Cancel'}
            </button>
            {spare !== null && !locked && (
              <button
                type="button"
                className="lb-btn inv-delete"
                onClick={() => {
                  setConfirming(true);
                }}
              >
                Delete
              </button>
            )}
          </div>
        </form>
      </Modal>
      {droppingItem !== undefined && (
        <ConfirmDialog
          title={
            droppingItem.kind === 'link'
              ? 'Delete this link?'
              : 'Delete this file?'
          }
          body={`${droppingItem.kind === 'link' ? droppingItem.url : droppingItem.fileName} is removed from ${spare?.name ?? 'the item'}.`}
          confirmLabel={
            droppingItem.kind === 'link' ? 'Delete link' : 'Delete file'
          }
          busy={busy}
          failure={failure}
          onConfirm={() => void dropFile()}
          onCancel={() => {
            setDropping(null);
            setFailure(null);
          }}
        />
      )}
      {confirming && spare !== null && (
        <ConfirmDialog
          title="Delete this item?"
          body={`${spare.name} is removed from the inventory, with its history.`}
          confirmLabel="Delete item"
          busy={busy}
          failure={failure}
          onConfirm={() => void remove()}
          onCancel={() => {
            setConfirming(false);
          }}
        />
      )}
    </>
  );
}

export function SpareDetailsDialog(props: {
  api: InventoryApi;
  spare: Spare;
  timeZone: string;
  // Only given to Editor and Owner: switches the dialog to the edit form.
  onEdit?: (() => void) | undefined;
  // Given to Editor and Owner: a caption or title was changed.
  onChanged?: ((spare: Spare) => void) | undefined;
  onClose: () => void;
}) {
  const { api, spare, timeZone } = props;
  const owned = spare.kind !== 'Spare';
  const facts: [string, string | null | undefined, boolean?][] = [
    ['On hand', String(spare.onHand)],
    ['Minimum', owned ? null : String(spare.minimum)],
    ['Location', spare.location],
    ['Part number', spare.partNumber],
    ['Fits', spare.fits],
    ['Notes', spare.notes, true],
  ];
  // The server leaves the price and date null for anyone but Money readers.
  const paid =
    spare.paid === undefined || spare.paid === null
      ? null
      : formatMoney(spare.paid, 'USD', 2);
  const purchased =
    spare.purchasedAt === undefined || spare.purchasedAt === null
      ? null
      : formatFullDay(spare.purchasedAt, timeZone);
  const money: [string, string][] = [];
  if (paid !== null) {
    money.push(['Paid', paid]);
  }
  if (purchased !== null) {
    money.push(['Purchased', purchased]);
  }
  return (
    <Modal
      title={spare.name}
      onClose={props.onClose}
      className="lb-form-dialog"
    >
      <p className="inv-tags">
        <span className="inv-kind-tag">{kindLabel(spare.kind ?? 'Spare')}</span>
        {spare.category !== '' && (
          <span className="inv-cat">{spare.category}</span>
        )}
      </p>
      <section className="lb-panel inv-card" aria-labelledby="sp-details-h">
        <div className="lb-panel-head">
          <h3 id="sp-details-h" className="lb-panel-h">
            Details
          </h3>
        </div>
        <dl className="inv-details">
          {facts
            .filter(([, value]) => value !== undefined && value !== null)
            .map(([label, value, wide]) => (
              <div key={label} className={wide === true ? 'inv-wide' : ''}>
                <dt>{label}</dt>
                <dd>{value}</dd>
              </div>
            ))}
        </dl>
      </section>
      {money.length > 0 && (
        <section
          className="lb-panel lb-money inv-card"
          aria-labelledby="sp-money-h"
          data-money="true"
        >
          <div className="lb-panel-head">
            <h3 id="sp-money-h" className="lb-panel-h">
              <Icon name="lock" /> Money
            </h3>
          </div>
          <dl className="inv-details">
            {money.map(([label, value]) => (
              <div key={label}>
                <dt>{label}</dt>
                <dd>{value}</dd>
              </div>
            ))}
          </dl>
        </section>
      )}
      <SpareFilesView
        api={api}
        spare={spare}
        timeZone={timeZone}
        onChanged={props.onChanged}
      />
      <History spare={spare} timeZone={timeZone} />
      <div className="lb-actions">
        {props.onEdit !== undefined && (
          <button
            type="button"
            className="lb-btn lb-primary"
            onClick={props.onEdit}
          >
            <Icon name="pencil" /> Edit
          </button>
        )}
        <button type="button" className="lb-btn" onClick={props.onClose}>
          Close
        </button>
      </div>
    </Modal>
  );
}

function History({ spare, timeZone }: { spare: Spare; timeZone: string }) {
  return (
    <section className="lb-panel inv-card" aria-labelledby="sp-history-h">
      <div className="lb-panel-head">
        <h3 id="sp-history-h" className="lb-panel-h">
          Recent changes
        </h3>
      </div>
      {spare.changes.length === 0 ? (
        <p className="lb-help inv-card-body">No changes yet.</p>
      ) : (
        <ul className="inv-history">
          {spare.changes.slice(0, 10).map((change) => (
            <li key={`${change.at}-${String(change.delta)}`}>
              <span className="inv-change-t">
                {formatStamp(change.at, timeZone)}
              </span>
              <span>{changeText(change)}</span>
            </li>
          ))}
        </ul>
      )}
    </section>
  );
}

interface DisclosureProps {
  id: string;
  label: string;
  open: boolean;
  onToggle: (open: boolean) => void;
  children: ReactNode;
}

// The job form's pattern: a closed group stays in the page (hidden) so its
// fields keep their ids.
function Disclosure({ id, label, open, onToggle, children }: DisclosureProps) {
  return (
    <div className="lb-disclosure">
      <button
        type="button"
        className="lb-linkbtn"
        aria-expanded={open}
        aria-controls={id}
        onClick={() => {
          onToggle(!open);
        }}
      >
        {label}
      </button>
      <div id={id} className="lb-form" hidden={!open}>
        {children}
      </div>
    </div>
  );
}
