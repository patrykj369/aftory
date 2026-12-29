// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// Asks once whether visits may be counted (docs/109). The page can be used without
// answering, focus stays where it is on arrival, and both answers look the same and
// take one click. ConsentButton in the footer opens it again.
import { useEffect, useRef } from 'react';
import { X } from 'lucide-react';
import type { Copy } from '../i18n';
import { usePage } from '../page';
import { beginStats, choose, closeConsent, HAS_STATS, openConsent, useConsent } from '../stats';

export default function Consent({ t }: { t: Copy }) {
  const c = t.consent;
  const { to } = usePage();
  const { choice, open } = useConsent();
  const box = useRef<HTMLElement | null>(null);
  useEffect(beginStats, []);
  // opened by the visitor: the keyboard goes there, and Escape or the cross leaves the answer as it was
  const again = open && choice !== null;
  useEffect(() => {
    if (!again) return;
    const from = document.activeElement as HTMLElement | null;
    box.current?.focus();
    const key = (e: KeyboardEvent) => { if (e.key === 'Escape') closeConsent(); };
    window.addEventListener('keydown', key);
    return () => { window.removeEventListener('keydown', key); from?.focus({ preventScroll: true }); };
  }, [again]);
  if (!open) return null;
  return (
    <section className={`consent${again ? ' is-again' : ''}`} ref={box} tabIndex={-1} aria-labelledby="consent-t">
      <div className="consent__head">
        <h2 id="consent-t">{c.title}</h2>
        {again && <button type="button" className="cafi__x" aria-label={t.contact.close} onClick={closeConsent}><X size={18} aria-hidden="true" /></button>}
      </div>
      <p>{c.body} <a href={to('privacy')}>{c.more}</a></p>
      {again && <p className="consent__now">{choice === 'yes' ? c.nowYes : c.nowNo}</p>}
      <div className="consent__go">
        <button type="button" className="btn btn--line" onClick={() => choose('no')}>{c.no}</button>
        <button type="button" className="btn btn--line" onClick={() => choose('yes')}>{c.yes}</button>
      </div>
    </section>
  );
}

export function ConsentButton({ t }: { t: Copy }) {
  return HAS_STATS ? <button type="button" className="linklike" onClick={openConsent}>{t.consent.change}</button> : null;
}
