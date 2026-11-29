// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// Afi keeps watch over the release: it peeks over the top edge of the product
// window, wakes up after the page loads, follows the cursor with its eyes and
// now and then ducks behind the window to pop up somewhere else.
//
// Brand rules (docs/13): canonical Peak silhouette from assets/afi.svg, faces
// from assets/mascot/*, only blinking, light tilt and bounce. Afi never
// reflects a security state; its moods react to the visitor, not to data.
// Motion: transforms only (Web Animations API), nothing runs with
// prefers-reduced-motion, and the loop stops while the hero is off screen.
import { useEffect, useRef, useState } from 'react';
import afiRaw from '../../../../assets/afi.svg?raw';
import { useReducedMotion } from '../hooks/motion';

const BODY = /<path d="([^"]+)"/.exec(afiRaw)?.[1] ?? '';
type Face = 'idle' | 'sleep' | 'happy' | 'wink' | 'focus' | 'sus' | 'shock';
const SLOTS = [0.5, 0.2, 0.8, 0.35, 0.65];
const INK = '#22281d';

export default function HeroAfi() {
  const reduced = useReducedMotion();
  const root = useRef<HTMLDivElement | null>(null);
  const body = useRef<HTMLDivElement | null>(null);
  const eyes = useRef<SVGGElement | null>(null);
  const sparks = useRef<HTMLDivElement | null>(null);
  const tilt = useRef<HTMLDivElement | null>(null);
  const [face, setFace] = useState<Face>(reduced ? 'idle' : 'sleep');
  const [slot, setSlot] = useState(0);

  useEffect(() => {
    const el = root.current, b = body.current, e = eyes.current;
    if (!el || !b || !e || reduced) { setFace('idle'); return; }
    let alive = true, visible = true, busy = false, slotIdx = 0;
    let lastPointer = 0, raf = 0, px = 0, py = 0;
    const timers: number[] = [];
    const later = (ms: number, fn: () => void) => { timers.push(window.setTimeout(() => alive && fn(), ms)); };
    const anim = (kf: Keyframe[], o: KeyframeAnimationOptions) => b.animate(kf, { fill: 'forwards', ...o }).finished.catch(() => undefined);

    const popUp = () => anim([
      { transform: 'translateY(105%)' },
      { transform: 'translateY(-14%) scale(0.96, 1.05)', offset: 0.6 },
      { transform: 'translateY(2%) scale(1.04, 0.96)', offset: 0.82 },
      { transform: 'translateY(0) scale(1)' },
    ], { duration: 760, easing: 'cubic-bezier(.22,1,.36,1)' });
    const duck = () => anim([
      { transform: 'translateY(0) scale(1)' },
      { transform: 'translateY(4%) scale(1.04, 0.95)', offset: 0.25 },
      { transform: 'translateY(105%) scale(0.98, 1.02)' },
    ], { duration: 420, easing: 'cubic-bezier(.5,0,.75,0)' });
    const hop = () => anim([
      { transform: 'translateY(0) scale(1)' },
      { transform: 'translateY(3%) scale(1.05, 0.95)', offset: 0.18 },
      { transform: 'translateY(-26%) scale(0.97, 1.04) rotate(-4deg)', offset: 0.5 },
      { transform: 'translateY(2%) scale(1.04, 0.96)', offset: 0.82 },
      { transform: 'translateY(0) scale(1)' },
    ], { duration: 720, easing: 'cubic-bezier(.33,1,.68,1)' });

    const blink = () => {
      e.animate([{ transform: 'scaleY(1)' }, { transform: 'scaleY(0.1)', offset: 0.5 }, { transform: 'scaleY(1)' }], { duration: 160, composite: 'add' });
    };
    const scheduleBlink = () => later(2400 + Math.random() * 3200, () => { if (visible) blink(); scheduleBlink(); });

    // Wake up: asleep behind the window, pop up, open the eyes.
    later(1500, async () => {
      await popUp();
      later(500, () => { setFace('idle'); blink(); });
      scheduleBlink();
      scheduleWander();
    });

    // Every so often, if nobody is playing with it, Afi moves to another spot.
    const scheduleWander = () => later(9000 + Math.random() * 5000, async () => {
      if (visible && !busy && performance.now() - lastPointer > 4000) {
        busy = true;
        setFace('sus');
        await new Promise((r) => later(900, () => r(null)));
        await duck();
        slotIdx = (slotIdx + 1) % SLOTS.length;
        setSlot(slotIdx);
        setFace('idle');
        await new Promise((r) => later(380, () => r(null)));
        await popUp();
        busy = false;
      }
      scheduleWander();
    });

    // Eyes follow the pointer; one layout read per frame at most.
    const look = () => {
      raf = 0;
      const r = b.getBoundingClientRect();
      const dx = px - (r.left + r.width / 2), dy = py - (r.top + r.height * 0.5);
      const d = Math.hypot(dx, dy) || 1;
      const k = Math.min(1, d / 220);
      e.style.transform = `translate(${((dx / d) * 7 * k).toFixed(2)}px, ${((dy / d) * 6 * k).toFixed(2)}px)`;
      // A light lean towards the cursor (allowed: "lekkie pochylenie").
      if (tilt.current) tilt.current.style.transform = `rotate(${Math.max(-6, Math.min(6, dx / 60)).toFixed(2)}deg)`;
    };
    const onMove = (ev: PointerEvent) => {
      px = ev.clientX; py = ev.clientY; lastPointer = performance.now();
      if (!raf) raf = requestAnimationFrame(look);
    };
    const onEnter = () => { if (!busy) setFace('happy'); };
    const onLeave = () => { if (!busy) setFace('idle'); };
    const onClick = async () => {
      if (busy) return;
      busy = true;
      setFace('wink');
      burst();
      await hop();
      setFace('happy');
      later(900, () => { setFace('idle'); busy = false; });
    };
    const burst = () => {
      const host = sparks.current;
      if (!host) return;
      Array.from(host.children).forEach((s, i, all) => {
        const a = (-90 + (i - (all.length - 1) / 2) * 26) * (Math.PI / 180);
        const dist = 90 + (i % 3) * 26;
        (s as HTMLElement).animate([
          { transform: 'translate(0,0) scale(0.4)', opacity: 1 },
          { transform: `translate(${Math.cos(a) * dist}px, ${Math.sin(a) * dist}px) scale(1)`, opacity: 1, offset: 0.6 },
          { transform: `translate(${Math.cos(a) * dist * 1.15}px, ${Math.sin(a) * dist * 1.15 + 30}px) scale(0.6)`, opacity: 0 },
        ], { duration: 900, easing: 'cubic-bezier(.22,1,.36,1)' });
      });
    };

    // Duck when the hero scrolls away, pop back up when it returns.
    const io = new IntersectionObserver(([en]) => {
      const now = !!en?.isIntersecting;
      if (now === visible) return;
      visible = now;
      if (!now) { b.getAnimations().forEach((a) => a.cancel()); b.style.transform = 'translateY(105%)'; }
      else if (!busy) { b.style.transform = ''; void popUp(); }
    }, { threshold: 0.35 });
    io.observe(el);

    window.addEventListener('pointermove', onMove, { passive: true });
    b.addEventListener('pointerenter', onEnter);
    b.addEventListener('pointerleave', onLeave);
    b.addEventListener('click', onClick);
    return () => {
      alive = false;
      timers.forEach(clearTimeout);
      io.disconnect();
      if (raf) cancelAnimationFrame(raf);
      window.removeEventListener('pointermove', onMove);
      b.removeEventListener('pointerenter', onEnter);
      b.removeEventListener('pointerleave', onLeave);
      b.removeEventListener('click', onClick);
    };
  }, [reduced]);

  return (
    <div className="hafi" ref={root} aria-hidden="true" style={{ '--slot': SLOTS[slot] } as React.CSSProperties} data-face={face}>
      <div className="hafi__sparks" ref={sparks}>{Array.from({ length: 7 }, (_, i) => <i key={i} />)}</div>
      <div className="hafi__body" ref={body} style={reduced ? undefined : { transform: 'translateY(105%)' }}>
        <div className="hafi__tilt" ref={tilt}>
        <svg viewBox="0 0 160 160">
          <path d={BODY} fill="#D1EE91" />
          <path d={BODY} fill="url(#hafiShade)" />
          <defs>
            <linearGradient id="hafiShade" x1="0" y1="0" x2="0" y2="1">
              <stop offset="0.45" stopColor="#000" stopOpacity="0" />
              <stop offset="1" stopColor="#000" stopOpacity="0.18" />
            </linearGradient>
          </defs>
          <g ref={eyes} className="hafi__eyes">
            {/* Faces from assets/mascot/*.svg, one visible at a time. */}
            <g className="hafi__face hafi__face--idle" fill={INK}><rect x="57" y="73" width="11" height="19" rx="5.5" /><rect x="92" y="73" width="11" height="19" rx="5.5" /></g>
            <g className="hafi__face hafi__face--sleep" fill="none" stroke={INK} strokeWidth="4" strokeLinecap="round"><path d="M54 82 Q62 90 70 82 M90 82 Q98 90 106 82" /></g>
            <g className="hafi__face hafi__face--happy" fill="none" stroke={INK} strokeLinecap="round"><path d="M54 82 Q62 66 70 82 M90 82 Q98 66 106 82" strokeWidth="6" /><path d="M75 92 Q80 99 85 92" strokeWidth="3" /></g>
            <g className="hafi__face hafi__face--wink" fill={INK}><rect x="57" y="73" width="11" height="19" rx="5.5" /><path d="M91 82 Q98 74 105 82" fill="none" stroke={INK} strokeWidth="5" strokeLinecap="round" /></g>
            <g className="hafi__face hafi__face--sus" fill={INK}><rect x="56" y="78" width="12" height="11" rx="4" /><rect x="92" y="70" width="12" height="20" rx="5" /><path d="M51 73 L72 76" fill="none" stroke={INK} strokeWidth="4" strokeLinecap="round" /></g>
          </g>
        </svg>
        </div>
      </div>
    </div>
  );
}
