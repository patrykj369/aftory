// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import { useState } from 'react';
import { useI18n } from '../i18n/I18nProvider';

/** Copies plain text for use elsewhere. Nothing is sent or saved; the text goes where the person pastes it. */
export function CopyText({ text, label }: { text: string; label: string }) {
  const { t } = useI18n();
  const [outcome, setOutcome] = useState<{ text: string; ok: boolean } | null>(null);
  const copy = () => {
    const done = (ok: boolean) => setOutcome({ text, ok });
    // The clipboard is missing on a plain http address: say so instead of failing without a word.
    const write = navigator.clipboard?.writeText(text);
    if (!write) return done(false);
    write.then(
      () => done(true),
      () => done(false),
    );
  };
  return (
    <span className="copy-text">
      <button type="button" className="button-quiet" onClick={copy}>
        {label}
      </button>
      <span className="hint" role="status">
        {outcome?.text === text ? t(outcome.ok ? 'copy.done' : 'copy.failed') : ''}
      </span>
    </span>
  );
}
