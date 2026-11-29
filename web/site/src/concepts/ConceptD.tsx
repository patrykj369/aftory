// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// Direction D = A (paper, ink, editorial type) + C (lime colour field, big Afi
// who talks). The product picture is an isometric stack of the libraries that
// make up one customer installation. A vulnerable library gets pulled out like
// a drawer, the patched one slides in, and evidence arrives. Flat SVG, motion
// via CSS transforms only. All data is demo data.
import { useEffect, useRef, useState } from 'react';
import AfiFigure, { type Face } from '../components/AfiFigure';

const S = 64, C = S * 0.866, SN = S * 0.5, K = 40, OX = 310, OY = 196;
const P = (x: number, y: number, z: number): [number, number] => [OX + (x - y) * C, OY + (x + y) * SN - z * K];
const pts = (a: [number, number][]) => a.map((p) => p.map((v) => v.toFixed(1)).join(',')).join(' ');

type Tone = 'paper' | 'ink' | 'affected' | 'lime';
type Block = { id: string; x: number; y: number; z: number; w: number; d: number; h: number; label?: string; side?: 'l' | 'r'; tone: Tone };

const BLOCKS: Block[] = [
  { id: 'os', x: 0, y: 0, z: 0, w: 4, d: 4, h: 0.8, label: 'ubuntu 22.04', side: 'l', tone: 'ink' },
  { id: 'jdk', x: 0, y: 0, z: 0.8, w: 2, d: 2, h: 1, tone: 'paper' },
  { id: 'node', x: 2, y: 0, z: 0.8, w: 2, d: 2, h: 1, label: 'node 20.11', side: 'r', tone: 'paper' },
  { id: 'glibc', x: 0, y: 2, z: 0.8, w: 2, d: 2, h: 1, label: 'glibc 2.35', side: 'l', tone: 'paper' },
  { id: 'slot', x: 2, y: 2, z: 0.8, w: 2, d: 2, h: 1, label: 'openssl 3.0.7', side: 'l', tone: 'paper' },
  { id: 'log4j', x: 0, y: 0, z: 1.8, w: 2, d: 2, h: 1, tone: 'paper' },
  { id: 'express', x: 2, y: 0, z: 1.8, w: 2, d: 2, h: 1, label: 'express 4.19', side: 'r', tone: 'paper' },
  { id: 'libxml', x: 0, y: 2, z: 1.8, w: 2, d: 2, h: 1, label: 'libxml2 2.11', side: 'l', tone: 'paper' },
  { id: 'zlib', x: 2, y: 2, z: 1.8, w: 2, d: 2, h: 1, label: 'zlib 1.3.1', side: 'l', tone: 'paper' },
  { id: 'app', x: 1, y: 1, z: 2.8, w: 2, d: 2, h: 1.1, label: 'app 4.2.1', side: 'l', tone: 'ink' },
];

function Cube({ b, cls, style }: { b: Block; cls?: string; style?: React.CSSProperties }) {
  const x1 = b.x + b.w, y1 = b.y + b.d, z1 = b.z + b.h;
  const top = pts([P(b.x, b.y, z1), P(x1, b.y, z1), P(x1, y1, z1), P(b.x, y1, z1)]);
  const left = pts([P(b.x, y1, z1), P(x1, y1, z1), P(x1, y1, b.z), P(b.x, y1, b.z)]);
  const right = pts([P(x1, b.y, z1), P(x1, y1, z1), P(x1, y1, b.z), P(x1, b.y, b.z)]);
  const mid = b.z + b.h / 2;
  let label = null;
  if (b.label && b.side === 'l') { const [X, Y] = P(b.x, y1, mid); label = <text transform={`matrix(0.866,0.5,0,1,${X.toFixed(1)},${Y.toFixed(1)})`} x="10" y="4">{b.label}</text>; }
  if (b.label && b.side === 'r') { const [X, Y] = P(x1, y1, mid); label = <text transform={`matrix(0.866,-0.5,0,1,${X.toFixed(1)},${Y.toFixed(1)})`} x="10" y="4">{b.label}</text>; }
  return (
    <g className={`blk blk--${b.tone}${cls ? ` ${cls}` : ''}`} style={style}>
      <polygon className="blk__top" points={top} /><polygon className="blk__l" points={left} /><polygon className="blk__r" points={right} />
      {label}
    </g>
  );
}

const STEPS = [
  { face: 'idle', toast: null },
  { face: 'shock', toast: 0 },
  { face: 'idle', toast: 0 },
  { face: 'sus', toast: 1 },
  { face: 'happy', toast: 2 },
] as const;
const TOASTS = [
  { at: P(4.4, 3, 1.3), tone: 'affected', title: 'openssl 3.0.7', note: 'podatność w tej wersji' },
  { at: P(0, 5.4, 0), tone: 'review', title: 'Wydano 4.2.1 z openssl 3.0.13', note: 'ticket: naprawione · to nie dowód' },
  { at: P(0, 5.4, 0), tone: 'verified', title: 'Runtime app-01: openssl 3.0.13', note: 'potwierdzone 2 min temu' },
];
const LINES = ['To jest jedna instalacja klienta. Każdy klocek to biblioteka.', 'Ups. Ta wersja openssl ma podatność.', 'Wymieniamy klocek…', 'Wydane. Ale czy już działa u klienta?', 'Runtime potwierdza. Teraz wiemy.'];

export default function ConceptD() {
  const [step, setStep] = useState(0);
  const [face, setFace] = useState<Face>('idle');
  const eyes = useRef<SVGGElement | null>(null);

  useEffect(() => {
    if (window.matchMedia('(prefers-reduced-motion: reduce)').matches) { setStep(4); return; }
    const dur = [2600, 2200, 1500, 2400, 3800];
    let i = 0, t = 0;
    const tick = () => { i = (i + 1) % STEPS.length; setStep(i); t = window.setTimeout(tick, dur[i]); };
    t = window.setTimeout(tick, dur[0]);
    return () => clearTimeout(t);
  }, []);
  useEffect(() => { setFace(STEPS[step]!.face as Face); }, [step]);

  // Eyes follow the pointer.
  useEffect(() => {
    let raf = 0, x = 0, y = 0;
    const look = () => {
      raf = 0; const e = eyes.current; if (!e) return;
      const r = e.getBoundingClientRect(); const dx = x - (r.left + r.width / 2), dy = y - (r.top + r.height / 2);
      const d = Math.hypot(dx, dy) || 1, k = Math.min(1, d / 260);
      e.style.transform = `translate(${(dx / d) * 7 * k}px, ${(dy / d) * 6 * k}px)`;
    };
    const on = (ev: PointerEvent) => { x = ev.clientX; y = ev.clientY; if (!raf) raf = requestAnimationFrame(look); };
    window.addEventListener('pointermove', on, { passive: true });
    return () => window.removeEventListener('pointermove', on);
  }, []);

  const slot = BLOCKS.find((b) => b.id === 'slot')!;
  const out = { transform: `translate(${(2.8 * C).toFixed(1)}px, ${(2.8 * SN).toFixed(1)}px)` };
  const oldState = step === 1 ? 'is-hot' : step >= 2 ? 'is-out' : '';
  const newState = step >= 3 ? 'is-in' : '';
  const [ax, ay] = P(2, 2, 3.9);

  return (
    <div className="cd">
      <header className="ctop">
        <a className="ctop__brand" href="#"><svg viewBox="0 0 48 48" width="24" height="24"><path fill="#151910" d="M5 40 20 8h9L14 40H5Zm15-4 10-21 13 25h-9l-5-10-3 6h-6Z" /></svg><span>aftory</span></a>
        <nav className="ctop__nav">{['Jak to działa', 'Produkt', 'Gap Planner', 'FAQ', 'Licencja'].map((n) => <a key={n} href="#">{n}</a>)}</nav>
        <div className="ctop__end"><a className="ctop__cta" href="#">Zobacz w ruchu</a></div>
      </header>
      <section className="cd__hero">
        <div className="cd__copy">
          <h1>Bezpieczeństwo nie kończy się na <mark>wydaniu.</mark></h1>
          <p className="cd__lead">Twój produkt to stos bibliotek u każdego klienta. Aftory pokazuje, który klocek naprawdę tam działa i czy poprawka jest potwierdzona, czy tylko wysłana.</p>
          <div className="cd__cta"><a className="cbtn cbtn--ink" href="#">Zobacz, jak to działa →</a><a className="cbtn cbtn--line" href="#">Wypróbuj planer</a></div>
          <p className="cd__status"><i /> Wczesny etap · przygotowujemy zamknięty pilotaż</p>
        </div>
        <div className="cd__stage" aria-label="Instalacja klienta C jako stos bibliotek (dane demo)">
          <svg className="cd__scene" viewBox="0 0 640 520" aria-hidden="true">
            <ellipse cx={OX} cy={OY + 4 * S + 18} rx="250" ry="40" className="cd__shadow" />
            {BLOCKS.filter((b) => b.id !== 'slot' && b.z < 1.8).map((b) => <Cube key={b.id} b={b} />)}
            <Cube b={{ ...slot, tone: step === 1 ? 'affected' : 'paper' }} cls={`cd__old ${oldState}`} style={step >= 2 ? out : undefined} />
            <Cube b={{ ...slot, label: 'openssl 3.0.13', tone: 'lime' }} cls={`cd__new ${newState}`} style={step >= 3 ? undefined : out} />
            {BLOCKS.filter((b) => b.z >= 1.8).map((b) => <Cube key={b.id} b={b} cls={b.id === 'app' ? 'cd__app' : undefined} />)}
          </svg>
          <div className="cd__afi" data-face={face} style={{ left: `${(ax / 640) * 100}%`, top: `${(ay / 520) * 100}%` }}>
            <p className="cd__bubble" key={step}>{LINES[step]}</p>
            <AfiFigure shadeId="cdShade" eyesRef={eyes} blink />
          </div>
          {TOASTS.map((t, i) => (
            <div key={i} className={`cd__toast cd__toast--${t.tone}${STEPS[step]!.toast === i ? ' is-on' : ''}`} style={{ left: `${(t.at[0] / 640) * 100}%`, top: `${(t.at[1] / 520) * 100}%` }}>
              <b>{t.title}</b><span>{t.note}</span>
            </div>
          ))}
          <p className="cd__demo">dane demo</p>
        </div>
      </section>
    </div>
  );
}
