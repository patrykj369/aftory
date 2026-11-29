// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// Hero picture: one customer installation as an isometric stack of libraries.
// A vulnerable openssl block is pulled out like a drawer, the patched one
// slides in, then release and runtime evidence arrive. Afi watches from the
// top and comments; its faces react to the story, never mark a state on
// their own (docs/13). Demo data, labelled. Loop pauses off screen.
import { useEffect, useRef, useState } from 'react';
import type { Copy } from '../i18n';
import AfiFigure, { type Face } from './AfiFigure';
import { Cube, projector, type Block } from './Iso';
import { useReducedMotion } from '../hooks/motion';
import GlassAfis from './GlassAfis';

const p = projector(64, 40, 310, 196);
const { P } = p;
const W = 640, H = 520;

const BLOCKS: Block[] = [
  { id: 'os', x: 0, y: 0, z: 0, w: 4, d: 4, h: 0.8, label: 'ubuntu 22.04', side: 'l', tone: 'ink' },
  { id: 'base', x: 0, y: 0, z: 0.8, w: 2, d: 2, h: 1, tone: 'paper' },
  { id: 'node', x: 2, y: 0, z: 0.8, w: 2, d: 2, h: 1, label: 'node 20.11', side: 'r', tone: 'paper' },
  { id: 'glibc', x: 0, y: 2, z: 0.8, w: 2, d: 2, h: 1, label: 'glibc 2.35', side: 'l', tone: 'paper' },
  { id: 'slot', x: 2, y: 2, z: 0.8, w: 2, d: 2, h: 1, label: 'openssl 3.0.7', side: 'l', tone: 'paper' },
  { id: 'log4j', x: 0, y: 0, z: 1.8, w: 2, d: 2, h: 1, tone: 'paper' },
  { id: 'express', x: 2, y: 0, z: 1.8, w: 2, d: 2, h: 1, label: 'express 4.19', side: 'r', tone: 'paper' },
  { id: 'libxml', x: 0, y: 2, z: 1.8, w: 2, d: 2, h: 1, label: 'libxml2 2.11', side: 'l', tone: 'paper' },
  { id: 'zlib', x: 2, y: 2, z: 1.8, w: 2, d: 2, h: 1, label: 'zlib 1.3.1', side: 'l', tone: 'paper' },
  { id: 'app', x: 1, y: 1, z: 2.8, w: 2, d: 2, h: 1.1, label: 'app 4.2.1', side: 'l', tone: 'ink' },
];
const FACES: Face[] = ['idle', 'shock', 'idle', 'sus', 'happy'];
const TOAST_AT = [P(4.4, 3, 1.3), P(0, 5.4, 0), P(0, 5.4, 0)];
const TOAST_TONE = ['affected', 'review', 'verified'];
const TOAST_STEP = [-1, 0, 0, 1, 2];
const DUR = [2600, 2200, 1500, 2400, 3800];

export default function StackHero({ t }: { t: Copy }) {
  const reduced = useReducedMotion();
  const [step, setStep] = useState(reduced ? 4 : 0);
  const root = useRef<HTMLDivElement | null>(null);
  const eyes = useRef<SVGGElement | null>(null);

  useEffect(() => {
    if (reduced) { setStep(4); return; }
    let i = 0, timer = 0, visible = true;
    const tick = () => {
      if (visible) { i = (i + 1) % DUR.length; setStep(i); }
      timer = window.setTimeout(tick, DUR[i]);
    };
    timer = window.setTimeout(tick, DUR[0]);
    const io = new IntersectionObserver(([e]) => { visible = !!e?.isIntersecting; });
    if (root.current) io.observe(root.current);
    return () => { clearTimeout(timer); io.disconnect(); };
  }, [reduced]);

  // Eyes follow the pointer, one layout read per frame.
  useEffect(() => {
    if (reduced) return;
    let raf = 0, x = 0, y = 0;
    const look = () => {
      raf = 0; const e = eyes.current; if (!e) return;
      const r = e.getBoundingClientRect(); const dx = x - (r.left + r.width / 2), dy = y - (r.top + r.height / 2);
      const d = Math.hypot(dx, dy) || 1, k = Math.min(1, d / 260);
      e.style.transform = `translate(${((dx / d) * 7 * k).toFixed(2)}px, ${((dy / d) * 6 * k).toFixed(2)}px)`;
    };
    const on = (ev: PointerEvent) => { x = ev.clientX; y = ev.clientY; if (!raf) raf = requestAnimationFrame(look); };
    window.addEventListener('pointermove', on, { passive: true });
    return () => { window.removeEventListener('pointermove', on); cancelAnimationFrame(raf); };
  }, [reduced]);

  const st = t.stack;
  const slot = BLOCKS.find((b) => b.id === 'slot')!;
  const out = { transform: p.shift(2.8, 0) };
  const [ax, ay] = P(2, 2, 3.9);
  const pct = (v: number, of: number) => `${((v / of) * 100).toFixed(2)}%`;

  return (
    <div className="glassbox glassbox--hero">
    <GlassAfis cols={6} rows={6} seed={1} />
    <div className="stage glass glass--baked" ref={root} role="img" aria-label={st.label}>
      <div className="glass__bg" aria-hidden="true"><GlassAfis cols={6} rows={6} seed={1} /></div>
      <svg className="stage__scene" viewBox={`0 0 ${W} ${H}`} aria-hidden="true">
        <ellipse cx={310} cy={196 + 4 * 64 + 18} rx="250" ry="40" className="stage__shadow" />
        {BLOCKS.filter((b) => b.id !== 'slot' && b.z < 1.8).map((b) => <Cube key={b.id} p={p} b={b} />)}
        <Cube p={p} b={{ ...slot, tone: step === 1 ? 'affected' : 'paper' }} cls={`stage__old${step === 1 ? ' is-hot' : ''}${step >= 2 ? ' is-out' : ''}`} style={step >= 2 ? out : undefined} />
        <Cube p={p} b={{ ...slot, label: 'openssl 3.0.13', tone: 'lime' }} cls={`stage__new${step >= 3 ? ' is-in' : ''}`} style={step >= 3 ? undefined : out} />
        {BLOCKS.filter((b) => b.z >= 1.8).map((b) => <Cube key={b.id} p={p} b={b} cls={b.id === 'app' ? 'stage__app' : 'is-lift'} />)}
      </svg>
      <div className="stage__afi" data-face={FACES[step]} style={{ left: pct(ax, W), top: pct(ay, H) }}>
        <p className="bubble stage__bubble" key={`${step}-${st.lines[step]}`}>{st.lines[step]}</p>
        <AfiFigure shadeId="stageShade" eyesRef={eyes} blink />
      </div>
      {st.toasts.map(([title, note], i) => (
        <div key={i} className={`toast toast--n${i} toast--${TOAST_TONE[i]}${TOAST_STEP[step] === i ? ' is-on' : ''}`} style={{ left: pct(TOAST_AT[i]![0], W), top: pct(TOAST_AT[i]![1], H) }} aria-hidden="true">
          <b>{title}</b><span>{note}</span>
        </div>
      ))}
      <p className="demo-tag">{st.demo}</p>
    </div>
    </div>
  );
}
