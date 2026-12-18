/*
 * Module Name
 *
 *      Field.tsx
 *
 * Abstract
 *
 *      Labelled form fields with their errors tied to them (aria-describedby,
 *      aria-invalid).
 *
 * Author
 *
 *      Navin Pai
 *
 */
import type { ReactNode } from 'react';

interface FieldProps {
  id: string;
  label: string;
  error: string | undefined;
  help?: string;
  children: (describedBy: string | undefined, invalid: boolean) => ReactNode;
  className?: string;
}

export function Field({
  id,
  label,
  error,
  help,
  children,
  className = '',
}: FieldProps) {
  const helpId = help === undefined ? null : `${id}-help`;
  const errorId = error === undefined ? null : `${id}-error`;
  const describedBy =
    [helpId, errorId].filter((item) => item !== null).join(' ') || undefined;
  return (
    <div className={`lb-field ${className}`}>
      <label htmlFor={id}>{label}</label>
      {children(describedBy, error !== undefined)}
      {help !== undefined && (
        <p className="lb-help" id={helpId ?? undefined}>
          {help}
        </p>
      )}
      {error !== undefined && (
        <p className="lb-field-err" id={errorId ?? undefined}>
          {error}
        </p>
      )}
    </div>
  );
}

// Focus the first field with an error, so a keyboard or screen reader user
// lands on it.
export function focusFirstError(form: HTMLFormElement | null): void {
  form?.querySelector<HTMLElement>('[aria-invalid="true"]')?.focus();
}
