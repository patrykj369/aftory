// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import { useEffect, useRef, useState, type RefObject } from 'react';

export function useReducedMotion(): boolean {
  const [reduced, setReduced] = useState(() =>
    typeof window !== 'undefined' && window.matchMedia?.('(prefers-reduced-motion: reduce)').matches,
  );
  useEffect(() => {
    const mq = window.matchMedia?.('(prefers-reduced-motion: reduce)');
    if (!mq) return;
    const on = () => setReduced(mq.matches);
    mq.addEventListener('change', on);
    return () => mq.removeEventListener('change', on);
  }, []);
  return reduced;
}

/** Adds `is-in` to every [data-reveal] element once it enters the viewport. */
export function useRevealAll(deps: unknown[] = []): void {
  useEffect(() => {
    const els = Array.from(document.querySelectorAll<HTMLElement>('[data-reveal]:not(.is-in), [data-split]:not(.is-in)'));
    if (!('IntersectionObserver' in window)) {
      els.forEach((e) => e.classList.add('is-in'));
      return;
    }
    const io = new IntersectionObserver(
      (entries) => {
        for (const en of entries) {
          if (en.isIntersecting) {
            en.target.classList.add('is-in');
            io.unobserve(en.target);
          }
        }
      },
      { rootMargin: '0px 0px -8% 0px', threshold: 0.12 },
    );
    els.forEach((e) => io.observe(e));
    return () => io.disconnect();
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, deps);
}

/** Scroll position of an element as 0..1, without re-rendering.
 *  'through': 0 when its top meets the viewport bottom, 1 when its bottom meets the top.
 *  'sticky': 0..1 across the scrollable length of a tall sticky section.
 *  The callback runs at most once per animation frame and only while the element is near the viewport. */
export function useScrollDriver<T extends HTMLElement>(
  onProgress: (p: number, el: T) => void,
  mode: 'through' | 'sticky' = 'through',
): RefObject<T | null> {
  const ref = useRef<T | null>(null);
  const cb = useRef(onProgress);
  cb.current = onProgress;
  useEffect(() => {
    const el = ref.current;
    if (!el) return;
    let raf = 0;
    let visible = true;
    let last = -1;
    const calc = () => {
      raf = 0;
      const r = el.getBoundingClientRect();
      const vh = window.innerHeight;
      const v = mode === 'sticky' ? -r.top / Math.max(1, r.height - vh) : (vh - r.top) / (vh + r.height);
      const p = Math.min(1, Math.max(0, v));
      if (Math.abs(p - last) < 0.0005) return;
      last = p;
      cb.current(p, el);
    };
    const on = () => {
      if (visible && !raf) raf = requestAnimationFrame(calc);
    };
    const io = 'IntersectionObserver' in window
      ? new IntersectionObserver(([e]) => { visible = !!e?.isIntersecting; if (visible) on(); }, { rootMargin: '100px' })
      : null;
    io?.observe(el);
    calc();
    window.addEventListener('scroll', on, { passive: true });
    window.addEventListener('resize', on);
    return () => {
      io?.disconnect();
      window.removeEventListener('scroll', on);
      window.removeEventListener('resize', on);
      if (raf) cancelAnimationFrame(raf);
    };
  }, [mode]);
  return ref;
}

/** Pauses CSS animations inside sections that are off screen (adds `is-off`). */
export function usePauseOffscreen(): void {
  useEffect(() => {
    if (!('IntersectionObserver' in window)) return;
    const io = new IntersectionObserver(
      (entries) => entries.forEach((e) => e.target.classList.toggle('is-off', !e.isIntersecting)),
      { rootMargin: '150px 0px' },
    );
    document.querySelectorAll('main > section, main > div, footer').forEach((el) => io.observe(el));
    return () => io.disconnect();
  }, []);
}

/** True while the element is (roughly) on screen; used to pause loops off-screen. */
export function useInView<T extends HTMLElement>(margin = '200px'): [RefObject<T | null>, boolean] {
  const ref = useRef<T | null>(null);
  const [inView, setInView] = useState(false);
  useEffect(() => {
    const el = ref.current;
    if (!el || !('IntersectionObserver' in window)) {
      setInView(true);
      return;
    }
    const io = new IntersectionObserver(([e]) => setInView(!!e?.isIntersecting), { rootMargin: margin });
    io.observe(el);
    return () => io.disconnect();
  }, [margin]);
  return [ref, inView];
}

/** Interval tick that only runs while `active` and motion is allowed. */
export function useTicker(ms: number, active: boolean): number {
  const [n, setN] = useState(0);
  const reduced = useReducedMotion();
  useEffect(() => {
    if (!active || reduced) return;
    const id = window.setInterval(() => setN((x) => x + 1), ms);
    return () => window.clearInterval(id);
  }, [ms, active, reduced]);
  return n;
}

/** Pointer-tracking spotlight + subtle 3D tilt for cards. */
export function spotlightHandlers(tilt = 6) {
  return {
    onPointerMove: (e: React.PointerEvent<HTMLElement>) => {
      const el = e.currentTarget;
      const r = el.getBoundingClientRect();
      const x = (e.clientX - r.left) / r.width;
      const y = (e.clientY - r.top) / r.height;
      el.style.setProperty('--mx', `${x * 100}%`);
      el.style.setProperty('--my', `${y * 100}%`);
      if (!window.matchMedia('(prefers-reduced-motion: reduce)').matches && e.pointerType === 'mouse') {
        el.style.setProperty('--rx', `${(0.5 - y) * tilt}deg`);
        el.style.setProperty('--ry', `${(x - 0.5) * tilt}deg`);
      }
    },
    onPointerLeave: (e: React.PointerEvent<HTMLElement>) => {
      const el = e.currentTarget;
      el.style.setProperty('--rx', '0deg');
      el.style.setProperty('--ry', '0deg');
    },
  };
}

/** Magnetic hover for buttons. */
export function magneticHandlers(strength = 0.25) {
  return {
    onPointerMove: (e: React.PointerEvent<HTMLElement>) => {
      if (e.pointerType !== 'mouse' || window.matchMedia('(prefers-reduced-motion: reduce)').matches) return;
      const el = e.currentTarget;
      const r = el.getBoundingClientRect();
      el.style.transform = `translate(${(e.clientX - r.left - r.width / 2) * strength}px, ${(e.clientY - r.top - r.height / 2) * strength}px)`;
    },
    onPointerLeave: (e: React.PointerEvent<HTMLElement>) => {
      e.currentTarget.style.transform = '';
    },
  };
}
