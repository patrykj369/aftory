// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// Little moves for the contact Afi in the corner: hops, a double hop, a
// somersault, a wobble and a peek. Every move is a short Web Animations
// keyframe list on transform only (the body) and on the shadow under it, so
// it costs no layout or paint work and never fights the scroll. Moves start
// only while the page is still (no scrolling for a moment), the tab is
// visible, the window is closed and Afi is on screen; reduced motion turns
// them off. Afi is a mascot here, nothing more: the moves say nothing about
// any state.

type KF = Keyframe[];
type Move = { body: KF; shadow: KF; ms: number };

// squash before take-off, stretch in the air, squash on landing
const hop = (h: number): KF => [
  { transform: 'translateY(0) scale(1, 1)', offset: 0 },
  { transform: 'translateY(0) scale(1.12, 0.86)', offset: 0.14, easing: 'cubic-bezier(.2,.7,.3,1)' },
  { transform: `translateY(-${h}px) scale(0.92, 1.1)`, offset: 0.46, easing: 'cubic-bezier(.6,0,.8,.4)' },
  { transform: 'translateY(0) scale(1.14, 0.84)', offset: 0.74, easing: 'cubic-bezier(.3,1.4,.5,1)' },
  { transform: 'translateY(0) scale(1, 1)', offset: 1 },
];
const shadowFor = (lift: number[]): KF => lift.map((l, i) => ({ transform: `scale(${(1 - l * 0.45).toFixed(3)})`, opacity: (1 - l * 0.55).toFixed(3), offset: i / (lift.length - 1) }));

const MOVES: Record<string, Move> = {
  hop: { body: hop(30), shadow: shadowFor([0, 0, 1, 0, 0]), ms: 720 },
  double: {
    body: [
      { transform: 'translateY(0) scale(1, 1)', offset: 0 },
      { transform: 'translateY(0) scale(1.1, 0.88)', offset: 0.08 },
      { transform: 'translateY(-22px) scale(0.94, 1.08)', offset: 0.24, easing: 'cubic-bezier(.6,0,.8,.4)' },
      { transform: 'translateY(0) scale(1.12, 0.86)', offset: 0.4, easing: 'cubic-bezier(.2,.7,.3,1)' },
      { transform: 'translateY(-40px) scale(0.9, 1.12)', offset: 0.64, easing: 'cubic-bezier(.6,0,.8,.4)' },
      { transform: 'translateY(0) scale(1.16, 0.82)', offset: 0.86, easing: 'cubic-bezier(.3,1.4,.5,1)' },
      { transform: 'translateY(0) scale(1, 1)', offset: 1 },
    ],
    shadow: shadowFor([0, 0, 0.6, 0, 1, 0, 0]), ms: 1150,
  },
  // the somersault: up, a full turn backwards in the air, a soft landing
  flip: {
    body: [
      { transformOrigin: '50% 56%', transform: 'translateY(0) rotate(0deg) scale(1, 1)', offset: 0 },
      { transformOrigin: '50% 56%', transform: 'translateY(0) rotate(0deg) scale(1.14, 0.84)', offset: 0.14, easing: 'cubic-bezier(.2,.7,.3,1)' },
      { transformOrigin: '50% 56%', transform: 'translateY(-52px) rotate(-150deg) scale(0.96, 1.04)', offset: 0.44 },
      { transformOrigin: '50% 56%', transform: 'translateY(-48px) rotate(-250deg) scale(0.96, 1.04)', offset: 0.6, easing: 'cubic-bezier(.5,0,.9,.5)' },
      { transformOrigin: '50% 56%', transform: 'translateY(0) rotate(-360deg) scale(1.16, 0.82)', offset: 0.82, easing: 'cubic-bezier(.3,1.5,.5,1)' },
      { transformOrigin: '50% 56%', transform: 'translateY(0) rotate(-360deg) scale(1, 1)', offset: 1 },
    ],
    shadow: shadowFor([0, 0, 1, 1, 0, 0]), ms: 1250,
  },
  wobble: {
    body: [
      { transform: 'rotate(0deg)', offset: 0 },
      { transform: 'rotate(-12deg)', offset: 0.18 },
      { transform: 'rotate(10deg)', offset: 0.4 },
      { transform: 'rotate(-6deg)', offset: 0.6 },
      { transform: 'rotate(3deg)', offset: 0.8 },
      { transform: 'rotate(0deg)', offset: 1 },
    ],
    shadow: [{ transform: 'scale(1)' }, { transform: 'scale(1)' }], ms: 900,
  },
  // ducks down, then pops up to look around
  peek: {
    body: [
      { transform: 'translateY(0) scale(1, 1)', offset: 0 },
      { transform: 'translateY(14px) scale(1.06, 0.8)', offset: 0.3, easing: 'cubic-bezier(.3,0,.2,1)' },
      { transform: 'translateY(-14px) scale(0.95, 1.08)', offset: 0.55, easing: 'cubic-bezier(.2,.8,.3,1)' },
      { transform: 'translateY(0) scale(1, 1)', offset: 1, easing: 'cubic-bezier(.3,1.4,.5,1)' },
    ],
    shadow: shadowFor([0, 0, 0.4, 0]), ms: 950,
  },
};
// the bigger tricks come less often than a plain hop
const BAG = ['hop', 'hop', 'double', 'flip', 'wobble', 'peek', 'flip', 'hop', 'double'];

export type Tricks = { play: (name?: keyof typeof MOVES) => void; stop: () => void };

export function startTricks(body: HTMLElement, btn: HTMLElement, canPlay: () => boolean): Tricks {
  const reduce = window.matchMedia('(prefers-reduced-motion: reduce)');
  let lastScroll = 0, timer = 0, running: Animation[] = [], bagI = Math.floor(Math.random() * BAG.length), visible = true;
  const onScroll = () => { lastScroll = performance.now(); };
  window.addEventListener('scroll', onScroll, { passive: true });
  const io = new IntersectionObserver(([e]) => { visible = !!e?.isIntersecting; });
  io.observe(btn);

  const busy = () => running.some((a) => a.playState === 'running');
  const play = (name?: keyof typeof MOVES) => {
    if (reduce.matches || busy()) return;
    const m = MOVES[name ?? BAG[bagI++ % BAG.length]!]!;
    running = [
      body.animate(m.body, { duration: m.ms, fill: 'none' }),
      btn.animate(m.shadow, { duration: m.ms, pseudoElement: '::before', fill: 'none' }),
    ];
  };
  const schedule = (ms: number) => {
    window.clearTimeout(timer);
    timer = window.setTimeout(tick, ms);
  };
  const tick = () => {
    // wait for a calm moment: no scrolling for 1.5 s, tab visible, Afi on screen
    const calm = performance.now() - lastScroll > 1500;
    if (calm && visible && !document.hidden && canPlay()) { play(); schedule(7000 + Math.random() * 7000); }
    else schedule(1200);
  };
  schedule(3200);
  return {
    play,
    stop: () => { window.clearTimeout(timer); window.removeEventListener('scroll', onScroll); io.disconnect(); running.forEach((a) => a.cancel()); },
  };
}
