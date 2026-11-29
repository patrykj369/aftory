// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// "The Release Journey": the hero and the forty-day timeline are one scene.
//
// Hero (time-based, plays once, ~4 s): release 4.2.1 appears above three
// installations (a cloud tenant, a rack at the customer's site, a workstation),
// ships along three branches, lands, and evidence comes back from one of them
// only. Result: confirmed / deployed-not-measured / unknown, the whole product
// in one picture. Then it rests; Afi sits on the release and watches the cursor.
//
// Timeline (scroll-scrubbed, deterministic in both directions): the release
// token hands over to Afi, who walks the day rail as the play head. Day 0, 2, 5, 9 and 40
// replay the story from src/demo/story.ts: deploy beams go out, runtime
// receipts come back, one node rolls back, one node's proof frosts over. The
// open gaps are outlined at the end and hand over to the statement.
//
// Compact screens and reduced motion get the hero without pinning and the
// timeline as a plain list (Days.tsx). Nothing here re-renders React per frame.
import { useRef } from 'react';
import type { Copy } from '../i18n';
import { useMotion } from '../motion/useMotion';
import { beats } from '../demo/story';
import type { NodeState } from '../demo/ledger';
import { Cube, faces, projector, type Tone } from './Iso';
import { Host, KINDS, topOf, verBox } from './Install';
import AfiFigure from './AfiFigure';
import { StatusIcon } from './Status';

const VW = 1040, VH = 700;
const p = projector(62, 36, 500, 150);
const NODE_X = [0, 3.1, 6.2];
const NY = 2.2, FW = 1.9;
const VB = NODE_X.map((x, i) => verBox(KINDS[i]!, x, NY, FW));
const TOKEN = { x: -3.4, y: 0.5, z: 1.35, w: 2.2, d: 1.3, h: 0.4 };
const RAIL_Y = 612;
const DAY_X = [270, 390, 510, 630, 810];
// Horizontal extent of the timeline drawing (viewBox units), used to fit it next to the caption.
const CONTENT = { l: 215, r: 905, t: 100, b: 668 };
const STATES: NodeState[] = ['unknown', 'pending', 'fixed', 'affected', 'stale'];
const HERO_STATES: NodeState[] = ['fixed', 'pending', 'unknown'];
const HERO_V: string[] = ['4.2.1', '4.2.1', '4.2.0'];

/** Hexagonal silhouette of a box: the dashed "evidence gap" outline. */
const outline = (x: number, y: number, w: number, h: number) => {
  const x1 = x + w, y1 = y + w;
  return [p.P(x, y, h), p.P(x1, y, h), p.P(x1, y, 0), p.P(x1, y1, 0), p.P(x, y1, 0), p.P(x, y1, h), p.P(x, y, h)].map((q) => q.map((v) => v.toFixed(1)).join(',')).join(' ');
};
const pc = (v: number, of: number) => `${((v / of) * 100).toFixed(3)}%`;
const nodeTop = (i: number): [number, number] => topOf(p, VB[i]!);
const tokenBottom = p.P(TOKEN.x + TOKEN.w / 2, TOKEN.y + TOKEN.d / 2, TOKEN.z);
const tokenTop = p.P(TOKEN.x + TOKEN.w / 2, TOKEN.y + TOKEN.d / 2, TOKEN.z + TOKEN.h);
const branch = (a: [number, number], b: [number, number]) =>
  `M${a[0].toFixed(1)} ${a[1].toFixed(1)} C${a[0].toFixed(1)} ${(a[1] + 90).toFixed(1)} ${b[0].toFixed(1)} ${(b[1] - 130).toFixed(1)} ${b[0].toFixed(1)} ${(b[1] - 4).toFixed(1)}`;
const down = (a: [number, number], b: [number, number]) =>
  `M${a[0].toFixed(1)} ${(a[1] + 6).toFixed(1)} C${(a[0] + 30).toFixed(1)} ${(a[1] + 120).toFixed(1)} ${b[0].toFixed(1)} ${(b[1] - 120).toFixed(1)} ${b[0].toFixed(1)} ${b[1].toFixed(1)}`;
const up = (a: [number, number], b: [number, number]) =>
  `M${a[0].toFixed(1)} ${a[1].toFixed(1)} C${a[0].toFixed(1)} ${(a[1] - 120).toFixed(1)} ${b[0].toFixed(1)} ${(b[1] + 120).toFixed(1)} ${b[0].toFixed(1)} ${(b[1] + 6).toFixed(1)}`;

/** The version box of installation i: a slab on the cloud and the rack, the screen on the workstation. */
function Slab({ i, v, tone, cls }: { i: number; v: string; tone: Tone; cls: string }) {
  return <Cube p={p} b={{ id: `app${i}`, ...VB[i]!, label: v, side: 'l', tone }} cls={cls} />;
}

/** Tone overlay for the version box of installation i: the glass tinted by one state. */
function Tint({ i, s, cls }: { i: number; s: NodeState; cls: string }) {
  const f = faces(p, VB[i]!);
  return (
    <g className={`tint tint--${s} ${cls}`}>
      <polygon points={f.left} /><polygon points={f.right} /><polygon points={f.top} />
      {(s === 'unknown' || s === 'stale') && <polygon points={f.top} className="frost" />}
      {(s === 'unknown' || s === 'stale') && <polygon points={f.left} className="frost" />}
    </g>
  );
}

export default function Journey({ t, title }: { t: Copy; title: React.ReactNode }) {
  const root = useRef<HTMLElement | null>(null);
  const j = t.journey, d = t.days;

  useMotion((m) => {
    const { gsap, ScrollTrigger, MQ, EASE } = m;
    const el = root.current;
    if (!el) return;
    const q = (sel: string): Element[] => Array.from(el.querySelectorAll(sel));
    const mm = gsap.matchMedia();

    // ---------- Pointer: Afi's eyes follow the cursor (one rAF, no React) ----------
    const eyes = q('.j-afi .afig__eyes') as unknown as SVGGElement[];
    let raf = 0, px = 0, py = 0;
    const look = () => {
      raf = 0;
      const a = el.querySelector('.j-afi');
      if (!a) return;
      const r = a.getBoundingClientRect();
      const dx = gsap.utils.clamp(-1, 1, (px - (r.left + r.width / 2)) / 400);
      const dy = gsap.utils.clamp(-1, 1, (py - (r.top + r.height / 2)) / 400);
      eyes.forEach((e) => e.setAttribute('transform', `translate(${(dx * 7).toFixed(1)} ${(dy * 5).toFixed(1)})`));
    };
    const onMove = (e: PointerEvent) => { px = e.clientX; py = e.clientY; if (!raf) raf = requestAnimationFrame(look); };

    mm.add({ motion: MQ.motion, full: MQ.full }, (ctx) => {
      const { motion, full } = ctx.conditions as { motion: boolean; full: boolean };
      if (!motion) {
        el.classList.add('is-static');
        return;
      }
      window.addEventListener('pointermove', onMove, { passive: true });
      const face = (f: string) => () => q('.j-afi').forEach((a) => a.setAttribute('data-face', f));

      // ---------- Hero entry: one designed sequence ----------
      const intro = gsap.timeline({ defaults: { ease: EASE.out }, delay: 0.25 });
      intro
        .from(q('.j-plate'), { opacity: 0, scale: 0.85, transformOrigin: '50% 50%', duration: 0.8 }, 0.1)
        .from(q('.j-base'), { opacity: 0, y: 46, duration: 0.7, stagger: 0.12 }, 0.25)
        .from(q('.h-old'), { opacity: 0, y: -26, duration: 0.5, stagger: 0.1 }, 0.6)
        .from(q('.j-token'), { opacity: 0, y: -90, duration: 0.8, ease: 'back.out(1.4)' }, 0.75)
        .from(q('.j-afi'), { scale: 0, transformOrigin: '50% 100%', duration: 0.5, ease: EASE.pop }, 1.25)
        .call(face('happy'), [], 1.3)
        .call(face('focus'), [], 1.75)
        .fromTo(q('.h-branch'), { drawSVG: '0%' }, { drawSVG: '100%', duration: 0.7, stagger: 0.14, ease: EASE.inOut }, 1.55)
        .fromTo(q('.h-pkt'), { opacity: 0 }, { opacity: 1, duration: 0.1, stagger: 0.14 }, 1.7);
      q('.h-pkt').forEach((pk, i) => {
        intro.to(pk, { motionPath: { path: q('.h-branch')[i] as unknown as SVGPathElement, align: q('.h-branch')[i] as unknown as SVGPathElement, alignOrigin: [0.5, 0.5] }, duration: 0.75, ease: EASE.inOut }, 1.7 + i * 0.14)
          .to(pk, { opacity: 0, duration: 0.15 }, 2.42 + i * 0.14);
      });
      intro
        .to(q('.h-old-0, .h-old-1'), { opacity: 0, x: 60, y: -36, duration: 0.45, ease: 'power2.in' }, 2.45)
        .from(q('.h-new'), { opacity: 0, y: -70, duration: 0.55, ease: 'back.out(1.2)', stagger: 0.12 }, 2.6)
        .from(q('.h-q'), { opacity: 0, scale: 0.4, transformOrigin: '50% 50%', duration: 0.4, ease: EASE.pop }, 2.75)
        .fromTo(q('.h-rcpt'), { opacity: 0 }, { opacity: 1, duration: 0.1 }, 3.05)
        .to(q('.h-rcpt'), { motionPath: { path: q('.h-branch')[0] as unknown as SVGPathElement, align: q('.h-branch')[0] as unknown as SVGPathElement, alignOrigin: [0.5, 0.5], start: 1, end: 0 }, duration: 0.7, ease: EASE.inOut }, 3.05)
        .to(q('.h-rcpt'), { opacity: 0, duration: 0.15 }, 3.7)
        .fromTo(q('.j-token-ok'), { opacity: 0, scale: 0.4, transformOrigin: '50% 50%' }, { opacity: 1, scale: 1, duration: 0.4, ease: EASE.pop }, 3.7)
        .from(q('.h-tint'), { opacity: 0, duration: 0.5, stagger: 0.12 }, 3.55)
        .from(q('.h-chip'), { opacity: 0, y: 14, duration: 0.5, stagger: 0.12 }, 3.6)
        .to(q('.h-branch'), { opacity: 0.35, duration: 0.6 }, 4.1)
        .call(face('idle'), [], 4.4);

      if (!full) return () => { window.removeEventListener('pointermove', onMove); };

      // ---------- Timeline: scroll-scrubbed ----------
      // Units: 0..100 across the pinned section. Hero exit 0-10, then one beat per ~17.
      const B = [12, 30, 48, 66, 84];
      // Where the scene goes once the caption takes the left side: the drawing is fitted
      // between the caption and the right edge, from the real layout, so no screen size
      // lets the two overlap. Re-measured on every ScrollTrigger refresh (resize).
      const scene = el.querySelector('.j-scene') as HTMLElement, cap = el.querySelector('.j-cap') as HTMLElement;
      const fit = () => {
        const L = scene.offsetLeft, T = scene.offsetTop, W = scene.offsetWidth, H = scene.offsetHeight;
        const a = cap.offsetLeft + cap.offsetWidth + 40, b = L + W;
        const cw = (W * (CONTENT.r - CONTENT.l)) / VW, ch = (H * (CONTENT.b - CONTENT.t)) / VH;
        const s = Math.min(1.15, (b - a) / cw, (window.innerHeight - 96) / ch);
        const cx = L + W / 2, cy = T + H / 2;
        const ccx = L + (W * (CONTENT.l + CONTENT.r)) / 2 / VW, ccy = T + (H * (CONTENT.t + CONTENT.b)) / 2 / VH;
        return { s, x: a + (b - a) * 0.44 - cx - s * (ccx - cx), y: (window.innerHeight + 64) / 2 - cy - s * (ccy - cy) };
      };
      const tl = gsap.timeline({ defaults: { ease: EASE.scrub, duration: 3 } });
      // Hero exit: the copy leaves, the scene settles next to the caption, the release hands over to Afi.
      tl.to(q('.j-copy'), { yPercent: -18, opacity: 0, duration: 6 }, 0)
        .fromTo(scene, { x: 0, y: 0, scale: 1 }, { x: () => fit().x, y: () => fit().y, scale: () => fit().s, duration: 9, ease: EASE.inOut }, 0)
        .to(q('.h-layer, .h-chip'), { opacity: 0, duration: 4 }, 2)
        .fromTo(q('.j-rail'), { opacity: 0 }, { opacity: 1, duration: 3 }, 3)
        .to(q('.s-layer'), { opacity: 1, duration: 4 }, 3)
        .fromTo(q('.j-rail-line'), { drawSVG: '0%' }, { drawSVG: '100%', duration: 7 }, 3)
        .fromTo(q('.j-rail-day'), { opacity: 0, y: 8 }, { opacity: 1, y: 0, duration: 2, stagger: 1 }, 5)
        .fromTo(q('.j-carrier'), { x: 0, y: 0, scale: 1 }, { x: DAY_X[0]! - tokenTop[0], y: RAIL_Y - 4 - tokenTop[1], scale: 0.7, svgOrigin: `${tokenTop[0]} ${tokenTop[1]}`, duration: 8, ease: EASE.inOut }, 2)
        .fromTo(q('.j-token'), { opacity: 1 }, { opacity: 0, duration: 3 }, 2)
        .fromTo(q('.j-cap'), { opacity: 0, y: 24 }, { opacity: 1, y: 0, duration: 4 }, 6);

      const capIn = (i: number, at: number) => {
        if (i > 0) tl.to(q(`.j-step-${i - 1}`), { opacity: 0, y: -24, duration: 3 }, at - 3);
        tl.fromTo(q(`.j-step-${i}`), { opacity: 0, y: 28 }, { opacity: 1, y: 0, duration: 3 }, i === 0 ? 7 : at);
        tl.fromTo(q(`.j-led-${i}`), { opacity: 0, x: -16 }, { opacity: 1, x: 0, duration: 2 }, at + 4);
      };
      const carry = (i: number, at: number) => tl.to(q('.j-carrier'), { x: DAY_X[i]! - tokenTop[0], duration: i === 4 ? 7 : 4, ease: EASE.inOut }, at - 4);
      const setState = (n: number, from: NodeState, to: NodeState, at: number) => {
        if (from === to) return;
        tl.to(q(`.s-tint-${n}-${from}`), { opacity: 0, duration: 2.5 }, at)
          .to(q(`.s-tint-${n}-${to}`), { opacity: 1, duration: 2.5 }, at)
          .to(q(`.s-stamp-${n}-${from}`), { opacity: 0, y: -8, duration: 2 }, at)
          .fromTo(q(`.s-stamp-${n}-${to}`), { opacity: 0, y: 10 }, { opacity: 1, y: 0, duration: 2 }, at + 1);
      };
      const swap = (n: number, toV: string, at: number) => {
        const out = toV === '4.2.1' ? 'old' : 'new', inn = toV === '4.2.1' ? 'new' : 'old';
        if (KINDS[n] === 'desk') {
          // A screen does not fly away: the new version lights up on it.
          tl.to(q(`.s-${out}-${n}`), { opacity: 0, duration: 2 }, at + 1)
            .fromTo(q(`.s-${inn}-${n}`), { opacity: 0 }, { opacity: 1, duration: 2 }, at + 1.4);
          return;
        }
        tl.to(q(`.s-${out}-${n}`), { opacity: 0, x: 70, y: -40, duration: 2.4, ease: 'power2.in' }, at)
          .fromTo(q(`.s-${inn}-${n}`), { opacity: 0, x: 0, y: -80 }, { opacity: 1, y: 0, duration: 3, ease: EASE.out }, at + 1.2);
      };

      // Day 0: download. A packet stops at the portal, nodes stay unknown.
      capIn(0, B[0]!);
      tl.fromTo(q('.s-dl'), { opacity: 0 }, { opacity: 1, duration: 1 }, B[0]! + 1)
        .fromTo(q('.s-dl-dot'), { x: 0 }, { x: 120, duration: 4, ease: EASE.inOut }, B[0]! + 1)
        .to(q('.s-dl'), { opacity: 0, duration: 3 }, B[1]! - 2);
      beats[0]!.nodes.forEach((s, n) => tl.fromTo(q(`.s-stamp-${n}-${s}`), { opacity: 0, y: 10 }, { opacity: 1, y: 0, duration: 2 }, B[0]! + 3 + n));

      // Day 2: pipeline. Beams from the rail land on every node, versions swap, pending.
      carry(1, B[1]!); capIn(1, B[1]!);
      tl.fromTo(q('.s-beam'), { drawSVG: '0%', opacity: 1 }, { drawSVG: '100%', duration: 4, stagger: 0.8, ease: EASE.inOut }, B[1]!)
        .to(q('.s-beam'), { opacity: 0.18, duration: 3 }, B[1]! + 9);
      [0, 1, 2].forEach((n) => { swap(n, '4.2.1', B[1]! + 3 + n * 0.8); setState(n, 'unknown', 'pending', B[1]! + 6 + n * 0.8); });

      // Day 5: runtime. Receipts travel back from each node to the release on the rail.
      carry(2, B[2]!); capIn(2, B[2]!);
      q('.s-rcpt').forEach((r, n) => {
        const path = q('.s-back')[n] as unknown as SVGPathElement;
        tl.fromTo(r, { opacity: 0 }, { opacity: 1, duration: 0.6 }, B[2]! + n)
          .to(r, { motionPath: { path, align: path, alignOrigin: [0.5, 0.5] }, duration: 5, ease: EASE.inOut }, B[2]! + n)
          .to(r, { opacity: 0, duration: 0.8 }, B[2]! + n + 5);
        setState(n, 'pending', 'fixed', B[2]! + 6 + n * 0.6);
      });
      tl.fromTo(q('.s-back'), { drawSVG: '0%', opacity: 0.6 }, { drawSVG: '100%', duration: 5, stagger: 1 }, B[2]!)
        .to(q('.s-back'), { opacity: 0, duration: 3 }, B[2]! + 9)
        .to(q('.s-beam'), { opacity: 0, duration: 3 }, B[2]! + 2);

      // Day 9: rollback on api-01. The fixed build lifts out, 4.2.0 drops back, affected.
      carry(3, B[3]!); capIn(3, B[3]!);
      swap(1, '4.2.0', B[3]! + 1);
      setState(1, 'fixed', 'affected', B[3]! + 4);
      tl.fromTo(q('.s-roll'), { opacity: 0, rotate: -120, transformOrigin: '50% 50%' }, { opacity: 1, rotate: 0, duration: 4 }, B[3]! + 1)
        .to(q('.s-roll'), { opacity: 0, duration: 2 }, B[3]! + 9);

      // Day 40: thirty days pass, worker-01's proof frosts over.
      carry(4, B[4]!); capIn(4, B[4]!);
      tl.fromTo(q('.j-rail-gap'), { opacity: 0.25 }, { opacity: 1, duration: 4 }, B[4]! - 4);
      setState(2, 'fixed', 'stale', B[4]! + 3);
      tl.fromTo(q('.s-gap'), { opacity: 0, drawSVG: '0%' }, { opacity: 1, drawSVG: '100%', duration: 4, stagger: 1 }, B[4]! + 8)
        .fromTo(q('.s-gap-lbl'), { opacity: 0, y: 8 }, { opacity: 1, y: 0, duration: 3, stagger: 1 }, B[4]! + 10)
        .to({}, { duration: 1 }, 99);

      const st = ScrollTrigger.create({
        trigger: el, start: 'top top', end: 'bottom bottom', scrub: 0.6, animation: tl, invalidateOnRefresh: true,
        // Scrolling during the intro: finish it at once, the scroll owns the scene from here.
        onUpdate: (self) => {
          if (self.progress > 0.002 && intro.isActive()) intro.progress(1);
          // Afi never mirrors an installation's state: it simply smiles while it walks the
          // rail. Derived from progress, so it is the same scrolling down and up.
          if (!intro.isActive()) {
            const f = self.progress < 0.04 ? 'idle' : 'happy';
            q('.j-afi').forEach((a) => { if (a.getAttribute('data-face') !== f) a.setAttribute('data-face', f); });
          }
        },
      });
      if (window.scrollY > 4) intro.progress(1);
      return () => { st.kill(); window.removeEventListener('pointermove', onMove); };
    });

    // The scene stays hidden until its start states exist (see .journey:not(.is-live) in CSS).
    el.classList.add('is-live');
    return () => { mm.revert(); if (raf) cancelAnimationFrame(raf); el.classList.remove('is-static', 'is-live'); };
  });

  const [tx, ty] = tokenTop;
  return (
    <section className="journey" id="top" ref={root} aria-labelledby="hero-title">
      <div className="j-stage">
        <div className="j-copy">{title}</div>

        <div className="j-scene">
          <svg viewBox={`0 0 ${VW} ${VH}`} className="j-svg" role="img" aria-label={j.sceneLabel}>
            <defs>
              <pattern id="frostP" width="9" height="9" patternUnits="userSpaceOnUse" patternTransform="rotate(30)">
                <path d="M0 4.5h9M4.5 0v9" stroke="#fff" strokeOpacity="0.32" strokeWidth="0.8" />
              </pattern>
              <linearGradient id="plateG" x1="0" y1="0" x2="0" y2="1">
                <stop offset="0" stopColor="#d1ee91" stopOpacity="0.07" /><stop offset="1" stopColor="#d1ee91" stopOpacity="0" />
              </linearGradient>
            </defs>

            {/* floor plate under the three installations, each one named on the floor */}
            <g className="j-plate">
              <polygon points={faces(p, { x: -0.6, y: NY - 0.6, z: 0, w: NODE_X[2]! + FW + 1.2, d: FW + 1.2, h: 0 }).top} className="plate" />
              {NODE_X.map((x, i) => {
                const [X, Y] = p.P(x + 0.05, NY + FW + 0.25, 0);
                return <text key={i} className="plate__lbl" transform={`matrix(0.866,0.5,0,1,${X.toFixed(1)},${Y.toFixed(1)})`} y="14">{d.nodes[i]}</text>;
              })}
            </g>

            {/* the three hosts: they never change, only their version box does */}
            {NODE_X.map((x, i) => (
              <g key={i} className="j-base"><Host p={p} k={KINDS[i]!} x={x} y={NY} f={FW} /></g>
            ))}

            {/* hero layer */}
            <g className="h-layer">
              {NODE_X.map((_, i) => (
                <g key={i}>
                  <g className={`h-old h-old-${i}`}><Slab i={i} v="4.2.0" tone="glass" cls="" /></g>
                  {HERO_V[i] === '4.2.1' && <g className="h-new"><Slab i={i} v="4.2.1" tone="glass" cls="" /></g>}
                  <g className="h-tint"><Tint i={i} s={HERO_STATES[i]!} cls="" /></g>
                </g>
              ))}
              {[0, 1, 2].map((i) => <path key={i} className="h-branch branch" d={branch(tokenBottom, nodeTop(i))} />)}
              {[0, 1, 2].map((i) => <rect key={i} className="h-pkt pkt" x="-9" y="-6" width="18" height="12" rx="3" />)}
              <g className="h-rcpt rcpt"><rect x="-10" y="-13" width="20" height="26" rx="2" /><path d="M-5 -5h10M-5 0h10M-5 5h6" /></g>
              <g className="h-q" transform={`translate(${nodeTop(2)[0]} ${nodeTop(2)[1] - 30})`}><circle r="15" className="q__c" /><text className="q__t" y="6">?</text></g>
            </g>

            {/* story layer (hidden until the scroll starts) */}
            <g className="s-layer">
              {NODE_X.map((_, i) => (
                <g key={i}>
                  <g className={`s-old-${i}`}><Slab i={i} v="4.2.0" tone="glass" cls="" /></g>
                  <g className={`s-new-${i}`} opacity="0"><Slab i={i} v="4.2.1" tone="glass" cls="" /></g>
                  {STATES.map((s) => <g key={s} className={`s-tint-${i}-${s}`} opacity={s === 'unknown' ? 1 : 0}><Tint i={i} s={s} cls="" /></g>)}
                </g>
              ))}
              {[0, 1, 2].map((i) => <path key={i} className="s-beam beam" d={up([DAY_X[1]!, RAIL_Y - 30], nodeTop(i))} />)}
              {[0, 1, 2].map((i) => <path key={i} className="s-back branch branch--back" d={down(nodeTop(i), [DAY_X[2]!, RAIL_Y - 30])} />)}
              {[0, 1, 2].map((i) => <g key={i} className="s-rcpt rcpt"><rect x="-10" y="-13" width="20" height="26" rx="2" /><path d="M-5 -5h10M-5 0h10M-5 5h6" /></g>)}
              <g className="s-dl" opacity="0">
                <rect x={DAY_X[0]! + 160} y={RAIL_Y - 96} width="96" height="40" rx="10" className="portal" />
                <text x={DAY_X[0]! + 208} y={RAIL_Y - 71} className="portal__t">{j.portal}</text>
                <circle className="s-dl-dot" cx={DAY_X[0]! + 30} cy={RAIL_Y - 76} r="6" />
              </g>
              <g className="s-roll" transform={`translate(${nodeTop(1)[0] + 70} ${nodeTop(1)[1] - 60})`} opacity="0">
                <circle r="20" className="roll__c" /><path d="M-8 -3 a9 9 0 1 1 1 9 M-8 -3 v-7 M-8 -3 h7" className="roll__p" />
              </g>
              {[1, 2].map((i) => <polygon key={i} className="s-gap gap" points={outline(NODE_X[i]! - 0.12, NY - 0.12, FW + 0.24, VB[i]!.z + VB[i]!.h + 0.14)} />)}
            </g>

            {/* rail */}
            <g className="j-rail">
              <path className="j-rail-line rail" d={`M${DAY_X[0]! - 40} ${RAIL_Y} H${DAY_X[3]! + 90} M${DAY_X[3]! + 130} ${RAIL_Y} H${DAY_X[4]! + 60}`} />
              <g className="j-rail-gap"><path className="rail rail--gap" d={`M${DAY_X[3]! + 96} ${RAIL_Y} H${DAY_X[3]! + 124}`} /><text x={DAY_X[3]! + 110} y={RAIL_Y + 44} className="rail__note">{j.later}</text></g>
              {DAY_X.map((x, i) => (
                <g key={i} className="j-rail-day">
                  <circle cx={x} cy={RAIL_Y} r="5" className="rail__dot" />
                  <text x={x} y={RAIL_Y + 30} className="rail__d">{`${d.day} ${beats[i]!.day}`}</text>
                </g>
              ))}
            </g>

            {/* the release token + Afi: one carrier from hero to the rail */}
            <g className="j-carrier">
              <g className="j-token">
                <Cube p={p} b={{ id: 'tok', ...TOKEN, label: '4.2.1', side: 'l', tone: 'lime' }} />
                <g className="j-token-ok" transform={`translate(${p.P(TOKEN.x + TOKEN.w, TOKEN.y + TOKEN.d / 2, TOKEN.z + TOKEN.h / 2)[0] + 18} ${p.P(TOKEN.x + TOKEN.w, TOKEN.y, TOKEN.z + TOKEN.h)[1]})`} opacity="0">
                  <circle r="13" className="ok__c" /><path d="m-6 0 4 4 8-8" className="ok__p" />
                </g>
              </g>
              <g className="j-afi" data-face="idle">
                <AfiFigure shadeId="jAfiShade" blink at={{ x: tx - 56, y: ty - 104, size: 112 }} />
              </g>
            </g>
          </svg>

          {/* HTML layer over the scene, positioned in viewBox percentages */}
          <div className="j-over" aria-hidden="true">
            {HERO_STATES.map((s, i) => {
              const [x, y] = nodeTop(i);
              return (
                <p key={i} className={`h-chip chip chip--${s}`} style={{ left: pc(x + 24, VW), top: pc(y - 58, VH) }}>
                  <StatusIcon state={s} /> <b>{d.nodes[i]}</b> <span>{j.heroChips[i]}</span>
                </p>
              );
            })}
            {NODE_X.map((_, i) => {
              const [x, y] = nodeTop(i);
              return STATES.map((s) => (
                <p key={`${i}${s}`} className={`s-stamp-${i}-${s} stamp stamp--${s}`} style={{ left: pc(x, VW), top: pc(y - 2, VH) }}>
                  <StatusIcon state={s} size={12} /> {d.stamp[s]}
                </p>
              ));
            })}
            {[1, 2].map((i) => {
              // to the right of the outline's right corner
              const [x, y] = p.P(NODE_X[i]! + FW + 0.12, NY - 0.12, VB[i]!.z + VB[i]!.h + 0.14);
              return <p key={i} className="s-gap-lbl gaplbl" style={{ left: pc(x + 12, VW), top: pc(y - 10, VH) }}>{j.gap}</p>;
            })}
          </div>
        </div>

        <div className="j-cap" aria-hidden="false">
          <h2 className="sr-only">{d.title}</h2>
          <ol className="j-steps">
            {d.steps.map((s, i) => (
              <li key={i} className={`j-step j-step-${i}`}>
                <p className="j-day mono">{d.day} <b>{s.d}</b></p>
                <h3>{s.title}</h3>
                <p>{s.body}</p>
              </li>
            ))}
          </ol>
          <ul className="j-ledger" aria-label={j.ledger}>
            {t.story.flow.log.map(([k, a, b], i) => (
              <li key={i} className={`j-led j-led-${i} led--${k}`}><span className="mono">{d.day} {beats[i]!.day}</span> {a} <em>{b}</em></li>
            ))}
          </ul>
        </div>
      </div>
      <span id="story" className="j-anchor" aria-hidden="true" />
    </section>
  );
}
