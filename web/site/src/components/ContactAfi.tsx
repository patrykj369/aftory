// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// Afi in the bottom-right corner: the eyes follow the pointer, and a click
// stretches a small message window out of Afi. The site has no server, so
// "Send" hands the message to the visitor's own mail program (mailto) with
// the address, subject and text already filled in; nothing is sent from here.
// Afi is only the contact button: no bot answers, no state comes from it.
import { useEffect, useId, useRef, useState } from 'react';
import { Copy, Check, Send, X } from 'lucide-react';
import { AfiFaces, useBlink } from './AfiFigure';
import { onPointer } from '../motion/pointer';
import { startTricks, type Tricks } from './afiTricks';
import type { copy } from '../i18n';
import { CONTACT_EMAIL } from '../links';
import { track } from '../stats';
import { usePage } from '../page';

/** Any "Write to us" button on the page opens this window with this event. */
export const CONTACT_EVENT = 'aftory:contact';
const HINT_KEY = 'aftory-contact-hint';
const HINT_IN = 1200, HINT_FOR = 12000;

// Afi rendered in 3D (render/contact_afi.py, same satin and light as the hero),
// face not rendered: the eyes are drawn live on the body. FACE is the projected
// face centre, +x and +z points from that render, in 0..1 image coordinates;
// they give the affine that lays the canonical face (svg units) on the body.
const FACE = [[0.5, 0.56825], [0.6356, 0.56636], [0.5, 0.43235]] as const;
const FACE_M = (() => {
  const [c, x, z] = FACE;
  const ax = (x[0] - c[0]) / 20, ay = (x[1] - c[1]) / 20, dx = -(z[0] - c[0]) / 20, dy = -(z[1] - c[1]) / 20;
  return `matrix(${ax} ${ay} ${dx} ${dy} ${c[0] - 80 * ax - 82.5 * dx} ${c[1] - 80 * ay - 82.5 * dy})`;
})();

export default function ContactAfi({ t }: { t: (typeof copy)['en'] }) {
  const c = t.contact;
  const IMG = `${usePage().root}contact/`;
  const [open, setOpen] = useState(false);
  const [msg, setMsg] = useState('');
  const [copied, setCopied] = useState(false);
  const [sent, setSent] = useState(false);
  const root = useRef<HTMLDivElement | null>(null);
  const btn = useRef<HTMLButtonElement | null>(null);
  const eyes = useRef<SVGGElement | null>(null);
  const blink = useBlink(true);
  const area = useRef<HTMLTextAreaElement | null>(null);
  const id = useId();
  const jump = useRef<HTMLSpanElement | null>(null);
  const tricks = useRef<Tricks | null>(null);
  const state = useRef({ open: false, away: false });

  // eyes look at the pointer
  useEffect(() => {
    const e = eyes.current, b = btn.current;
    if (!e || !b) return;
    return onPointer((x, y) => {
      const r = b.getBoundingClientRect();
      const dx = ((x + 1) / 2) * window.innerWidth - (r.left + r.width / 2);
      const dy = ((y + 1) / 2) * window.innerHeight - (r.top + r.height * 0.55);
      const d = Math.hypot(dx, dy) || 1;
      const k = Math.min(1, d / 260);
      e.setAttribute('transform', `translate(${((dx / d) * 9 * k).toFixed(2)} ${((dy / d) * 6 * k).toFixed(2)})`);
    });
  }, []);

  // phones: the pinned pictures keep their text at the bottom of the screen, so Afi
  // steps aside while one of them holds the screen
  const [away, setAway] = useState(false);
  useEffect(() => {
    const phone = window.matchMedia('(max-width: 899.98px)');
    let raf = 0;
    const check = () => {
      raf = 0;
      if (!phone.matches) { setAway(false); return; }
      const h = window.innerHeight;
      const held = (el: Element) => { const r = el.getBoundingClientRect(); return r.top <= 1 && r.bottom >= h - 1; };
      setAway(document.documentElement.dataset.stage !== 'still' && [...document.querySelectorAll('.part')].some(held));
    };
    const on = () => { if (!raf) raf = requestAnimationFrame(check); };
    check();
    window.addEventListener('scroll', on, { passive: true });
    phone.addEventListener('change', on);
    return () => { window.removeEventListener('scroll', on); phone.removeEventListener('change', on); if (raf) cancelAnimationFrame(raf); };
  }, []);

  // a speech bubble near the end of the front page, gone after a while. Only the
  // visitor's own click on it, on Afi or on its close button is remembered (until
  // the tab closes), so that it does not come back
  const [hint, setHint] = useState(false);
  const seen = () => { try { sessionStorage.setItem(HINT_KEY, '1'); } catch { /* storage blocked: only this page view */ } };
  useEffect(() => {
    let done = false;
    try { done = sessionStorage.getItem(HINT_KEY) === '1'; } catch { /* storage blocked */ }
    if (done) return;
    // not on arrival: the bubble waits until the reader reaches the questions or the end of
    // the page, where a question is likely, and then shows once
    const spots = ['#faq', '#license', '.finale'].map((s) => document.querySelector(s)).filter(Boolean) as Element[];
    let show = 0;
    const io = new IntersectionObserver((es) => {
      if (!es.some((e) => e.isIntersecting)) return;
      io.disconnect();
      show = window.setTimeout(() => setHint(true), HINT_IN);
    }, { rootMargin: '0px 0px -30% 0px' });
    spots.forEach((el) => io.observe(el));
    return () => { io.disconnect(); window.clearTimeout(show); };
  }, []);
  useEffect(() => {
    if (!hint) return;
    const hide = window.setTimeout(() => setHint(false), HINT_FOR), from = window.scrollY;
    // on a phone it stands over the text: whoever reads on has seen it
    const on = () => { if (window.innerWidth < 900 && Math.abs(window.scrollY - from) > window.innerHeight * 0.35) setHint(false); };
    window.addEventListener('scroll', on, { passive: true });
    return () => { window.clearTimeout(hide); window.removeEventListener('scroll', on); };
  }, [hint]);
  const dropHint = () => { if (hint) { setHint(false); seen(); } };
  const openPanel = () => { dropHint(); setOpen(true); };
  useEffect(() => {
    const on = () => { setHint(false); seen(); setOpen(true); };
    window.addEventListener(CONTACT_EVENT, on);
    return () => window.removeEventListener(CONTACT_EVENT, on);
  }, []);

  useEffect(() => { if (open) track('contact-open'); }, [open]);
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
    track('contact-send');
  };
  const copyAddr = async () => {
    try { track('contact-email'); await navigator.clipboard.writeText(CONTACT_EMAIL); setCopied(true); window.setTimeout(() => setCopied(false), 1800); } catch { /* clipboard blocked: the address stays visible */ }
  };

  // hops and somersaults now and then, while the page is still (afiTricks.ts)
  state.current = { open, away };
  useEffect(() => {
    const j = jump.current, b = btn.current;
    if (!j || !b) return;
    const tr = startTricks(j, b, () => !state.current.open && !state.current.away);
    tricks.current = tr;
    return () => { tr.stop(); tricks.current = null; };
  }, []);
  // a hop to go with the speech bubble
  useEffect(() => { if (hint) tricks.current?.play('hop'); }, [hint]);

  const face = sent ? 'wink' : open || hint ? 'happy' : 'idle';
  const showHint = hint && !open && !away;
  return (
    <div ref={root} className={`cafi${open ? ' is-open' : ''}${away && !open ? ' is-away' : ''}${showHint ? ' is-hint' : ''}`} data-face={face}>
      <div className="cafi__hint" inert={!showHint}>
        <button type="button" className="cafi__hint-t" onClick={openPanel}>{c.hint}</button>
        <button type="button" className="cafi__hint-x" aria-label={c.hintClose} onClick={dropHint}><X size={14} aria-hidden="true" /></button>
      </div>
      <div className="cafi__panel" id={`${id}-p`} role="dialog" aria-modal="false" aria-labelledby={`${id}-t`} inert={!open}>
        <i className="cafi__wave" aria-hidden="true" />
        <i className="cafi__bg" aria-hidden="true" />
        <div className="cafi__in">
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
      </div>
      <button ref={btn} type="button" className="cafi__btn" aria-expanded={open} aria-controls={`${id}-p`} aria-label={open ? c.close : c.open} onClick={() => { dropHint(); setOpen((o) => !o); }}>
        <span className="cafi__jump" ref={jump} aria-hidden="true"><span className="cafi__afi">
          <img src={`${IMG}afi-192.webp`} srcSet={`${IMG}afi-192.webp 192w, ${IMG}afi-320.webp 320w`} sizes="112px" alt="" width={192} height={192} decoding="async" />
          <svg viewBox="0 0 1 1"><g transform={FACE_M}><g ref={blink} className="afig__blink"><g ref={eyes} className="afig__eyes"><AfiFaces /></g></g></g></svg>
        </span></span>
      </button>
    </div>
  );
}
