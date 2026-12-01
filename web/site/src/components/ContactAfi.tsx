// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// Afi in the bottom-right corner: the eyes follow the pointer, and a click
// stretches a small message window out of Afi. The site has no server, so
// "Send" hands the message to the visitor's own mail program (mailto) with
// the address, subject and text already filled in; nothing is sent from here.
// Afi is only the contact button: no bot answers, no state comes from it.
import { useEffect, useId, useRef, useState } from 'react';
import { Copy, Check, Send, X } from 'lucide-react';
import AfiFigure from './AfiFigure';
import { onPointer } from '../cinema/director';
import type { copy } from '../i18n';

export const CONTACT_EMAIL = 'contact@patrykjablonski.cloud';

export default function ContactAfi({ t }: { t: (typeof copy)['en'] }) {
  const c = t.contact;
  const [open, setOpen] = useState(false);
  const [msg, setMsg] = useState('');
  const [copied, setCopied] = useState(false);
  const [sent, setSent] = useState(false);
  const root = useRef<HTMLDivElement | null>(null);
  const btn = useRef<HTMLButtonElement | null>(null);
  const eyes = useRef<SVGGElement | null>(null);
  const area = useRef<HTMLTextAreaElement | null>(null);
  const id = useId();

  // eyes look at the pointer (shared, smoothed pointer from the director)
  useEffect(() => {
    const e = eyes.current, b = btn.current;
    if (!e || !b) return;
    return onPointer((x, y) => {
      const r = b.getBoundingClientRect();
      const dx = ((x + 1) / 2) * window.innerWidth - (r.left + r.width / 2);
      const dy = ((y + 1) / 2) * window.innerHeight - (r.top + r.height * 0.52);
      const d = Math.hypot(dx, dy) || 1;
      const k = Math.min(1, d / 260);
      e.style.transform = `translate(${((dx / d) * 9 * k).toFixed(2)}px, ${((dy / d) * 6 * k).toFixed(2)}px)`;
    });
  }, []);

  useEffect(() => {
    if (!open) return;
    // keyboard and mouse users land in the message field; on touch, focus the
    // close button so the on-screen keyboard does not jump up uninvited
    const fine = window.matchMedia('(hover: hover) and (pointer: fine)').matches;
    (fine ? area.current : root.current?.querySelector<HTMLButtonElement>('.cafi__x'))?.focus({ preventScroll: true });
    const key = (e: KeyboardEvent) => { if (e.key === 'Escape') { setOpen(false); btn.current?.focus(); } };
    const out = (e: PointerEvent) => { if (root.current && !root.current.contains(e.target as Node)) setOpen(false); };
    window.addEventListener('keydown', key);
    document.addEventListener('pointerdown', out);
    return () => { window.removeEventListener('keydown', key); document.removeEventListener('pointerdown', out); };
  }, [open]);

  const send = (e: React.FormEvent) => {
    e.preventDefault();
    const body = msg.trim();
    if (!body) { area.current?.focus(); return; }
    window.location.href = `mailto:${CONTACT_EMAIL}?subject=${encodeURIComponent(c.subject)}&body=${encodeURIComponent(body)}`;
    setSent(true);
  };
  const copyAddr = async () => {
    try { await navigator.clipboard.writeText(CONTACT_EMAIL); setCopied(true); window.setTimeout(() => setCopied(false), 1800); } catch { /* clipboard blocked: the address stays visible */ }
  };

  const face = sent ? 'wink' : open ? 'happy' : 'idle';
  return (
    <div ref={root} className={`cafi${open ? ' is-open' : ''}`} data-face={face}>
      <div className="cafi__panel" id={`${id}-p`} role="dialog" aria-modal="false" aria-labelledby={`${id}-t`} inert={!open}>
        <div className="cafi__head">
          <p className="cafi__title" id={`${id}-t`}>{c.title}</p>
          <button type="button" className="cafi__x" aria-label={c.close} onClick={() => { setOpen(false); btn.current?.focus(); }}><X size={18} aria-hidden="true" /></button>
        </div>
        <p className="cafi__lead">{c.lead}</p>
        <form className="cafi__form" onSubmit={send}>
          <label className="sr-only" htmlFor={`${id}-m`}>{c.label}</label>
          <textarea ref={area} id={`${id}-m`} rows={5} value={msg} placeholder={c.placeholder} onChange={(e) => { setMsg(e.target.value); setSent(false); }} />
          <button type="submit" className="btn btn--primary cafi__send" disabled={!msg.trim()}><Send size={16} aria-hidden="true" /> {c.send}</button>
        </form>
        <p className="cafi__note" aria-live="polite">{sent ? c.sent : c.note}</p>
        <div className="cafi__addr">
          <a href={`mailto:${CONTACT_EMAIL}`}>{CONTACT_EMAIL}</a>
          <button type="button" className="cafi__copy" onClick={copyAddr} aria-label={c.copy}>
            {copied ? <Check size={15} aria-hidden="true" /> : <Copy size={15} aria-hidden="true" />}
            <span aria-live="polite">{copied ? c.copied : ''}</span>
          </button>
        </div>
      </div>
      <button ref={btn} type="button" className="cafi__btn" aria-expanded={open} aria-controls={`${id}-p`} aria-label={open ? c.close : c.open} onClick={() => setOpen((o) => !o)}>
        <AfiFigure eyesRef={eyes} shadeId={`${id}-sh`} blink />
      </button>
    </div>
  );
}
