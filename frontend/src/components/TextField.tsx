import { useId, type InputHTMLAttributes } from 'react';

interface Props extends Omit<InputHTMLAttributes<HTMLInputElement>, 'onChange' | 'value'> {
  label: string;
  value: string;
  onChange: (value: string) => void;
  /** Messages from the API for this field (400 VALIDATION_FAILED). */
  errors?: string[];
  hint?: string;
}

// The hint and the errors are outside the <label>, so the field's name stays just the label text;
// they are linked to the input with aria-describedby instead.
export function TextField({ label, value, onChange, errors, hint, ...input }: Props) {
  const id = useId();
  const hasError = !!errors && errors.length > 0;
  const describedBy = hasError ? `${id}-error` : hint ? `${id}-hint` : undefined;
  return (
    <div className="field">
      <label htmlFor={id}>{label}</label>
      <input
        {...input}
        id={id}
        value={value}
        onChange={(e) => onChange(e.target.value)}
        aria-invalid={hasError}
        aria-describedby={describedBy}
      />
      {hint && !hasError && (
        <span id={`${id}-hint`} className="hint muted">
          {hint}
        </span>
      )}
      {hasError && (
        <span id={`${id}-error`} className="field-error">
          {errors.join(' ')}
        </span>
      )}
    </div>
  );
}
