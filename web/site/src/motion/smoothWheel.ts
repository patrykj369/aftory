// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// Smooth scrolling for mouse wheels. A wheel moves the page in steps of about
// 100 px, which makes the scrubbed scenes jump between frames. Here each wheel
// step only moves a target, and the page glides to it on every animation frame
// (exponential easing, frame-rate independent). The page keeps its native
// scroll: window.scrollTo moves it, so position: sticky, scroll-driven CSS
// animations, ScrollTrigger and the scene director all work unchanged.
// Left alone: touch, touchpads (small pixel deltas with their own momentum),
// pinch zoom (ctrl+wheel), horizontal scrolling, scrollable boxes inside the
// page, the open mobile menu, keyboard and anchor scrolling, and reduced motion.

// Chapters: a pinned section can register stops (progress 0..1 through its
// pinned range). Inside it one wheel gesture plays the scene on to the next
// stop by itself, and the next gesture to the one after (owner's request,
// 2026-12-10: the story moves day by day). Other wheel input is held while a
// chapter plays, so one flick never skips a day.
type Snap = { el: HTMLElement; stops: number[] };
const snaps: Snap[] = [];
export function registerSnaps(el: HTMLElement, stops: number[]): () => void {
  const s = { el, stops: [...stops].sort((a, b) => a - b) };
  snaps.push(s);
  return () => { const i = snaps.indexOf(s); if (i >= 0) snaps.splice(i, 1); };
}
const PLAY_MIN = 1.8, PLAY_MAX = 3.4; // seconds a chapter takes to play, by its length
const HOLD = 260; // ms of wheel input ignored after a chapter lands

const EASE = 9; // higher = quicker settle; ~9 settles a wheel step in ~0.35 s
const LINE = 40; // px per line for wheels that report lines (Firefox)

export function smoothWheel(): () => void {
  const reduce = window.matchMedia('(prefers-reduced-motion: reduce)');
  const fine = window.matchMedia('(hover: hover) and (pointer: fine)');
  const root = document.documentElement;
  let target = window.scrollY, current = window.scrollY, raf = 0, last = 0, ours = false;
  // a chapter being played: from, to, start time, duration (s); held until `until`
  let play: { from: number; to: number; t0: number; dur: number } | null = null, until = 0;

  const max = () => root.scrollHeight - window.innerHeight;
  const scrollableParent = (el: Element | null): boolean => {
    for (let n = el; n && n !== document.body && n !== root; n = n.parentElement) {
      if (n instanceof HTMLTextAreaElement) return true;
      const s = getComputedStyle(n);
      if (/(auto|scroll)/.test(s.overflowY) && n.scrollHeight > n.clientHeight + 1) return true;
    }
    return false;
  };

  const frame = (now: number) => {
    const dt = Math.min(0.05, (now - last) / 1000 || 1 / 60);
    last = now;
    if (play) {
      const k = Math.min(1, (now - play.t0) / 1000 / play.dur);
      const e = (1 - Math.cos(Math.PI * k)) / 2; // sine in-out: no long standstill at either end
      current = target = play.from + (play.to - play.from) * e;
      if (k >= 1) { current = target = play.to; play = null; until = now + HOLD; }
    } else current += (target - current) * (1 - Math.exp(-EASE * dt));
    if (Math.abs(target - current) < 0.5) current = target;
    ours = true;
    window.scrollTo({ top: current, behavior: 'instant' as ScrollBehavior });
    raf = play || current !== target ? requestAnimationFrame(frame) : 0;
  };

  // the next chapter stop in the wheel's direction, or null when the wheel is not
  // moving inside (or into) a section with stops
  const nextStop = (y: number, d: number): number | null => {
    const vh = window.innerHeight;
    for (const s of snaps) {
      const r = s.el.getBoundingClientRect();
      const top = r.top + window.scrollY, span = r.height - vh;
      if (span <= 0) continue;
      const to = y + d;
      const inside = (v: number) => v >= top - 2 && v <= top + span + 2;
      // coming back up from the next section: once half a screen of the story's
      // end is showing again, the gesture plays back to its last chapter
      const below = d < 0 && y > top + span && y <= top + span + vh / 2;
      if (!inside(y) && !inside(to) && !below) continue;
      const pos = s.stops.map((p) => Math.round(top + p * span));
      const next = d > 0 ? pos.find((v) => v > y + 2) : [...pos].reverse().find((v) => v < y - 2);
      if (next !== undefined) return Math.max(0, Math.min(max(), next));
    }
    return null;
  };

  const onWheel = (e: WheelEvent) => {
    if (reduce.matches || !fine.matches || e.ctrlKey || e.defaultPrevented) return;
    if (Math.abs(e.deltaX) > Math.abs(e.deltaY)) return;
    if (root.classList.contains('menu-open')) return;
    if (scrollableParent(e.target as Element)) return;
    let d = e.deltaY;
    if (e.deltaMode === 1) d *= LINE; else if (e.deltaMode === 2) d *= window.innerHeight;
    // touchpads send many small pixel deltas with their own momentum: leave them native
    if (e.deltaMode === 0 && Math.abs(d) < 24 && !raf) return;
    e.preventDefault();
    const now = performance.now();
    if (play || now < until) return;
    if (!raf) { target = current = window.scrollY; last = now; }
    const chapter = nextStop(target, d);
    if (chapter !== null) {
      const dist = Math.abs(chapter - window.scrollY);
      play = { from: window.scrollY, to: chapter, t0: now, dur: Math.min(PLAY_MAX, Math.max(PLAY_MIN, dist / 380)) };
      target = current = window.scrollY;
      if (!raf) raf = requestAnimationFrame(frame);
      return;
    }
    target = Math.max(0, Math.min(max(), target + d));
    if (!raf) raf = requestAnimationFrame(frame);
  };

  // any scroll we did not make (keyboard, anchor, scrollbar drag, touch) wins
  const onScroll = () => {
    if (ours) { ours = false; return; }
    if (raf) { cancelAnimationFrame(raf); raf = 0; }
    play = null;
    target = current = window.scrollY;
  };

  window.addEventListener('wheel', onWheel, { passive: false });
  window.addEventListener('scroll', onScroll, { passive: true });
  return () => {
    window.removeEventListener('wheel', onWheel);
    window.removeEventListener('scroll', onScroll);
    if (raf) cancelAnimationFrame(raf);
  };
}
