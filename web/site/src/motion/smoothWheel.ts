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

const EASE = 9; // higher = quicker settle; ~9 settles a wheel step in ~0.35 s
const LINE = 40; // px per line for wheels that report lines (Firefox)

export function smoothWheel(): () => void {
  const reduce = window.matchMedia('(prefers-reduced-motion: reduce)');
  const fine = window.matchMedia('(hover: hover) and (pointer: fine)');
  const root = document.documentElement;
  let target = window.scrollY, current = window.scrollY, raf = 0, last = 0, ours = false;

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
    current += (target - current) * (1 - Math.exp(-EASE * dt));
    if (Math.abs(target - current) < 0.5) current = target;
    ours = true;
    window.scrollTo({ top: current, behavior: 'instant' as ScrollBehavior });
    raf = current === target ? 0 : requestAnimationFrame(frame);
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
    if (!raf) { target = current = window.scrollY; last = performance.now(); }
    target = Math.max(0, Math.min(max(), target + d));
    if (!raf) raf = requestAnimationFrame(frame);
  };

  // any scroll we did not make (keyboard, anchor, scrollbar drag, touch) wins
  const onScroll = () => {
    if (ours) { ours = false; return; }
    if (raf) { cancelAnimationFrame(raf); raf = 0; }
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
