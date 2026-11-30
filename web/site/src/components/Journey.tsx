// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// "The Release Journey": the hero and the forty-day story are one continuous
// scene, driven by one camera.
//
// Hero (time-based, plays once, ~4.5 s): the infrastructure arrives as an
// exploded drawing and compresses into place, layer by layer, while the camera
// settles. Afi lands on release 4.2.1; the impact sends the release down three
// branches. Two installations swap their version slab, the workstation only
// receives the download, and evidence travels back from one of them only.
// Result: confirmed / deployed-not-measured / unknown, the product in one image.
//
// Story (scroll-scrubbed, deterministic in both directions): scrolling rewinds
// the hero to day 0 instead of fading it out; the release token becomes the
// play head on a day rail and Afi rides it. Every day has its own mechanics:
//   day 0  a package drops into the portal, nothing changes on the hosts
//   day 2  deploy beams carry new slabs into all three installations
//   day 5  exploded view of one installation; the runtime layer issues a
//          manifest card that travels to the release and is filed as a proof
//          strip under Afi's feet (one strip per proof, append-only)
//   day 9  rollback: the fixed slab is pulled back up the beam, 4.2.0 returns,
//          and a red proof is appended, the old one is never removed
//   day 40 a freshness ring runs out over the workstation, its proof frosts
//   end    the published fix is traced over the scene as a wireframe, pulled
//          aside and compared with what the evidence confirms: 3/3 against 1/3
//
// Afi narrates: lands, watches, leans with the motion (a small spring),
// sleeps while thirty days pass, reacts to events. Afi never decides a state;
// every state comes from the evidence drawn in the scene.
//
// Compact screens and reduced motion get the hero without pinning and the
// story as a plain list (Days.tsx). Nothing here re-renders React per frame.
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
const K = 36; // one grid unit of height in viewBox units
const NODE_X = [0, 3.1, 6.2];
const NY = 2.2, FW = 1.9;
const VB = NODE_X.map((x, i) => verBox(KINDS[i]!, x, NY, FW));
const BASE_H = VB[0]!.z;
const TOKEN = { x: -3.4, y: 0.5, z: 1.35, w: 2.2, d: 1.3, h: 0.4 };
const RAIL_Y = 612;
const DAY_X = [270, 390, 510, 630, 810];
// Extent of the story drawing (viewBox units), used to frame it next to the caption.
const CONTENT = { l: 215, r: 905, t: 100, b: 668 };
const STATES: NodeState[] = ['unknown', 'pending', 'fixed', 'affected', 'stale'];
const HERO_STATES: NodeState[] = ['fixed', 'pending', 'unknown'];
const HERO_V: string[] = ['4.2.1', '4.2.1', '4.2.0'];
// Exploded view of installation 0 (grid units of height).
const LIFT = 1.7, RT_LIFT = 0.8;
const RT = { x: VB[0]!.x + 0.14, y: VB[0]!.y + 0.14, z: BASE_H, w: FW - 0.28, d: FW - 0.28, h: 0.22 };
// Proof strips filed on the release token, one per proof.
const STRIP = 0.16;
const strip = (k: number) => ({ x: TOKEN.x + 0.22, y: TOKEN.y + 0.14, z: TOKEN.z + TOKEN.h + k * STRIP, w: TOKEN.w - 0.44, d: TOKEN.d - 0.28, h: STRIP - 0.03 });
// The culmination: how far the published wireframe is pulled aside, and where Afi ends.
const PULL = -806;
const FIN = { l: 215 + PULL - 20, r: 905, t: 10, b: 640 };
const AFI_END = [145, 596] as const;

/** Hexagonal silhouette of a box: the dashed "evidence gap" outline. */
const outline = (x: number, y: number, w: number, h: number) => {
  const x1 = x + w, y1 = y + w;
  return [p.P(x, y, h), p.P(x1, y, h), p.P(x1, y, 0), p.P(x1, y1, 0), p.P(x, y1, 0), p.P(x, y1, h), p.P(x, y, h)].map((q) => q.map((v) => v.toFixed(1)).join(',')).join(' ');
};
const pc = (v: number, of: number) => `${((v / of) * 100).toFixed(3)}%`;
const f1 = (v: number) => v.toFixed(1);
const nodeTop = (i: number): [number, number] => topOf(p, VB[i]!);
const tokenBottom = p.P(TOKEN.x + TOKEN.w / 2, TOKEN.y + TOKEN.d / 2, TOKEN.z);
const tokenTop = p.P(TOKEN.x + TOKEN.w / 2, TOKEN.y + TOKEN.d / 2, TOKEN.z + TOKEN.h);
const up = (dz: number) => p.off(0, 0, dz)[1];
const branch = (a: [number, number], b: [number, number]) =>
  `M${f1(a[0])} ${f1(a[1])} C${f1(a[0])} ${f1(a[1] + 90)} ${f1(b[0])} ${f1(b[1] - 130)} ${f1(b[0])} ${f1(b[1] - 4)}`;
const down = (a: [number, number], b: [number, number]) =>
  `M${f1(a[0])} ${f1(a[1] + 6)} C${f1(a[0] + 30)} ${f1(a[1] + 120)} ${f1(b[0])} ${f1(b[1] - 120)} ${f1(b[0])} ${f1(b[1])}`;
const rise = (a: [number, number], b: [number, number]) =>
  `M${f1(a[0])} ${f1(a[1])} C${f1(a[0])} ${f1(a[1] - 120)} ${f1(b[0])} ${f1(b[1] + 120)} ${f1(b[0])} ${f1(b[1] + 6)}`;

// Exploded-view geometry, computed once.
const RT_C = p.P(RT.x + RT.w / 2, RT.y + RT.d / 2, RT.z + RT.h + RT_LIFT);
const CARD_OUT: [number, number] = [RT_C[0] + p.off(0, 1.5, 0)[0], RT_C[1] + p.off(0, 1.5, 0)[1]];
const CARD_PATH = `M${f1(CARD_OUT[0])} ${f1(CARD_OUT[1])} C${f1(CARD_OUT[0] - 30)} ${f1(CARD_OUT[1] + 160)} ${DAY_X[2]! - 60} ${RAIL_Y - 150} ${DAY_X[2]} ${RAIL_Y - 22}`;
const CHG_PATH = down(nodeTop(1), [DAY_X[3]!, RAIL_Y - 22]);
const PKG_PATH = `M${DAY_X[0]} ${RAIL_Y - 30} C${DAY_X[0]! + 30} ${RAIL_Y - 150} ${DAY_X[0]! + 170} ${RAIL_Y - 170} ${DAY_X[0]! + 208} ${RAIL_Y - 80}`;
const CALL_X = p.P(0, NY + FW, 0)[0] - 70;
const CALLS = [
  p.P(VB[0]!.x, NY + FW, VB[0]!.z + VB[0]!.h / 2 + LIFT),
  p.P(RT.x, RT.y + RT.d, RT.z + RT.h / 2 + RT_LIFT),
  p.P(VB[0]!.x + 0.12, NY + FW - 0.12, BASE_H / 2),
];
const TTL: [number, number] = [nodeTop(2)[0], nodeTop(2)[1] - 120];

// Afi: contextual face and gaze per stretch of the story (timeline units 0-100).
// Faces react to events and to time passing, never to a node's state.
const FACE: [number, number, string][] = [
  [0, 9, 'idle'], [9, 23, 'idle'], [23, 41, 'focus'], [41, 52, 'focus'], [52, 58, 'happy'],
  [58, 60, 'idle'], [60, 64, 'shock'], [64, 70.5, 'focus'], [70.5, 77.6, 'sleep'], [77.6, 80, 'shock'],
  [80, 96.5, 'focus'], [96.5, 101, 'wink'],
];
const GAZE: [number, number, number, number][] = [
  [9, 23, 0.9, -0.3], [23, 41, 0.6, -1], [41, 52, -0.5, -1], [52, 58, -0.2, -0.9],
  [58, 70.5, -0.4, -1], [70.5, 77.6, 0, 0.4], [77.6, 86, -0.4, -1], [86, 92.5, -1, -0.2], [92.5, 96.5, 1, -0.2], [96.5, 101, 0, 0],
];

/** The version slab of installation i. */
function Slab({ i, v, tone }: { i: number; v: string; tone: Tone }) {
  return <Cube p={p} b={{ id: `app${i}`, ...VB[i]!, label: v, side: 'l', tone }} />;
}

/** Tone overlay for the version box of installation i: the glass tinted by one state. */
function Tint({ i, s }: { i: number; s: NodeState }) {
  const f = faces(p, VB[i]!);
  return (
    <g className={`tint tint--${s}`}>
      <polygon points={f.left} /><polygon points={f.right} /><polygon points={f.top} />
      {(s === 'unknown' || s === 'stale') && <polygon points={f.top} className="frost" />}
      {(s === 'unknown' || s === 'stale') && <polygon points={f.left} className="frost" />}
    </g>
  );
}

/** A proof as an object: a small card, drawn around its own centre. */
function Card({ cls, tone }: { cls: string; tone: 'ok' | 'chg' }) {
  return (
    <g className={`card card--${tone} ${cls}`}>
      <rect x="-24" y="-16" width="48" height="32" rx="4" className="card__b" />
      <rect x="-24" y="-16" width="48" height="8" rx="4" className="card__h" />
      <path d="M-17 -1h22M-17 5h28M-17 11h16" className="card__l" />
    </g>
  );
}

/** A screen-aligned label pill drawn in SVG (it travels with SVG groups). */
function Pill({ x, y, text, cls }: { x: number; y: number; text: string; cls: string }) {
  const w = text.length * 7 + 26;
  return (
    <g className={cls} transform={`translate(${f1(x)} ${f1(y)})`}>
      <g className="pill__in">
        <rect x={-w / 2} y="-11" width={w} height="22" rx="7" className="pill__b" />
        <text y="4" className="pill__t">{text}</text>
      </g>
    </g>
  );
}

/** A headline over one half of the comparison, revealed by rising through a fixed window. */
function Head({ id, x, lines, cls }: { id: string; x: number; lines: string[]; cls: string }) {
  return (
    <g className={`c-h ${cls}`} transform={`translate(${x} 0)`}>
      <clipPath id={id}><rect x="-420" y="16" width="840" height="148" /></clipPath>
      <g clipPath={`url(#${id})`}>
        <g className="c-h__in">
          <text className="c-h__k" y="44">{lines[0]}</text>
          <text className="c-h__n" y="120">{lines[1]}</text>
          <text className="c-h__s" y="152">{lines[2]}</text>
        </g>
      </g>
    </g>
  );
}

type Shot = { x: number; y: number; scale: number };
type Box = { l: number; r: number; t: number; b: number };

export default function Journey({ t, title }: { t: Copy; title: React.ReactNode }) {
  const root = useRef<HTMLElement | null>(null);
  const j = t.journey, d = t.days;
  const [tx, ty] = tokenTop;

  useMotion((m) => {
    const { gsap, ScrollTrigger, MQ, EASE } = m;
    const el = root.current;
    if (!el) return;
    const q = (sel: string): Element[] => Array.from(el.querySelectorAll(sel));
    const one = (sel: string) => el.querySelector(sel) as Element;
    const clamp = gsap.utils.clamp(-1, 1);
    const feet = `${tx} ${ty}`;
    const mm = gsap.matchMedia();

    // ---------- Afi: gaze, face, and a spring that makes the body lean with motion ----------
    const afi = one('.j-afi');
    const eyes = q('.j-afi .afig__eyes');
    const eyeX = gsap.quickTo(eyes, 'x', { duration: 0.35, ease: 'power3.out' });
    const eyeY = gsap.quickTo(eyes, 'y', { duration: 0.35, ease: 'power3.out' });
    const gaze = (dx: number, dy: number) => { eyeX(dx * 7); eyeY(dy * 5); };
    const setFace = (f: string) => { if (afi.getAttribute('data-face') !== f) afi.setAttribute('data-face', f); };
    let lock = false; // a story beat owns the gaze; otherwise Afi watches the pointer
    let raf = 0, px = 0, py = 0, seen = false;
    const look = () => {
      raf = 0;
      if (lock) return;
      if (!seen) { gaze(0, 0); return; }
      const r = afi.getBoundingClientRect();
      gaze(clamp((px - (r.left + r.width / 2)) / 400), clamp((py - (r.top + r.height / 3)) / 400));
    };
    const onMove = (e: PointerEvent) => { seen = true; px = e.clientX; py = e.clientY; if (!raf) raf = requestAnimationFrame(look); };

    // Body transforms are written as SVG attributes around Afi's feet (no bounding-box maths).
    const lean = one('.j-afi-lean'), hopEl = one('.j-afi-hop');
    const hp = { y: 0, sx: 1, sy: 1 };
    const drawHop = () => hopEl.setAttribute('transform', `translate(${tx} ${(ty + hp.y).toFixed(2)}) scale(${hp.sx.toFixed(4)} ${hp.sy.toFixed(4)}) translate(${-tx} ${-ty})`);
    const drawLean = (a: number) => lean.setAttribute('transform', `rotate(${a.toFixed(2)} ${tx} ${ty})`);
    // Damped spring: the carrier's movement pushes, the spring brings Afi back with a small overshoot.
    const spring = { a: 0, v: 0, push: 0, on: false };
    const tick = () => {
      const s = spring;
      s.v += (s.push - s.a) * 0.14; s.v *= 0.76; s.a += s.v; s.push *= 0.8;
      drawLean(s.a);
      if (Math.abs(s.a) + Math.abs(s.v) + Math.abs(s.push) < 0.03) { s.on = false; gsap.ticker.remove(tick); drawLean(0); }
    };
    const push = (deg: number) => {
      spring.push = gsap.utils.clamp(-16, 16, spring.push * 0.5 + deg);
      if (!spring.on) { spring.on = true; gsap.ticker.add(tick); }
    };

    mm.add({ motion: MQ.motion, full: MQ.full }, (ctx) => {
      const { motion, full } = ctx.conditions as { motion: boolean; full: boolean };
      if (!motion) {
        el.classList.add('is-static');
        return;
      }
      window.addEventListener('pointermove', onMove, { passive: true });
      const face = (f: string) => () => setFace(f);
      const fix = (on: boolean, dx = 0, dy = 0) => () => { lock = on; if (on) gaze(dx, dy); else look(); };
      const branches = q('.h-branch') as unknown as SVGPathElement[];

      // ---------- Hero: the infrastructure assembles, Afi lands, the release ships ----------
      const cam = one('.j-cam');
      const intro = gsap.timeline({ defaults: { ease: EASE.out }, delay: 0.1 });
      intro
        .fromTo(cam, { opacity: 0 }, { opacity: 1, duration: 0.5, ease: 'none' }, 0)
        .fromTo(cam, { scale: 1.14, rotationX: 24, y: 36, transformPerspective: 1500, transformOrigin: '50% 70%' }, { scale: 1, rotationX: 0, y: 0, duration: 2.8, ease: 'expo.out', clearProps: 'transform' }, 0)
        // exploded drawing: every layer starts higher than the one below and lands in order
        .fromTo(q('.plate'), { scale: 0.6, transformOrigin: '50% 50%' }, { scale: 1, duration: 1.4, ease: 'expo.out' }, 0.05)
        .fromTo(q('.j-base'), { y: up(2.6) }, { y: 0, duration: 1.15, ease: 'power3.inOut', stagger: 0.12 }, 0.1)
        .fromTo(q('.h-old'), { y: up(4.6), opacity: 1 }, { y: 0, duration: 1.2, ease: 'back.out(1.1)', stagger: 0.12 }, 0.3)
        .fromTo(q('.plate__lbl'), { opacity: 0 }, { opacity: 1, duration: 0.6, stagger: 0.1 }, 1.1)
        .fromTo(q('.j-token'), { y: up(3.2) }, { y: 0, duration: 1.0, ease: 'power3.inOut' }, 0.45)
        // Afi drops onto the release: stretch in the fall, squash on landing, spring back
        .fromTo(q('.j-afi-stack'), { opacity: 0 }, { opacity: 1, duration: 0.01 }, 1.3)
        .call(face('focus'), [], 1.3)
        .fromTo(hp, { y: -170, sx: 0.86, sy: 1.18 }, { y: 0, onUpdate: drawHop, duration: 0.42, ease: 'power3.in' }, 1.3)
        .to(hp, { sx: 1.2, sy: 0.76, onUpdate: drawHop, duration: 0.09, ease: 'power1.out' }, 1.72)
        .to(hp, { sx: 1, sy: 1, onUpdate: drawHop, duration: 0.8, ease: 'elastic.out(1, 0.32)' }, 1.81)
        .to(q('.j-token'), { y: 6, duration: 0.09, ease: 'power1.out' }, 1.72)
        .to(q('.j-token'), { y: 0, duration: 0.6, ease: 'elastic.out(1, 0.4)' }, 1.81)
        .call(face('happy'), [], 1.74)
        // the impact sends the release down the branches; Afi follows it with its eyes
        .call(face('focus'), [], 2.05)
        .call(fix(true, 0.9, 0.85), [], 1.95)
        .fromTo(branches, { drawSVG: '0%' }, { drawSVG: '100%', duration: 0.6, stagger: 0.1, ease: EASE.inOut }, 1.76)
        .fromTo(q('.h-pkt'), { opacity: 0 }, { opacity: 1, duration: 0.08, stagger: 0.1 }, 1.82);
      q('.h-pkt').forEach((pk, i) => {
        intro.to(pk, { motionPath: { path: branches[i]!, align: branches[i]!, alignOrigin: [0.5, 0.5] }, duration: 0.72, ease: EASE.inOut }, 1.82 + i * 0.1)
          .set(pk, { opacity: 0 }, 2.54 + i * 0.1);
      });
      intro
        // two installations take the new slab; the old one is lifted out
        .to(q('.h-old-0, .h-old-1'), { y: up(1.8), opacity: 0, duration: 0.4, ease: 'power2.in', stagger: 0.1 }, 2.5)
        .fromTo(q('.h-new'), { y: up(2.4), opacity: 0 }, { y: 0, opacity: 1, duration: 0.55, ease: 'back.out(1.4)', stagger: 0.1 }, 2.56)
        // the workstation only receives the download: it stays on top, not installed
        .fromTo(q('.h-dl'), { opacity: 0 }, { opacity: 1, duration: 0.01 }, 2.74)
        .fromTo(q('.h-dl'), { scaleY: 0.7, scaleX: 1.2, transformOrigin: '50% 100%' }, { scaleY: 1, scaleX: 1, duration: 0.5, ease: 'elastic.out(1, 0.4)' }, 2.74)
        .fromTo(q('.h-q'), { scale: 0, transformOrigin: '50% 50%' }, { scale: 1, duration: 0.4, ease: EASE.pop }, 2.85)
        .fromTo(q('.h-tint'), { opacity: 0 }, { opacity: 1, duration: 0.5, stagger: 0.1 }, 2.95)
        .fromTo(q('.h-chip'), { clipPath: 'inset(0% 100% 0% 0%)' }, { clipPath: 'inset(0% 0% 0% 0%)', duration: 0.6, ease: EASE.inOut, stagger: 0.1 }, 3.0)
        // evidence comes back from the cloud only
        .fromTo(q('.h-rcpt'), { opacity: 0, x: nodeTop(0)[0], y: nodeTop(0)[1] }, { opacity: 1, y: nodeTop(0)[1] - 20, duration: 0.3 }, 3.2)
        .to(q('.h-rcpt'), {
          motionPath: { path: branches[0]!, align: branches[0]!, alignOrigin: [0.5, 0.5], start: 1, end: 0 }, duration: 0.7, ease: EASE.inOut,
          onUpdate() {
            const r = q('.h-rcpt')[0]!;
            const x = gsap.getProperty(r, 'x') as number, y = gsap.getProperty(r, 'y') as number;
            gaze(clamp((x - tx) / 160), clamp((y - (ty - 60)) / 160));
          },
        }, 3.5)
        .set(q('.h-rcpt'), { opacity: 0 }, 4.2)
        .fromTo(q('.j-token-ok'), { scale: 0, transformOrigin: '50% 50%' }, { scale: 1, duration: 0.4, ease: EASE.pop }, 4.2)
        .call(face('happy'), [], 4.2)
        .to(hp, { y: -14, sx: 0.94, sy: 1.07, onUpdate: drawHop, duration: 0.2, ease: 'power2.out' }, 4.22)
        .to(hp, { y: 0, sx: 1.1, sy: 0.87, onUpdate: drawHop, duration: 0.18, ease: 'power2.in' }, 4.42)
        .to(hp, { sx: 1, sy: 1, onUpdate: drawHop, duration: 0.6, ease: 'elastic.out(1, 0.35)' }, 4.6)
        .to(branches, { opacity: 0.35, duration: 0.6 }, 4.4)
        .call(face('idle'), [], 4.9)
        .call(fix(false), [], 4.9);

      if (!full) return () => { window.removeEventListener('pointermove', onMove); };

      // ---------- Story: one scroll-scrubbed timeline, units 0..100 ----------
      const scene = one('.j-scene') as HTMLElement, cap = one('.j-cap') as HTMLElement, steps = one('.j-steps') as HTMLElement;
      const carrier = one('.j-carrier'), stack = one('.j-afi-stack');
      const IR = { immediateRender: false } as const;

      // The camera: frames a box of the drawing inside a frame of the window, optionally
      // zoomed onto a focus point, never letting the drawing slide under the caption.
      const storyFrame = () => ({ a: cap.offsetLeft + cap.offsetWidth + 40, b: window.innerWidth - 24, t: 80, bt: window.innerHeight - 12 });
      const fullFrame = () => ({ a: 32, b: window.innerWidth - 32, t: 72, bt: window.innerHeight - 12 });
      const shot = (box: Box, fr: { a: number; b: number; t: number; bt: number }, zoom = 1, focus?: [number, number], left = box.l): Shot => {
        const L = scene.offsetLeft, T = scene.offsetTop, W = scene.offsetWidth, H = scene.offsetHeight, k = W / VW;
        const cx = L + W / 2, cy = T + H / 2;
        const s = Math.min(1.15, (fr.b - fr.a) / ((box.r - box.l) * k), (fr.bt - fr.t) / ((box.b - box.t) * k)) * zoom;
        const [fx, fy] = focus ?? [(box.l + box.r) / 2, (box.t + box.b) / 2];
        let x = (fr.a + fr.b) / 2 - cx - s * (L + fx * k - cx);
        const y = (fr.t + fr.bt) / 2 - cy - s * (T + fy * k - cy);
        const edge = cx + s * (L + left * k - cx) + x;
        if (edge < fr.a) x += fr.a - edge;
        return { x, y, scale: s };
      };
      const S = {
        hero: (): Shot => ({ x: 0, y: 0, scale: 1 }),
        wide: () => shot(CONTENT, storyFrame()),
        d2: () => shot(CONTENT, storyFrame(), 1.08, [560, 380]),
        n0: () => shot(CONTENT, storyFrame(), 1.6, [370, 250], CALL_X - 120),
        n1: () => shot(CONTENT, storyFrame(), 1.38, [560, 360]),
        n2: () => shot(CONTENT, storyFrame(), 1.22, [700, 400]),
        fin: () => shot(FIN, fullFrame()),
      };
      const camTo = (a: () => Shot, b: () => Shot, at: number, dur: number, first = false) =>
        tl.fromTo(scene, { x: () => a().x, y: () => a().y, scale: () => a().scale },
          { x: () => b().x, y: () => b().y, scale: () => b().scale, duration: dur, ease: EASE.inOut, immediateRender: first }, at);
      const ux = () => scene.offsetWidth / VW; // viewBox unit in CSS px of the unscaled scene
      const dayPos = (i: number) => ({ x: DAY_X[i]! - tx, y: RAIL_Y - 4 - ty, scale: 0.7 });
      const carry = (from: number, to: number, at: number, dur = 4) =>
        tl.fromTo(carrier, { x: dayPos(from).x }, { x: dayPos(to).x, duration: dur, ease: EASE.inOut, ...IR }, at);
      // Afi hops: up with a stretch, down, squash, spring back.
      const hop = (at: number, h = 16) => {
        tl.fromTo(hp, { y: 0, sx: 1, sy: 1 }, { y: -h, sx: 0.94, sy: 1.08, onUpdate: drawHop, duration: 0.8, ease: 'power2.out', ...IR }, at)
          .fromTo(hp, { y: -h, sx: 0.94, sy: 1.08 }, { y: 0, sx: 1.12, sy: 0.85, onUpdate: drawHop, duration: 0.7, ease: 'power2.in', ...IR }, at + 0.8)
          .fromTo(hp, { y: 0, sx: 1.12, sy: 0.85 }, { y: 0, sx: 1, sy: 1, onUpdate: drawHop, duration: 1.1, ease: 'elastic.out(1, 0.4)', ...IR }, at + 1.5);
      };
      // A proof lands on the release: the strip drops in and lifts Afi by its thickness.
      const file = (k: number, at: number) => {
        tl.fromTo(q(`.j-proof-${k}`), { y: -16, opacity: 0 }, { y: 0, opacity: 1, duration: 1, ease: 'back.out(2)', ...IR }, at)
          .fromTo(stack, { y: -STRIP * K * k }, { y: -STRIP * K * (k + 1), duration: 1, ease: 'back.out(2)', ...IR }, at);
      };
      const setState = (n: number, from: NodeState, to: NodeState, at: number) => {
        tl.fromTo(q(`.s-tint-${n}-${from}`), { opacity: 1 }, { opacity: 0, duration: 2.5, ...IR }, at)
          .fromTo(q(`.s-tint-${n}-${to}`), { opacity: 0 }, { opacity: 1, duration: 2.5, ...IR }, at)
          .fromTo(q(`.s-stamp-${n}-${from}`), { opacity: 1, y: 0 }, { opacity: 0, y: -8, duration: 2, ...IR }, at)
          .fromTo(q(`.s-stamp-${n}-${to}`), { opacity: 0, y: 10 }, { opacity: 1, y: 0, duration: 2, ...IR }, at + 1);
      };
      const stepH = () => steps.offsetHeight + 16;
      const capIn = (i: number, at: number) => {
        if (i > 0) tl.fromTo(q(`.j-step-${i - 1}`), { y: 0 }, { y: () => -stepH(), duration: 3, ease: EASE.inOut, ...IR }, at - 3);
        tl.fromTo(q(`.j-step-${i}`), { y: () => stepH(), opacity: 1 }, { y: 0, opacity: 1, duration: 3, ease: EASE.inOut }, i === 0 ? 5.5 : at - 2.6);
        tl.fromTo(q(`.j-led-${i}`), { opacity: 0, x: -16 }, { opacity: 1, x: 0, duration: 2 }, at + 4);
        if (i > 0) {
          // the day number counts up while the step arrives (day 40 counts through the whole wait)
          const num = one(`.j-step-${i} .j-day b`).firstChild as Text | null;
          const o = { v: beats[i - 1]!.day };
          tl.fromTo(o, { v: beats[i - 1]!.day }, { v: beats[i]!.day, duration: i === 4 ? 8 : 3, ease: 'none', ...IR, onUpdate: () => { if (num) num.nodeValue = String(Math.round(o.v)); } }, at - 2.6);
        }
      };

      const tl = gsap.timeline({ defaults: { ease: EASE.scrub, duration: 3 } });
      const B = [12, 26, 42, 60, 72];

      // 0-10 · Rewind to day 0. The copy leaves through its masks, the camera cranes over and
      // settles next to the caption, the hero result is undone step by step (no cross-fades),
      // and the release token slides down to become the play head of the day rail.
      camTo(S.hero, S.wide, 0, 9, true);
      tl.fromTo(cam, { rotationX: 0, transformPerspective: 1600, transformOrigin: '50% 60%' }, { rotationX: 16, duration: 4.5, ease: 'power2.out', ...IR }, 0)
        .fromTo(cam, { rotationX: 16, transformPerspective: 1600 }, { rotationX: 0, duration: 4.5, ease: 'power2.inOut', ...IR }, 4.5)
        .fromTo(q('.hero__title .word > span'), { yPercent: 0 }, { yPercent: -112, duration: 3, stagger: 0.3, ease: 'power2.in' }, 0)
        .fromTo(q('.hero__lead, .cta, .hero__status'), { clipPath: 'inset(0% 0% 0% 0%)', y: 0 }, { clipPath: 'inset(0% 0% 100% 0%)', y: -24, duration: 3, stagger: 0.5, ease: 'power2.in' }, 0.6)
        .fromTo(q('.h-chip'), { clipPath: 'inset(0% 0% 0% 0%)' }, { clipPath: 'inset(0% 100% 0% 0%)', duration: 2.4, stagger: 0.3, ease: 'power2.in', ...IR }, 0.4)
        .fromTo(q('.h-q'), { scale: 1 }, { scale: 0, transformOrigin: '50% 50%', duration: 1.5, ...IR }, 1)
        .fromTo(q('.j-token-ok'), { scale: 1 }, { scale: 0, transformOrigin: '50% 50%', duration: 1.5, ...IR }, 1.4)
        .set(q('.s-layer'), { opacity: 1 }, 1.5)
        .set(q('.h-old-2, .h-tint-2, .h-dl'), { opacity: 0 }, 1.5)
        .fromTo(q('.h-new'), { y: 0, opacity: 1 }, { y: up(2.2), opacity: 0, duration: 3, ease: 'power2.in', ...IR }, 1.5)
        .fromTo(q('.s-old-0, .s-old-1'), { y: up(2.2), opacity: 0 }, { y: 0, opacity: 1, duration: 3.5, ease: 'back.out(1.2)' }, 3)
        .fromTo(q('.h-tint-0, .h-tint-1'), { opacity: 1 }, { opacity: 0, duration: 3, ...IR }, 2)
        .fromTo(q('.s-tint-0-unknown, .s-tint-1-unknown'), { opacity: 0 }, { opacity: 1, duration: 3 }, 2.5)
        .fromTo(q('.s-pkt2'), { opacity: 0 }, { opacity: 1, duration: 0.01, ...IR }, 1.5)
        .to(q('.s-pkt2'), { motionPath: { path: branches[2]!, align: branches[2]!, alignOrigin: [0.5, 0.5], start: 1, end: 0 }, duration: 3.5, ease: EASE.inOut, ...IR }, 1.5)
        .set(q('.s-pkt2'), { opacity: 0 }, 5)
        .fromTo(branches, { drawSVG: '0% 100%' }, { drawSVG: '0% 0%', duration: 4, ease: EASE.inOut, ...IR }, 1.5)
        .fromTo(carrier, { x: 0, y: 0, scale: 1, svgOrigin: feet }, { ...dayPos(0), svgOrigin: feet, duration: 8, ease: EASE.inOut }, 2)
        .fromTo(q('.j-rail'), { opacity: 0 }, { opacity: 1, duration: 2 }, 3)
        .fromTo(q('.j-rail-line'), { drawSVG: '0%' }, { drawSVG: '100%', duration: 7 }, 3)
        .fromTo(q('.j-rail-day'), { opacity: 0, y: 8 }, { opacity: 1, y: 0, duration: 2, stagger: 1 }, 5)
        .fromTo(cap, { clipPath: 'inset(0% 100% 0% 0%)', opacity: 1 }, { clipPath: 'inset(0% 0% 0% 0%)', opacity: 1, duration: 4, ease: EASE.inOut }, 5)
        .set(q('.h-layer'), { opacity: 0 }, 6);

      // 12 · Day 0, download. A package leaves the release and drops into the portal. Nothing
      // reaches the installations, so all three stay unknown.
      capIn(0, B[0]!);
      tl.fromTo(q('.s-dl'), { opacity: 0, y: 12 }, { opacity: 1, y: 0, duration: 1.5 }, B[0]!)
        .fromTo(q('.s-pkg'), { opacity: 0 }, { opacity: 1, duration: 0.3 }, B[0]! + 1)
        .fromTo(q('.s-pkg'), { motionPath: { path: PKG_PATH, start: 0, end: 0 } }, { motionPath: { path: PKG_PATH, start: 0, end: 1 }, duration: 4, ease: 'power2.in', ...IR }, B[0]! + 1)
        .fromTo(q('.s-pkg-body'), { scaleY: 1, scaleX: 1 }, { scaleY: 0.7, scaleX: 1.2, transformOrigin: '50% 100%', duration: 0.6, ...IR }, B[0]! + 5)
        .fromTo(q('.s-pkg-body'), { scaleY: 0.7, scaleX: 1.2 }, { scaleY: 1, scaleX: 1, duration: 1.4, ease: 'elastic.out(1, 0.4)', ...IR }, B[0]! + 5.6)
        .fromTo(q('.s-dl, .s-pkg'), { opacity: 1 }, { opacity: 0, duration: 2, ...IR }, B[1]! - 3);
      beats[0]!.nodes.forEach((s, n) => tl.fromTo(q(`.s-stamp-${n}-${s}`), { opacity: 0, y: 10 }, { opacity: 1, y: 0, duration: 2 }, B[0]! + 3 + n));

      // 26 · Day 2, pipeline. Beams leave the rail and carry the new slab into every installation;
      // the old slab is lifted out. Deployed is not verified: pending.
      carry(0, 1, B[1]! - 4); camTo(S.wide, S.d2, B[1]! - 4, 5); capIn(1, B[1]!);
      tl.fromTo(q('.s-beam'), { drawSVG: '0%', opacity: 1 }, { drawSVG: '100%', duration: 3.5, stagger: 0.8, ease: EASE.inOut }, B[1]!)
        .fromTo(q('.s-beam'), { opacity: 1 }, { opacity: 0.18, duration: 3, ...IR }, B[1]! + 9);
      [0, 1, 2].forEach((n) => {
        const at = B[1]! + 2.8 + n * 0.8;
        tl.fromTo(q(`.s-old-${n}`), { y: 0, opacity: 1 }, { y: up(1.8), opacity: 0, duration: 2.2, ease: 'power2.in', ...IR }, at)
          .fromTo(q(`.s-new-${n}`), { y: up(3), opacity: 0 }, { y: 0, opacity: 1, duration: 3, ease: 'back.out(1.3)' }, at + 1);
        setState(n, 'unknown', 'pending', at + 3.4);
      });

      // 42 · Day 5, runtime. The camera moves in on the cloud tenant and the installation opens
      // up: host, runtime and app separate. The runtime issues a manifest, a card that travels
      // to the release and is filed as a proof. The other two follow. Now they are verified.
      carry(1, 2, B[2]! - 4); camTo(S.d2, S.n0, B[2]! - 1, 4); capIn(2, B[2]!);
      tl.fromTo(q('.s-beam'), { opacity: 0.18 }, { opacity: 0, duration: 3, ...IR }, B[2]! - 2)
        .fromTo(q('.s-top-0'), { y: 0 }, { y: up(LIFT), duration: 3, ease: 'power3.inOut', ...IR }, B[2]! + 1)
        .fromTo(q('.s-stamps-0'), { y: 0 }, { y: () => up(LIFT) * ux(), duration: 3, ease: 'power3.inOut', ...IR }, B[2]! + 1)
        .fromTo(q('.x-rt'), { y: 0, opacity: 0 }, { y: up(RT_LIFT), opacity: 1, duration: 2.6, ease: 'power3.inOut' }, B[2]! + 1.4)
        .fromTo(q('.x-call path'), { drawSVG: '0%' }, { drawSVG: '100%', duration: 1.6, stagger: 0.3 }, B[2]! + 3.6)
        .fromTo(q('.x-call text'), { opacity: 0, x: 8 }, { opacity: 1, x: 0, duration: 1.4, stagger: 0.3 }, B[2]! + 4)
        .fromTo(q('.x-card'), { opacity: 0, x: RT_C[0], y: RT_C[1], scale: 0.4 }, { opacity: 1, x: CARD_OUT[0], y: CARD_OUT[1], scale: 1, duration: 1.8, ease: EASE.out }, B[2]! + 5)
        .fromTo(q('.x-call path'), { drawSVG: '100%' }, { drawSVG: '0%', duration: 1, ...IR }, B[2]! + 6.6)
        .fromTo(q('.x-call text'), { opacity: 1 }, { opacity: 0, duration: 1, ...IR }, B[2]! + 6.6)
        .fromTo(q('.s-top-0'), { y: up(LIFT) }, { y: 0, duration: 2.6, ease: 'power3.inOut', ...IR }, B[2]! + 7)
        .fromTo(q('.s-stamps-0'), { y: () => up(LIFT) * ux() }, { y: 0, duration: 2.6, ease: 'power3.inOut', ...IR }, B[2]! + 7)
        .fromTo(q('.x-rt'), { y: up(RT_LIFT), opacity: 1 }, { y: 0, opacity: 0, duration: 2.6, ease: 'power3.inOut', ...IR }, B[2]! + 7)
        .fromTo(q('.x-card'), { motionPath: { path: CARD_PATH, start: 0, end: 0 }, scale: 1 }, { motionPath: { path: CARD_PATH, start: 0, end: 1 }, scale: 0.5, duration: 3.6, ease: EASE.inOut, ...IR }, B[2]! + 7)
        .fromTo(q('.x-card'), { opacity: 1 }, { opacity: 0, duration: 0.5, ...IR }, B[2]! + 10.6);
      camTo(S.n0, S.wide, B[2]! + 7, 3.8);
      file(0, B[2]! + 10.5); hop(B[2]! + 10.5, 10);
      setState(0, 'pending', 'fixed', B[2]! + 10.5);
      [1, 2].forEach((n, i) => {
        const r = q('.s-rcpt')[i]!, path = q('.s-back')[i] as unknown as SVGPathElement, at = B[2]! + 9 + i;
        tl.fromTo(r, { opacity: 0 }, { opacity: 1, duration: 0.5 }, at)
          .to(r, { motionPath: { path, align: path, alignOrigin: [0.5, 0.5] }, duration: 4, ease: EASE.inOut, ...IR }, at)
          .fromTo(r, { opacity: 1 }, { opacity: 0, duration: 0.5, ...IR }, at + 4);
        file(n, at + 4);
        setState(n, 'pending', 'fixed', at + 4);
      });
      tl.fromTo(q('.s-back'), { drawSVG: '0%', opacity: 0.6 }, { drawSVG: '100%', duration: 4, stagger: 1 }, B[2]! + 9)
        .fromTo(q('.s-back'), { opacity: 0.6 }, { opacity: 0, duration: 2, ...IR }, B[2]! + 15);

      // 60 · Day 9, rollback on the customer's server. The fixed slab is pulled back up the way
      // it came, 4.2.0 drops back in, and the change is filed as a new red proof on top. The
      // earlier proof stays where it is: evidence is only ever appended.
      carry(2, 3, B[3]! - 4); camTo(S.wide, S.n1, B[3]! - 1.5, 3); capIn(3, B[3]!);
      hop(B[3]!, 24);
      tl.fromTo(q('.s-roll'), { scale: 0, rotation: 0, transformOrigin: '50% 50%' }, { scale: 1, duration: 1, ease: EASE.pop }, B[3]! + 0.5)
        .fromTo(q('.s-roll'), { rotation: 0 }, { rotation: -360, duration: 5, ease: EASE.inOut, ...IR }, B[3]! + 1)
        .fromTo(q('.s-new-1'), { y: 0, opacity: 1 }, { y: up(2.6), opacity: 0, duration: 2.5, ease: 'power2.in', ...IR }, B[3]! + 1)
        .fromTo(q('.s-old-1'), { y: up(3), opacity: 0 }, { y: 0, opacity: 1, duration: 3, ease: 'back.out(1.4)', ...IR }, B[3]! + 2)
        .fromTo(q('.s-roll'), { scale: 1 }, { scale: 0, duration: 1, ...IR }, B[3]! + 7.5);
      setState(1, 'fixed', 'affected', B[3]! + 4.5);
      camTo(S.n1, S.wide, B[3]! + 5, 3);
      tl.fromTo(q('.s-chg'), { opacity: 0 }, { opacity: 1, duration: 0.5 }, B[3]! + 5.5)
        .fromTo(q('.s-chg'), { motionPath: { path: CHG_PATH, start: 0, end: 0 }, scale: 1 }, { motionPath: { path: CHG_PATH, start: 0, end: 1 }, scale: 0.5, duration: 3, ease: EASE.inOut, ...IR }, B[3]! + 5.5)
        .fromTo(q('.s-chg'), { opacity: 1 }, { opacity: 0, duration: 0.5, ...IR }, B[3]! + 8.5);
      file(3, B[3]! + 8.4);

      // 72 · Day 40. Thirty-one days pass on the rail while Afi dozes. Over the workstation a
      // freshness ring counts the days since its proof and runs out; the proof frosts over.
      carry(3, 4, B[4]! - 2, 8); camTo(S.wide, S.n2, B[4]! - 2, 4); capIn(4, B[4]!);
      const ttlN = one('.s-ttl-n').firstChild as Text | null;
      const age = { v: 0 };
      tl.fromTo(q('.j-rail-gap'), { opacity: 0.25 }, { opacity: 1, duration: 4 }, B[4]!)
        .fromTo(q('.s-ttl'), { scale: 0, transformOrigin: '50% 50%' }, { scale: 1, duration: 1, ease: EASE.pop }, B[4]! - 1.5)
        .fromTo(q('.s-ttl-run'), { drawSVG: '0% 100%' }, { drawSVG: '0% 0%', duration: 7, ease: 'none' }, B[4]! - 1)
        .fromTo(age, { v: 4 }, { v: 35, duration: 7, ease: 'none', onUpdate: () => { if (ttlN) ttlN.nodeValue = `${Math.round(age.v)} d`; } }, B[4]! - 1)
        .fromTo(q('.s-ttl-track'), { opacity: 0.3 }, { opacity: 1, duration: 1.5, ...IR }, B[4]! + 5.5)
        .fromTo(hp, { y: 0, sx: 1, sy: 1 }, { y: 0, sx: 1.04, sy: 0.93, onUpdate: drawHop, duration: 1.5, ...IR }, B[4]! - 1)
        .fromTo(hp, { y: 0, sx: 1.04, sy: 0.93 }, { y: 0, sx: 1, sy: 1, onUpdate: drawHop, duration: 1, ease: 'elastic.out(1, 0.4)', ...IR }, B[4]! + 5.6);
      setState(2, 'fixed', 'stale', B[4]! + 6);
      tl.fromTo(q('.s-ttl'), { scale: 1 }, { scale: 0, duration: 1.2, ...IR }, B[4]! + 7.2);
      tl.fromTo(q('.j-proof-2s'), { opacity: 0 }, { opacity: 1, duration: 2 }, B[4]! + 6);
      camTo(S.n2, S.wide, B[4]! + 7, 4);
      tl.fromTo(q('.s-gap'), { opacity: 0, drawSVG: '0%' }, { opacity: 1, drawSVG: '100%', duration: 3, stagger: 1 }, B[4]! + 8)
        .fromTo(q('.s-gap-lbl'), { opacity: 0, y: 8 }, { opacity: 1, y: 0, duration: 2.5, stagger: 1 }, B[4]! + 9);

      // 86 · The comparison. The published fix is traced over the scene as a wireframe: the same
      // three installations, all on 4.2.1, all fixed. Afi hops aside and the wireframe is pulled
      // out next to the real scene, so the claim and the evidence stand side by side.
      const E = 86;
      tl.fromTo(cap, { clipPath: 'inset(0% 0% 0% 0%)' }, { clipPath: 'inset(0% 100% 0% 0%)', duration: 3, ease: 'power2.in', ...IR }, E - 1)
        .fromTo(q('.s-gap'), { drawSVG: '0% 100%' }, { drawSVG: '0% 0%', duration: 2, ...IR }, E - 1)
        .fromTo(q('.s-gap-lbl'), { opacity: 1 }, { opacity: 0, duration: 1.5, ...IR }, E - 1)
        .fromTo(q('.j-rail-line'), { drawSVG: '0% 100%' }, { drawSVG: '100% 100%', duration: 3, ...IR }, E - 1)
        .fromTo(q('.j-rail-day, .j-rail-gap'), { opacity: 1 }, { opacity: 0, duration: 2, stagger: 0.2, ...IR }, E - 1)
        .fromTo(q('.c-pub'), { opacity: 0 }, { opacity: 1, duration: 0.01 }, E)
        .fromTo(q('.c-w'), { drawSVG: '0%' }, { drawSVG: '100%', duration: 2.4, stagger: 0.08 }, E)
        .fromTo(q('.c-lbl'), { opacity: 0 }, { opacity: 1, duration: 1.2 }, E + 2)
        .fromTo(q('.c-pub'), { x: 0 }, { x: PULL, duration: 5, ease: EASE.inOut, ...IR }, E + 3.5)
        .fromTo(carrier, { ...dayPos(4), svgOrigin: feet }, { x: AFI_END[0] - tx, y: AFI_END[1] - ty, scale: 0.8, svgOrigin: feet, duration: 5, ease: EASE.inOut, ...IR }, E + 3.2)
        .fromTo(q('.c-stamp .pill__in'), { scale: 0, transformOrigin: '50% 50%' }, { scale: 1, duration: 1, ease: EASE.pop, stagger: 0.3 }, E + 7)
        .fromTo(q('.c-h__in'), { y: 150 }, { y: 0, duration: 2.6, ease: EASE.out, stagger: 0.6 }, E + 7.4)
        .to({}, { duration: 1 }, 99);
      camTo(S.wide, S.fin, E + 3, 5.5);
      hop(E + 2.4, 20);

      // Afi's face and gaze follow the story; the body leans with the carrier's speed.
      let lastX = 0;
      tl.eventCallback('onUpdate', () => {
        if (intro.isActive()) return;
        const u = tl.time();
        const f = FACE.find(([a, b]) => u >= a && u < b);
        if (f) setFace(f[2]);
        const g = GAZE.find(([a, b]) => u >= a && u < b);
        if (g) { lock = true; gaze(g[2], g[3]); } else if (lock) { lock = false; look(); }
        const x = gsap.getProperty(carrier, 'x') as number;
        const dx = x - lastX; lastX = x;
        if (Math.abs(dx) > 0.05) push(-dx * 1.3);
      });

      const st = ScrollTrigger.create({
        trigger: el, start: 'top top', end: 'bottom bottom', scrub: 0.6, animation: tl, invalidateOnRefresh: true,
        // Scrolling during the intro: finish it at once, the scroll owns the scene from here.
        onUpdate: (self) => { if (self.progress > 0.002 && intro.isActive()) intro.progress(1); },
      });
      if (window.scrollY > 4) intro.progress(1);
      lastX = gsap.getProperty(carrier, 'x') as number;
      return () => { st.kill(); window.removeEventListener('pointermove', onMove); };
    });

    // The scene stays hidden until its start states exist (see .journey:not(.is-live) in CSS).
    el.classList.add('is-live');
    return () => { mm.revert(); if (raf) cancelAnimationFrame(raf); gsap.ticker.remove(tick); el.classList.remove('is-static', 'is-live'); };
  });

  return (
    <section className="journey" id="top" ref={root} aria-labelledby="hero-title">
      <div className="j-stage">
        <div className="j-copy">{title}</div>

        <div className="j-scene">
          <div className="j-cam">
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
                  return <text key={i} className="plate__lbl" transform={`matrix(0.866,0.5,0,1,${f1(X)},${f1(Y)})`} y="14">{d.nodes[i]}</text>;
                })}
              </g>

              {/* the three hosts: they never change, only their version slab does */}
              {NODE_X.map((x, i) => (
                <g key={i} className="j-base"><Host p={p} k={KINDS[i]!} x={x} y={NY} f={FW} /></g>
              ))}

              {/* hero layer */}
              <g className="h-layer">
                {NODE_X.map((_, i) => (
                  <g key={i}>
                    <g className={`h-old h-old-${i}`}><Slab i={i} v="4.2.0" tone="glass" /></g>
                    {HERO_V[i] === '4.2.1' && <g className="h-new"><Slab i={i} v="4.2.1" tone="glass" /></g>}
                    <g className={`h-tint h-tint-${i}`}><Tint i={i} s={HERO_STATES[i]!} /></g>
                  </g>
                ))}
                {[0, 1, 2].map((i) => <path key={i} className="h-branch branch" d={branch(tokenBottom, nodeTop(i))} />)}
                {[0, 1, 2].map((i) => <rect key={i} className="h-pkt pkt" x="-9" y="-6" width="18" height="12" rx="3" />)}
                <rect className="h-dl pkt pkt--dl" x={nodeTop(2)[0] - 9} y={nodeTop(2)[1] - 16} width="18" height="12" rx="3" />
                <g className="h-rcpt rcpt"><rect x="-10" y="-13" width="20" height="26" rx="2" /><path d="M-5 -5h10M-5 0h10M-5 5h6" /></g>
                <g className="h-q" transform={`translate(${f1(nodeTop(2)[0])} ${f1(nodeTop(2)[1] - 44)})`}><circle r="15" className="q__c" /><text className="q__t" y="6">?</text></g>
              </g>

              {/* story layer (hidden until the scroll starts) */}
              <g className="s-layer">
                <rect className="s-pkt2 pkt" x="-9" y="-6" width="18" height="12" rx="3" />
                {NODE_X.map((_, i) => (
                  <g key={i} className={`s-node s-node-${i}`}>
                    {i === 0 && (
                      <g className="x-rt"><Cube p={p} b={{ id: 'rt', ...RT, tone: 'lime' }} cls="rt" /></g>
                    )}
                    <g className={`s-top s-top-${i}`}>
                      <g className={`s-old-${i}`}><Slab i={i} v="4.2.0" tone="glass" /></g>
                      <g className={`s-new-${i}`} opacity="0"><Slab i={i} v="4.2.1" tone="glass" /></g>
                      {STATES.map((s) => <g key={s} className={`s-tint-${i}-${s}`} opacity={s === 'unknown' ? 1 : 0}><Tint i={i} s={s} /></g>)}
                    </g>
                  </g>
                ))}
                {/* exploded-view callouts, like a technical drawing */}
                <g className="x-call">
                  {CALLS.map(([X, Y], k) => (
                    <g key={k} className={`x-call-${k}`}>
                      <path d={`M${f1(X - 4)} ${f1(Y)} H${f1(CALL_X)}`} />
                      <text x={CALL_X - 8} y={Y + 4}>{j.parts[k]}</text>
                    </g>
                  ))}
                </g>
                {[0, 1, 2].map((i) => <path key={i} className="s-beam beam" d={rise([DAY_X[1]!, RAIL_Y - 30], nodeTop(i))} />)}
                {[1, 2].map((i) => <path key={i} className="s-back branch branch--back" d={down(nodeTop(i), [DAY_X[2]!, RAIL_Y - 30])} />)}
                {[1, 2].map((i) => <g key={i} className="s-rcpt rcpt"><rect x="-10" y="-13" width="20" height="26" rx="2" /><path d="M-5 -5h10M-5 0h10M-5 5h6" /></g>)}
                <Card cls="x-card" tone="ok" />
                <Card cls="s-chg" tone="chg" />
                <g className="s-dl" opacity="0">
                  <rect x={DAY_X[0]! + 160} y={RAIL_Y - 96} width="96" height="40" rx="10" className="portal" />
                  <text x={DAY_X[0]! + 208} y={RAIL_Y - 50} className="portal__t">{j.portal}</text>
                </g>
                <g className="s-pkg"><g className="s-pkg-body"><rect x="-10" y="-16" width="20" height="16" rx="3" className="pkg" /><path d="M-10 -10h20M0 -16v6" className="pkg__l" /></g></g>
                <g className="s-roll" transform={`translate(${f1(nodeTop(1)[0] + 76)} ${f1(nodeTop(1)[1] - 64)})`}>
                  <circle r="20" className="roll__c" /><path d="M-8 -3 a9 9 0 1 1 1 9 M-8 -3 v-7 M-8 -3 h7" className="roll__p" />
                </g>
                <g className="s-ttl" transform={`translate(${f1(TTL[0])} ${f1(TTL[1])})`}>
                  <circle r="25" className="ttl__track s-ttl-track" />
                  <circle r="25" className="ttl__run s-ttl-run" transform="rotate(-90)" />
                  <text className="ttl__n s-ttl-n" y="5">4 d</text>
                  <text className="ttl__k" y="44">{j.ttl}</text>
                </g>
                {[1, 2].map((i) => <polygon key={i} className="s-gap gap" points={outline(NODE_X[i]! - 0.12, NY - 0.12, FW + 0.24, VB[i]!.z + VB[i]!.h + 0.14)} />)}
              </g>

              {/* the published fix as a wireframe: same installations, all claimed fixed */}
              <g className="c-pub">
                <polygon className="c-w c-w--plate" points={faces(p, { x: -0.6, y: NY - 0.6, z: 0, w: NODE_X[2]! + FW + 1.2, d: FW + 1.2, h: 0 }).top} />
                {NODE_X.map((x, i) => {
                  const fb = faces(p, { x: x + 0.12, y: NY + 0.12, z: 0, w: FW - 0.24, d: FW - 0.24, h: BASE_H });
                  const fs = faces(p, VB[i]!);
                  const [X, Y] = p.P(x, NY + FW, VB[i]!.z + VB[i]!.h / 2);
                  const [sx, sy] = nodeTop(i);
                  return (
                    <g key={i}>
                      <polygon className="c-w" points={fb.left} /><polygon className="c-w" points={fb.right} />
                      <polygon className="c-w c-w--slab" points={fs.left} /><polygon className="c-w c-w--slab" points={fs.right} /><polygon className="c-w c-w--slab" points={fs.top} />
                      <text className="c-lbl" transform={`matrix(0.866,0.5,0,1,${f1(X)},${f1(Y)})`} x="10" y="4">4.2.1</text>
                      <Pill x={sx} y={sy - 2} text={j.claim} cls="c-stamp" />
                    </g>
                  );
                })}
                <Head id="cClipPub" x={548} lines={j.pub} cls="c-h--pub" />
              </g>
              <Head id="cClipConf" x={548} lines={j.conf} cls="c-h--conf" />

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

              {/* the release token, its proofs and Afi: one carrier from the hero to the end */}
              <g className="j-carrier">
                <g className="j-token">
                  <Cube p={p} b={{ id: 'tok', ...TOKEN, label: '4.2.1', side: 'l', tone: 'lime' }} />
                  <g className="j-token-ok" transform={`translate(${f1(p.P(TOKEN.x + TOKEN.w, TOKEN.y + TOKEN.d / 2, TOKEN.z + TOKEN.h / 2)[0] + 18)} ${f1(p.P(TOKEN.x + TOKEN.w, TOKEN.y, TOKEN.z + TOKEN.h)[1])})`}>
                    <circle r="13" className="ok__c" /><path d="m-6 0 4 4 8-8" className="ok__p" />
                  </g>
                </g>
                <g className="j-proofs">
                  {[0, 1, 2].map((k) => <g key={k} className={`j-proof j-proof-${k}`}><Cube p={p} b={{ id: `pr${k}`, ...strip(k), tone: 'fixed' }} /></g>)}
                  <g className="j-proof j-proof-2s"><Cube p={p} b={{ id: 'pr2s', ...strip(2), tone: 'stale' }} /></g>
                  <g className="j-proof j-proof-3"><Cube p={p} b={{ id: 'pr3', ...strip(3), tone: 'affected' }} /></g>
                </g>
                <g className="j-afi-stack">
                  <g className="j-afi-lean">
                    <g className="j-afi-hop">
                      <g className="j-afi" data-face="idle">
                        <AfiFigure shadeId="jAfiShade" blink at={{ x: tx - 56, y: ty - 104, size: 112 }} />
                      </g>
                    </g>
                  </g>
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
                return (
                  <div key={i} className={`s-stamps s-stamps-${i}`}>
                    {STATES.map((s) => (
                      <p key={s} className={`s-stamp-${i}-${s} stamp stamp--${s}`} style={{ left: pc(x, VW), top: pc(y - 2, VH) }}>
                        <StatusIcon state={s} size={12} /> {d.stamp[s]}
                      </p>
                    ))}
                  </div>
                );
              })}
              {[1, 2].map((i) => {
                // to the right of the outline's right corner
                const [x, y] = p.P(NODE_X[i]! + FW + 0.12, NY - 0.12, VB[i]!.z + VB[i]!.h + 0.14);
                return <p key={i} className="s-gap-lbl gaplbl" style={{ left: pc(x + 12, VW), top: pc(y - 10, VH) }}>{j.gap}</p>;
              })}
            </div>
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
