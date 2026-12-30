// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import { useEffect, useId, useRef, useState, type ReactNode } from 'react';
import { useI18n } from '../i18n/I18nProvider';

/**
 * A button for what cannot be taken back: the first click only asks, in the same place, and says what will be lost
 * (docs/63 §17). Escape or "cancel" leaves everything as it was.
 */
export function ConfirmButton({
  label,
  name,
  question,
  consequence,
  disabled,
  onConfirm,
}: {
  label: string;
  /** The accessible name, when the label alone does not say what it is about. */
  name?: string;
  question: string;
  consequence?: ReactNode;
  disabled?: boolean;
  onConfirm: () => void;
}) {
  const { t } = useI18n();
  const id = useId();
  const [asking, setAsking] = useState(false);
  const cancel = useRef<HTMLButtonElement>(null);
  const opener = useRef<HTMLButtonElement>(null);
  const was = useRef(false);
  useEffect(() => {
    if (asking) cancel.current?.focus();
    else if (was.current) opener.current?.focus();
    was.current = asking;
  }, [asking]);

  if (!asking)
    return (
      <button ref={opener} type="button" className="button-quiet" aria-label={name} disabled={disabled} onClick={() => setAsking(true)}>
        {label}
      </button>
    );
  return (
    <div className="confirm confirm--inline" role="group" aria-labelledby={id} onKeyDown={(e) => e.key === 'Escape' && setAsking(false)}>
      <p id={id}>
        <strong>{question}</strong>
      </p>
      {consequence && <p className="hint">{consequence}</p>}
      <div className="actions-row">
        <button
          type="button"
          className="button-danger"
          disabled={disabled}
          onClick={() => {
            setAsking(false);
            onConfirm();
          }}
        >
          {label}
        </button>
        <button ref={cancel} type="button" className="button-quiet" onClick={() => setAsking(false)}>
          {t('monitoring.cancel')}
        </button>
      </div>
    </div>
  );
}
