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
 *      form: the few fields first, the rest under More details. Editing shows
 *      the last 10 changes and offers Delete.
 *
 * Author
 *
 *      Navin Pai
 *
 */
import {
  useId,
  useRef,
  useState,
  type ReactNode,
  type SubmitEvent,
} from 'react';
import { ConfirmDialog, FailureNote, Modal } from '../logbook/project/Dialogs';
import { Field, focusFirstError } from '../logbook/project/Field';
import { formatStamp } from '../logbook/data/time';
import { writeFailure } from '../logbook/data/session';
import type { FailureView } from '../logbook/data/forms';
import type { InventoryApi } from './inventory-api';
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
  categories: readonly string[];
  locations: readonly string[];
  timeZone: string;
  // Null to add; a spare to edit.
  spare: Spare | null;
  // "Add by hand" opens the form with the To buy flag set.
  toBuy?: boolean;
  onSaved: (spare: Spare) => void;
  onDeleted: (spareId: string) => void;
  onClose: () => void;
}

export function SpareFormDialog(props: Props) {
  const { api, categories, locations, timeZone, spare, toBuy = false } = props;
  const adding = spare === null;
  const [form, setForm] = useState<Form>(
    spare === null ? emptySpareForm(categories[0] ?? '') : spareFormFrom(spare),
  );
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

  const submit = async (event: SubmitEvent<HTMLFormElement>) => {
    event.preventDefault();
    const found = validateSpare(form, adding);
    setErrors(found);
    if (Object.keys(found).length > 0) {
      setMoreOpen(true);
      setFailure(null);
      requestAnimationFrame(() => {
        focusFirstError(formRef.current);
      });
      return;
    }
    setBusy(true);
    const result =
      spare === null
        ? await api.create(createBodyFrom(form, toBuy))
        : await api.update(spare.id, updateBodyFrom(form));
    setBusy(false);
    if (result.ok) {
      props.onSaved(result.data);
      return;
    }
    const view = writeFailure(result, SPARE_FIELDS);
    setErrors(view.fieldErrors);
    setFailure(view);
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
              help="Write the unit or the supplier here if it matters."
            >
              {(describedBy, invalid) => (
                <textarea
                  rows={3}
                  maxLength={INVENTORY_LIMITS.notes}
                  {...text('notes', describedBy, invalid)}
                />
              )}
            </Field>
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
          </Disclosure>
          {spare !== null && <History spare={spare} timeZone={timeZone} />}
          <FailureNote failure={failure} />
          <div className="lb-actions">
            <button type="submit" className="lb-btn lb-primary" disabled={busy}>
              {busy ? 'Saving…' : adding ? 'Add item' : 'Save changes'}
            </button>
            <button type="button" className="lb-btn" onClick={props.onClose}>
              Cancel
            </button>
            {spare !== null && (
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
  spare: Spare;
  timeZone: string;
  onClose: () => void;
}) {
  const { spare, timeZone } = props;
  const rows: [string, string | null | undefined][] = [
    ['Category', spare.category],
    ['Location', spare.location],
    ['On hand', String(spare.onHand)],
    ['Minimum', String(spare.minimum)],
    ['Part number', spare.partNumber],
    ['Fits', spare.fits],
    ['Notes', spare.notes],
  ];
  return (
    <Modal title={spare.name} onClose={props.onClose}>
      <dl className="inv-details">
        {rows
          .filter(([, value]) => value !== undefined && value !== null)
          .map(([label, value]) => (
            <div key={label}>
              <dt>{label}</dt>
              <dd>{value}</dd>
            </div>
          ))}
      </dl>
      <History spare={spare} timeZone={timeZone} />
      <div className="lb-actions">
        <button type="button" className="lb-btn" onClick={props.onClose}>
          Close
        </button>
      </div>
    </Modal>
  );
}

function History({ spare, timeZone }: { spare: Spare; timeZone: string }) {
  return (
    <section aria-labelledby="sp-history-h">
      <h3 id="sp-history-h" className="inv-history-h">
        Recent changes
      </h3>
      {spare.changes.length === 0 ? (
        <p className="lb-help">No changes yet.</p>
      ) : (
        <ul className="inv-history">
          {spare.changes.slice(0, 10).map((change) => (
            <li key={`${change.at}-${String(change.delta)}`}>
              {formatStamp(change.at, timeZone)}: {changeText(change)}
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
